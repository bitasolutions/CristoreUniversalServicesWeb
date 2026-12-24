-- Tenant M22: payment intake (24 December 2026). M-Pesa C2B/pull, Family Bank and Equity Bank payments arrive through a
-- secret link per company, wait in dbo.payment_inbox, and are written once into dbo.mpesa_details.
-- SQL Server 2014. Additive and replay-safe. Desktop tables that are absent (a new tenant) are skipped, as in 022.
-- 1. dbo.mpesa_details: Ho, FromApi, ProcessingDate (already present in some desktop databases) and BillRefNumber.
-- 2. dbo.tblMpesaApiAuth: IsPaybill (Paybill / Buy Goods), TillNumber, PullEnabled.
-- 3. dbo.company_details.PaymentLinkHash: SHA-256 of the company's link secret (the secret itself is never stored).
-- 4. dbo.equity_api_auth: Equity Bank login (password hash) and the current token hash.
-- 5. dbo.payment_inbox: raw payments, unique per (source, transaction id); a failed attempt waits until nextattemptutc.
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.mpesa_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.mpesa_details', N'Ho') IS NULL
    ALTER TABLE dbo.mpesa_details ADD Ho varchar(50) NULL;
GO
IF OBJECT_ID(N'dbo.mpesa_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.mpesa_details', N'FromApi') IS NULL
    ALTER TABLE dbo.mpesa_details ADD FromApi bit NOT NULL CONSTRAINT DF_mpesa_details_FromApi DEFAULT 0;
GO
IF OBJECT_ID(N'dbo.mpesa_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.mpesa_details', N'ProcessingDate') IS NULL
    ALTER TABLE dbo.mpesa_details ADD ProcessingDate date NULL;
GO
IF OBJECT_ID(N'dbo.mpesa_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.mpesa_details', N'BillRefNumber') IS NULL
    ALTER TABLE dbo.mpesa_details ADD BillRefNumber nvarchar(50) NULL;
GO
IF OBJECT_ID(N'dbo.tblMpesaApiAuth', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.tblMpesaApiAuth', N'IsPaybill') IS NULL
    ALTER TABLE dbo.tblMpesaApiAuth ADD IsPaybill bit NOT NULL CONSTRAINT DF_tblMpesaApiAuth_IsPaybill DEFAULT 1;
GO
IF OBJECT_ID(N'dbo.tblMpesaApiAuth', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.tblMpesaApiAuth', N'TillNumber') IS NULL
    ALTER TABLE dbo.tblMpesaApiAuth ADD TillNumber varchar(20) NULL;
GO
IF OBJECT_ID(N'dbo.tblMpesaApiAuth', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.tblMpesaApiAuth', N'PullEnabled') IS NULL
    ALTER TABLE dbo.tblMpesaApiAuth ADD PullEnabled bit NOT NULL CONSTRAINT DF_tblMpesaApiAuth_PullEnabled DEFAULT 0;
GO
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'PaymentLinkHash') IS NULL
    ALTER TABLE dbo.company_details ADD PaymentLinkHash varbinary(32) NULL;
GO
IF OBJECT_ID(N'dbo.equity_api_auth', N'U') IS NULL
    CREATE TABLE dbo.equity_api_auth (
        id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_equity_api_auth PRIMARY KEY,
        username nvarchar(60) NOT NULL,
        passwordhash nvarchar(400) NOT NULL,
        billercode varchar(20) NULL,
        tokenhash varbinary(32) NULL,
        tokenexpiresutc datetime2 NULL);
GO
IF OBJECT_ID(N'dbo.payment_inbox', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.payment_inbox (
        id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_payment_inbox PRIMARY KEY,
        source varchar(10) NOT NULL CONSTRAINT CK_payment_inbox_source CHECK (source IN ('c2b','pull','family','equity')),
        transactionid varchar(40) NOT NULL,
        shortcode varchar(50) NULL,
        payload nvarchar(max) NOT NULL,
        status varchar(10) NOT NULL CONSTRAINT DF_payment_inbox_status DEFAULT 'pending'
            CONSTRAINT CK_payment_inbox_status CHECK (status IN ('pending','done','duplicate','failed')),
        attempts tinyint NOT NULL CONSTRAINT DF_payment_inbox_attempts DEFAULT 0,
        receivedutc datetime2 NOT NULL,
        processedutc datetime2 NULL,
        nextattemptutc datetime2 NULL,
        error nvarchar(400) NULL);
    CREATE UNIQUE INDEX UX_payment_inbox_source_tx ON dbo.payment_inbox(source, transactionid);
    CREATE INDEX IX_payment_inbox_pending ON dbo.payment_inbox(status, id);
END
GO
IF COL_LENGTH(N'dbo.payment_inbox', N'nextattemptutc') IS NULL
    ALTER TABLE dbo.payment_inbox ADD nextattemptutc datetime2 NULL;
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT, UPDATE ON dbo.payment_inbox TO app_runtime;
    GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.equity_api_auth TO app_runtime;
    IF OBJECT_ID(N'dbo.mpesa_details', N'U') IS NOT NULL
        GRANT INSERT ON dbo.mpesa_details TO app_runtime;
END
GO
