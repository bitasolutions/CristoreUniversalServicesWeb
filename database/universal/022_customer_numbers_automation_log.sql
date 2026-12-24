-- Tenant M21: customer ID number and system account number, company letter, automation log (24 December 2026).
-- SQL Server 2014. Additive and replay-safe: new nullable columns, one counter row, one append-only table.
-- 1. dbo.customer.IdNo / SystemAccountNo, each unique when present (filtered indexes; blanks are stored as NULL).
-- 2. dbo.company_details.AccountPrefix (company letter, e.g. K) and RequireIdNo.
-- 3. dbo.document_counter row SysAccount (K1, K2... never reused).
-- 4. dbo.automation_log: who/what/when/status of every automatic action. Runtime may only read and insert.
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.document_counter', N'U') IS NULL
    THROW 50000, 'Migration 013 (document_counter) is required.', 1;
GO
IF OBJECT_ID(N'dbo.customer', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.customer', N'IdNo') IS NULL
    ALTER TABLE dbo.customer ADD IdNo nvarchar(30) NULL;
GO
IF OBJECT_ID(N'dbo.customer', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.customer', N'SystemAccountNo') IS NULL
    ALTER TABLE dbo.customer ADD SystemAccountNo varchar(20) NULL;
GO
IF COL_LENGTH(N'dbo.customer', N'IdNo') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.customer') AND name = N'UX_customer_IdNo')
    CREATE UNIQUE INDEX UX_customer_IdNo ON dbo.customer(IdNo) WHERE IdNo IS NOT NULL;
GO
IF COL_LENGTH(N'dbo.customer', N'SystemAccountNo') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.customer') AND name = N'UX_customer_SystemAccountNo')
    CREATE UNIQUE INDEX UX_customer_SystemAccountNo ON dbo.customer(SystemAccountNo) WHERE SystemAccountNo IS NOT NULL;
GO
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'AccountPrefix') IS NULL
    ALTER TABLE dbo.company_details ADD AccountPrefix varchar(5) NULL;
GO
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'RequireIdNo') IS NULL
    ALTER TABLE dbo.company_details ADD RequireIdNo bit NOT NULL CONSTRAINT DF_company_details_RequireIdNo DEFAULT (0);
GO
INSERT dbo.document_counter(kind, nextnumber)
SELECT 'SysAccount', 1 WHERE NOT EXISTS (SELECT 1 FROM dbo.document_counter WHERE kind = 'SysAccount');
GO
IF OBJECT_ID(N'dbo.automation_log', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.automation_log (
        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_automation_log PRIMARY KEY,
        recordedutc datetime2 NOT NULL,
        kind varchar(20) NOT NULL,
        status varchar(10) NOT NULL CONSTRAINT CK_automation_log_status CHECK (status IN ('done','skipped','failed')),
        customerid int NULL,
        account varchar(45) NULL,
        phone varchar(20) NULL,
        reference varchar(50) NULL,
        message nvarchar(400) NOT NULL,
        actorid bigint NULL);
    CREATE INDEX IX_automation_log_recorded ON dbo.automation_log(recordedutc DESC);
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
    GRANT SELECT, INSERT ON dbo.automation_log TO app_runtime;
