-- Tenant M25: monthly balance reminders (25 December 2026).
-- SQL Server 2014. Additive and replay-safe. Desktop tables that are absent (a new tenant) are skipped, as in 022-024.
-- 1. dbo.company_details: ReminderEnabled (off by default), ReminderDay 1-28, ReminderTime HH:mm EAT, ReminderTemplateId,
--    ReminderSinceUtc (last time it was switched on or its day/time changed; earlier scheduled days are not caught up).
-- 2. dbo.sms_reminder_batch.automatic: lists queued by the monthly scheduler (actorid 0).
-- 3. dbo.monthly_reminder_run: one row per month, so a company is sent its monthly reminder at most once.
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'ReminderEnabled') IS NULL
    ALTER TABLE dbo.company_details ADD ReminderEnabled bit NOT NULL CONSTRAINT DF_company_details_ReminderEnabled DEFAULT (0);
GO
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'ReminderDay') IS NULL
    ALTER TABLE dbo.company_details ADD ReminderDay tinyint NULL
        CONSTRAINT CK_company_details_ReminderDay CHECK (ReminderDay BETWEEN 1 AND 28);
GO
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'ReminderTime') IS NULL
    ALTER TABLE dbo.company_details ADD ReminderTime char(5) NULL;
GO
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'ReminderTemplateId') IS NULL
    ALTER TABLE dbo.company_details ADD ReminderTemplateId int NULL;
GO
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'ReminderSinceUtc') IS NULL
    ALTER TABLE dbo.company_details ADD ReminderSinceUtc datetime2 NULL;
GO
IF COL_LENGTH(N'dbo.sms_reminder_batch', N'automatic') IS NULL
    ALTER TABLE dbo.sms_reminder_batch ADD automatic bit NOT NULL CONSTRAINT DF_sms_reminder_batch_automatic DEFAULT (0);
GO
IF OBJECT_ID(N'dbo.monthly_reminder_run', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.monthly_reminder_run (
        id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_monthly_reminder_run PRIMARY KEY,
        [year] int NOT NULL,
        [month] tinyint NOT NULL,
        status varchar(10) NOT NULL CONSTRAINT CK_monthly_reminder_run_status CHECK (status IN ('sending','done','blocked')),
        batchid uniqueidentifier NULL,
        startedutc datetime2 NOT NULL,
        attemptdate date NOT NULL,
        finishedutc datetime2 NULL,
        queued int NOT NULL CONSTRAINT DF_monthly_reminder_run_queued DEFAULT (0),
        skipped int NOT NULL CONSTRAINT DF_monthly_reminder_run_skipped DEFAULT (0),
        sent int NULL,
        failed int NULL,
        message nvarchar(200) NULL,
        CONSTRAINT UQ_monthly_reminder_run_month UNIQUE ([year],[month]));
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE ON dbo.monthly_reminder_run TO app_runtime;
GO
