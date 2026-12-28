-- Tenant addition (28 December 2026): Generate a year can leave out customers with no payment in 12 months who owe and set them
-- InActive. Each run records who it made inactive, and when and by whom each was reactivated. SQL Server 2014. Additive and replay-safe.
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.billing_run', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.billing_run_inactive', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.billing_run_inactive (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_billing_run_inactive PRIMARY KEY,
     runid int NOT NULL CONSTRAINT FK_billing_run_inactive_run REFERENCES dbo.billing_run(id),
     account varchar(45) NOT NULL,
     newbf decimal(10,2) NOT NULL,
     reactivatedutc datetime2 NULL,
     reactivatedby nvarchar(45) NULL);
    CREATE INDEX IX_billing_run_inactive_run ON dbo.billing_run_inactive(runid, id);
    CREATE INDEX IX_billing_run_inactive_account ON dbo.billing_run_inactive(account);
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL AND OBJECT_ID(N'dbo.billing_run_inactive', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON dbo.billing_run_inactive TO app_runtime;
    GRANT UPDATE (reactivatedutc, reactivatedby) ON dbo.billing_run_inactive TO app_runtime;
END
GO
