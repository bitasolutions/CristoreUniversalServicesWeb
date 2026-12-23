-- Tenant M19.1: customer-based selections and literal custom messages; preserve all prior history.
-- SQL Server 2014. No business record changes. Never reset attempted states.
SET XACT_ABORT ON;
IF COL_LENGTH(N'dbo.sms_reminder_batch', N'custommessage') IS NULL
    ALTER TABLE dbo.sms_reminder_batch ADD custommessage nvarchar(1000) NULL, customerselection bit NOT NULL CONSTRAINT DF_sms_reminder_batch_customerselection DEFAULT(0);
IF COL_LENGTH(N'dbo.sms_reminder_item', N'customerid') IS NULL
BEGIN
    ALTER TABLE dbo.sms_reminder_item ADD customerid int NULL;
    -- Widen the snapshots: a general message need not have a current-year balance row.
    -- Replace only this uniqueness constraint; retain its uniqueness for all previous/non-null row IDs.
    ALTER TABLE dbo.sms_reminder_item DROP CONSTRAINT UQ_sms_reminder_item_row;
    ALTER TABLE dbo.sms_reminder_item ALTER COLUMN rowid int NULL;
    ALTER TABLE dbo.sms_reminder_item ALTER COLUMN balance decimal(28,2) NULL;
    CREATE UNIQUE INDEX UQ_sms_reminder_item_row_present ON dbo.sms_reminder_item(batchid,rowid) WHERE rowid IS NOT NULL;
    EXEC(N'CREATE UNIQUE INDEX UQ_sms_reminder_item_customer ON dbo.sms_reminder_item(batchid,customerid) WHERE customerid IS NOT NULL');
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON dbo.sms_reminder_batch TO app_runtime;
    GRANT SELECT, INSERT ON dbo.sms_reminder_item TO app_runtime;
    -- Do not extend UPDATE to any new snapshot column.
END
