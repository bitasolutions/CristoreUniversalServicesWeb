-- MASTER / CONTROL-PLANE ONLY. Owner 29 Dec 2026: a company with no licence gets the default one: one day at KES 1,500,
-- renewed monthly by default (LicenceRules.DefaultCharge/DefaultDays/DefaultPeriodMonths). The end date is the last usable
-- day, so the default ends TOMORROW in East Africa Time; after that the company is view only until peter renews it.
-- Only companies without a licence row are touched; existing licences are never changed. Safe to run again.
-- SQL Server 2014 compatible. Company databases are not touched.
IF DB_NAME() IN (N'master',N'model',N'msdb',N'tempdb',N'universal',N'CristoreServicesManagement_Test')
    THROW 50000, 'Run this migration in the dedicated tenant registry database.', 1;
IF OBJECT_ID(N'platform.TenantLicences',N'U') IS NULL
    THROW 50000, 'Apply master migration 0003_tenant_licences.sql first.', 1;
SET XACT_ABORT ON;
DECLARE @endsOn date = DATEADD(DAY, 1, CAST(DATEADD(HOUR, 3, SYSUTCDATETIME()) AS date));
DECLARE @added TABLE (TenantId uniqueidentifier NOT NULL PRIMARY KEY);
BEGIN TRANSACTION;
INSERT platform.TenantLicences (TenantId, EndsOn, Charge, PeriodMonths)
OUTPUT inserted.TenantId INTO @added
SELECT t.Id, @endsOn, 1500, 1
FROM platform.Tenants t WITH (UPDLOCK, HOLDLOCK)
WHERE NOT EXISTS (SELECT 1 FROM platform.TenantLicences l WITH (UPDLOCK, HOLDLOCK) WHERE l.TenantId = t.Id);
INSERT platform.TenantLicenceHistory (TenantId, OldEndsOn, NewEndsOn, Charge, PeriodMonths, Note, RecordedBy)
SELECT a.TenantId, NULL, @endsOn, 1500, 1, N'Default 1-day licence', N'system' FROM @added a;
COMMIT TRANSACTION;
