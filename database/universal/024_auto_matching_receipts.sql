-- Tenant M24: auto-matching and payment receipts (24 December 2026).
-- SQL Server 2014. Additive and replay-safe. Desktop tables that are absent (a new tenant) are skipped, as in 022/023.
-- 1. dbo.company_details.AutoMatch: Enable auto matching (off by default).
-- 2. dbo.payment_inbox.matchstate (pending/done/skipped/off), matchedutc and mpesaid (the stored row): each API payment is tried once.
-- 3. dbo.payment_receipt_queue: one SMS receipt (or thank-you) per M-Pesa payment, sent in the background.
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'AutoMatch') IS NULL
    ALTER TABLE dbo.company_details ADD AutoMatch bit NOT NULL CONSTRAINT DF_company_details_AutoMatch DEFAULT (0);
GO
IF COL_LENGTH(N'dbo.payment_inbox', N'matchstate') IS NULL
    ALTER TABLE dbo.payment_inbox ADD matchstate varchar(10) NULL
        CONSTRAINT CK_payment_inbox_matchstate CHECK (matchstate IN ('pending','done','skipped','off'));
GO
IF COL_LENGTH(N'dbo.payment_inbox', N'matchedutc') IS NULL
    ALTER TABLE dbo.payment_inbox ADD matchedutc datetime2 NULL;
GO
IF COL_LENGTH(N'dbo.payment_inbox', N'mpesaid') IS NULL
    ALTER TABLE dbo.payment_inbox ADD mpesaid int NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_payment_inbox_matchpending' AND object_id = OBJECT_ID(N'dbo.payment_inbox'))
    CREATE INDEX IX_payment_inbox_matchpending ON dbo.payment_inbox(id) WHERE matchstate = 'pending';
GO
IF OBJECT_ID(N'dbo.payment_receipt_queue', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.payment_receipt_queue (
        id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_payment_receipt_queue PRIMARY KEY,
        mpesaid int NOT NULL,
        transactionid varchar(50) NULL,
        account varchar(45) NULL,
        customerid int NULL,
        phone varchar(15) NULL,
        message nvarchar(320) NOT NULL,
        kind varchar(10) NOT NULL CONSTRAINT CK_payment_receipt_queue_kind CHECK (kind IN ('receipt','thanks')),
        status varchar(10) NOT NULL CONSTRAINT DF_payment_receipt_queue_status DEFAULT 'pending'
            CONSTRAINT CK_payment_receipt_queue_status CHECK (status IN ('pending','sent','failed','skipped')),
        createdutc datetime2 NOT NULL,
        sentutc datetime2 NULL,
        error nvarchar(400) NULL
    );
    CREATE UNIQUE INDEX UX_payment_receipt_queue_mpesa ON dbo.payment_receipt_queue(mpesaid);
    CREATE INDEX IX_payment_receipt_queue_pending ON dbo.payment_receipt_queue(id) WHERE status = 'pending';
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE ON dbo.payment_receipt_queue TO app_runtime;
GO
