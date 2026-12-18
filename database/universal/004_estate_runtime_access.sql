-- TENANT: M03 estates. Least-privilege runtime access to the canonical desktop dbo.estate table.
-- Additive only: no table/column/data change. The desktop has no delete, so none is granted.
-- Guarded so a tenant database without the desktop schema (empty isolated target) still migrates;
-- such a tenant must have dbo.estate provisioned and this grant applied deliberately before estates work.
SET XACT_ABORT ON;
IF OBJECT_ID(N'dbo.estate', N'U') IS NOT NULL AND DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE ON dbo.estate TO app_runtime;
