-- MASTER / CONTROL-PLANE ONLY. Owner 29 Dec 2026: each company (tenant) has its own licence. SQL Server 2014 compatible.
-- Additive: platform.TenantLicences (one row per company) and a renewal history. No row = no licence set (active).
-- Kept off platform.Tenants on purpose: sessions are bound to that row's version, so a renewal must not change it.
-- Company databases are not touched; company admins cannot change a licence. Safe to run again.
IF DB_NAME() IN (N'master',N'model',N'msdb',N'tempdb',N'universal',N'CristoreServicesManagement_Test')
    THROW 50000, 'Run this migration in the dedicated tenant registry database.', 1;
IF OBJECT_ID(N'platform.Tenants',N'U') IS NULL
    THROW 50000, 'Apply the master tenant registry foundation first.', 1;
IF OBJECT_ID(N'platform.TenantLicences',N'U') IS NULL
    CREATE TABLE platform.TenantLicences (
        TenantId uniqueidentifier NOT NULL CONSTRAINT PK_TenantLicences PRIMARY KEY
            CONSTRAINT FK_TenantLicences_Tenant REFERENCES platform.Tenants(Id),
        EndsOn date NOT NULL,
        Charge decimal(18,2) NOT NULL CONSTRAINT CK_TenantLicences_Charge CHECK (Charge>0),
        PeriodMonths int NOT NULL CONSTRAINT CK_TenantLicences_Period CHECK (PeriodMonths BETWEEN 1 AND 120),
        UpdatedUtc datetime2 NOT NULL CONSTRAINT DF_TenantLicences_UpdatedUtc DEFAULT SYSUTCDATETIME()
    );
IF OBJECT_ID(N'platform.TenantLicenceHistory',N'U') IS NULL
    CREATE TABLE platform.TenantLicenceHistory (
        Id bigint IDENTITY NOT NULL CONSTRAINT PK_TenantLicenceHistory PRIMARY KEY,
        TenantId uniqueidentifier NOT NULL CONSTRAINT FK_TenantLicenceHistory_Tenant REFERENCES platform.Tenants(Id),
        OldEndsOn date NULL,
        NewEndsOn date NOT NULL,
        Charge decimal(18,2) NOT NULL CONSTRAINT CK_TenantLicenceHistory_Charge CHECK (Charge>0),
        PeriodMonths int NOT NULL CONSTRAINT CK_TenantLicenceHistory_Period CHECK (PeriodMonths BETWEEN 1 AND 120),
        Note nvarchar(200) NULL,
        RecordedBy nvarchar(100) NOT NULL,
        RecordedUtc datetime2 NOT NULL CONSTRAINT DF_TenantLicenceHistory_RecordedUtc DEFAULT SYSUTCDATETIME()
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name=N'IX_TenantLicenceHistory_Tenant' AND object_id=OBJECT_ID(N'platform.TenantLicenceHistory'))
    CREATE INDEX IX_TenantLicenceHistory_Tenant ON platform.TenantLicenceHistory(TenantId, Id DESC);
GO
IF DATABASE_PRINCIPAL_ID(N'tenant_registry_reader') IS NOT NULL
BEGIN
    GRANT SELECT ON platform.TenantLicences TO tenant_registry_reader;
    DENY INSERT,UPDATE,DELETE ON platform.TenantLicences TO tenant_registry_reader;
    GRANT SELECT ON platform.TenantLicenceHistory TO tenant_registry_reader;
    DENY INSERT,UPDATE,DELETE ON platform.TenantLicenceHistory TO tenant_registry_reader;
END;
