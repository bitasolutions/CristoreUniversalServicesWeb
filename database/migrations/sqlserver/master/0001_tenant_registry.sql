-- MASTER / CONTROL-PLANE ONLY. Pending owner application. SQL Server 2014 compatible.
-- Use the explicit migrate-master command against a dedicated registry database.
-- No tenant databases, business tables, accounts or seed tenants are created here.
IF DB_NAME() IN (N'master',N'model',N'msdb',N'tempdb',N'universal',N'CristoreServicesManagement_Test')
    THROW 50000, 'Use a dedicated control-plane database, not a tenant or system database.', 1;
IF SCHEMA_ID(N'platform') IS NULL EXEC(N'CREATE SCHEMA platform AUTHORIZATION dbo');
GO
CREATE TABLE platform.Tenants (
    Id uniqueidentifier NOT NULL CONSTRAINT PK_PlatformTenants PRIMARY KEY,
    Code nvarchar(50) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Name nvarchar(150) NOT NULL,
    ConnectionName nvarchar(100) COLLATE Latin1_General_100_CI_AS NOT NULL,
    DatabaseServerName nvarchar(128) COLLATE Latin1_General_100_CI_AS NOT NULL,
    DatabaseName nvarchar(128) COLLATE Latin1_General_100_CI_AS NOT NULL,
    Enabled bit NOT NULL CONSTRAINT DF_PlatformTenants_Enabled DEFAULT (0),
    CreatedUtc datetime2 NOT NULL CONSTRAINT DF_PlatformTenants_CreatedUtc DEFAULT SYSUTCDATETIME(),
    [Version] rowversion NOT NULL,
    CONSTRAINT UQ_PlatformTenants_Code UNIQUE (Code),
    CONSTRAINT UQ_PlatformTenants_ConnectionName UNIQUE (ConnectionName),
    CONSTRAINT UQ_PlatformTenants_Database UNIQUE (DatabaseServerName,DatabaseName),
    CONSTRAINT CK_PlatformTenants_Id CHECK (Id<>'00000000-0000-0000-0000-000000000000'),
    CONSTRAINT CK_PlatformTenants_Code CHECK (
        LEN(Code) BETWEEN 1 AND 50 AND Code LIKE N'[a-z0-9]%'
        AND Code NOT LIKE N'%[^a-z0-9_-]%' AND DATALENGTH(Code)=DATALENGTH(RTRIM(Code))),
    CONSTRAINT CK_PlatformTenants_Name CHECK (LEN(LTRIM(RTRIM(Name)))>0),
    CONSTRAINT CK_PlatformTenants_Connection CHECK (LEN(LTRIM(RTRIM(ConnectionName)))>0 AND ConnectionName<>N'Master'),
    CONSTRAINT CK_PlatformTenants_Server CHECK (LEN(LTRIM(RTRIM(DatabaseServerName)))>0),
    CONSTRAINT CK_PlatformTenants_Database CHECK (LEN(LTRIM(RTRIM(DatabaseName)))>0 AND DatabaseName NOT IN (N'master',N'model',N'msdb',N'tempdb'))
);
CREATE TABLE platform.TenantRegistryAudit (
    Id bigint IDENTITY NOT NULL CONSTRAINT PK_TenantRegistryAudit PRIMARY KEY,
    TenantId uniqueidentifier NOT NULL,
    Action nvarchar(10) NOT NULL,
    OldCode nvarchar(50) NULL, NewCode nvarchar(50) NULL,
    OldConnectionName nvarchar(100) NULL, NewConnectionName nvarchar(100) NULL,
    OldServer nvarchar(128) NULL, NewServer nvarchar(128) NULL,
    OldDatabase nvarchar(128) NULL, NewDatabase nvarchar(128) NULL,
    OldEnabled bit NULL, NewEnabled bit NULL,
    DatabaseActor nvarchar(128) NOT NULL,
    RecordedUtc datetime2 NOT NULL
);
GO
CREATE TRIGGER platform.TR_Tenants_Audit ON platform.Tenants AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    INSERT platform.TenantRegistryAudit
        (TenantId,Action,OldCode,NewCode,OldConnectionName,NewConnectionName,OldServer,NewServer,
         OldDatabase,NewDatabase,OldEnabled,NewEnabled,DatabaseActor,RecordedUtc)
    SELECT COALESCE(i.Id,d.Id),
        CASE WHEN d.Id IS NULL THEN N'Insert' WHEN i.Id IS NULL THEN N'Delete' ELSE N'Update' END,
        d.Code,i.Code,d.ConnectionName,i.ConnectionName,d.DatabaseServerName,i.DatabaseServerName,
        d.DatabaseName,i.DatabaseName,d.Enabled,i.Enabled,ORIGINAL_LOGIN(),SYSUTCDATETIME()
    FROM inserted i FULL OUTER JOIN deleted d ON i.Id=d.Id;
END;
GO
CREATE ROLE tenant_registry_reader;
GRANT SELECT ON platform.Tenants TO tenant_registry_reader;
DENY INSERT,UPDATE,DELETE ON platform.Tenants TO tenant_registry_reader;
DENY INSERT,UPDATE,DELETE ON platform.TenantRegistryAudit TO tenant_registry_reader;
