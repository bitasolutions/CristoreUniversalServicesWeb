-- MASTER / CONTROL-PLANE ONLY. Correction for the applied 0001 code CHECK.
-- SQL Server 2014 compatible. Run in the dedicated master database.
-- No tables, columns, rows or applied migration files are removed/rewritten.
SET XACT_ABORT ON;
IF DB_NAME() IN (N'master',N'model',N'msdb',N'tempdb',N'universal',N'CristoreServicesManagement_Test')
    THROW 50000, 'Run this migration in the dedicated tenant registry database.', 1;
IF OBJECT_ID(N'platform.Tenants',N'U') IS NULL
    THROW 50000, 'Apply the master tenant registry foundation first.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    -- A newer, correctly named CHECK is safe to recognize on a manual re-run.
    -- Literal -/_ are removed before the alphanumeric check, avoiding the
    -- ambiguous SQL LIKE bracket set used by 0001.
    IF NOT EXISTS (
        SELECT 1 FROM sys.check_constraints
        WHERE parent_object_id=OBJECT_ID(N'platform.Tenants')
          AND name=N'CK_PlatformTenants_Code_v2'
    )
    BEGIN
        ALTER TABLE platform.Tenants WITH CHECK
        ADD CONSTRAINT CK_PlatformTenants_Code_v2 CHECK (
            DATALENGTH(Code) BETWEEN 2 AND 100
            AND DATALENGTH(Code)=DATALENGTH(RTRIM(Code))
            AND Code COLLATE Latin1_General_100_BIN2 LIKE N'[a-z0-9]%'
            AND REPLACE(REPLACE(Code,N'-',N''),N'_',N'') COLLATE Latin1_General_100_BIN2
                NOT LIKE N'%[^a-z0-9]%'
        );
    END;

    -- Validate/enable the new CHECK before removing the defective CHECK.
    -- Only a constraint is replaced; all table/column/data history is retained.
    ALTER TABLE platform.Tenants WITH CHECK CHECK CONSTRAINT CK_PlatformTenants_Code_v2;
    IF EXISTS (
        SELECT 1 FROM sys.check_constraints
        WHERE parent_object_id=OBJECT_ID(N'platform.Tenants')
          AND name=N'CK_PlatformTenants_Code'
    )
        ALTER TABLE platform.Tenants DROP CONSTRAINT CK_PlatformTenants_Code;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
