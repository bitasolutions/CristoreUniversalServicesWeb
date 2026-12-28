-- Tenant addition (28 December 2026): SMS reminder lists keep the provider's message id and the delivery report.
-- Lists of more than 10 are sent with the provider's sendbulk; the server then asks getdlr for each accepted message.
-- SQL Server 2014. Additive and replay-safe; no existing rows change (old items simply have no message id).
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.sms_reminder_item', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.sms_reminder_item', N'messageid') IS NULL
    ALTER TABLE dbo.sms_reminder_item ADD messageid varchar(50) NULL;
GO
IF OBJECT_ID(N'dbo.sms_reminder_item', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.sms_reminder_item', N'delivery') IS NULL
    ALTER TABLE dbo.sms_reminder_item ADD delivery nvarchar(60) NULL;
GO
IF OBJECT_ID(N'dbo.sms_reminder_item', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.sms_reminder_item', N'deliverytime') IS NULL
    ALTER TABLE dbo.sms_reminder_item ADD deliverytime nvarchar(30) NULL;
GO
IF OBJECT_ID(N'dbo.sms_reminder_item', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.sms_reminder_item', N'dlrcheckedutc') IS NULL
    ALTER TABLE dbo.sms_reminder_item ADD dlrcheckedutc datetime2 NULL;
GO
IF OBJECT_ID(N'dbo.sms_reminder_item', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.sms_reminder_item', N'dlrchecks') IS NULL
    ALTER TABLE dbo.sms_reminder_item ADD dlrchecks int NOT NULL CONSTRAINT DF_sms_reminder_item_dlrchecks DEFAULT (0);
GO
IF OBJECT_ID(N'dbo.sms_reminder_item', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.sms_reminder_item') AND name = N'IX_sms_reminder_item_dlr')
    CREATE INDEX IX_sms_reminder_item_dlr ON dbo.sms_reminder_item(state, finishedutc) INCLUDE (messageid, delivery, dlrcheckedutc, dlrchecks);
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL AND OBJECT_ID(N'dbo.sms_reminder_item', N'U') IS NOT NULL
    GRANT UPDATE (messageid, delivery, deliverytime, dlrcheckedutc, dlrchecks) ON dbo.sms_reminder_item TO app_runtime;
GO
