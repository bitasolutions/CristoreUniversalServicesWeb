-- Tenant M19: append-only reminder snapshots and durable send outcomes. SQL Server 2014.
-- No business records/backfill, no master objects, no background sending.
SET XACT_ABORT ON;
IF OBJECT_ID(N'dbo.sms_reminder_batch', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.sms_reminder_batch (
        id uniqueidentifier NOT NULL CONSTRAINT PK_sms_reminder_batch PRIMARY KEY,
        actorid bigint NOT NULL, [year] int NOT NULL, businessdate date NOT NULL,
        templateid int NOT NULL, templatetitle nvarchar(55) NOT NULL,
        previewversion varchar(30) NOT NULL, configversion varchar(30) NOT NULL,
        senderid nvarchar(100) NOT NULL, createdutc datetime2 NOT NULL, expiresutc datetime2 NOT NULL);
    CREATE INDEX IX_sms_reminder_batch_actor ON dbo.sms_reminder_batch(actorid,createdutc);
END
GO
IF OBJECT_ID(N'dbo.sms_reminder_item', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.sms_reminder_item (
        id int IDENTITY NOT NULL CONSTRAINT PK_sms_reminder_item PRIMARY KEY,
        batchid uniqueidentifier NOT NULL, rowid int NOT NULL, account nvarchar(45) NOT NULL,
        name nvarchar(200) NOT NULL, balance decimal(28,2) NOT NULL, mobile varchar(12) NULL,
        message nvarchar(max) NOT NULL, sourceversion varchar(30) NOT NULL,
        state varchar(16) NOT NULL, description nvarchar(200) NULL,
        claimedutc datetime2 NULL, finishedutc datetime2 NULL,
        CONSTRAINT FK_sms_reminder_item_batch FOREIGN KEY(batchid) REFERENCES dbo.sms_reminder_batch(id),
        CONSTRAINT UQ_sms_reminder_item_row UNIQUE(batchid,rowid),
        CONSTRAINT CK_sms_reminder_item_state CHECK (state IN ('Pending','Skipped','Blocked','Dispatching','Accepted','Rejected','Unknown')));
    CREATE INDEX IX_sms_reminder_item_pending ON dbo.sms_reminder_item(batchid,state,id);
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON dbo.sms_reminder_batch TO app_runtime;
    GRANT SELECT, INSERT ON dbo.sms_reminder_item TO app_runtime;
    GRANT UPDATE (state,description,claimedutc,finishedutc) ON dbo.sms_reminder_item TO app_runtime;
END
