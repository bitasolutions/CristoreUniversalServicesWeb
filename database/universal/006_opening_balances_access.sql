-- TENANT: M05 opening balances. Additive only: no table/column/data change, no DELETE anywhere.
-- 1. Adds the opening-balances.write permission. The permission CHECK constraint is re-created with the
--    previous values plus the new one (widening only; every existing row stays valid).
-- 2. Least-privilege runtime access for the year-scoped opening/charges corrections (desktop CustomerOpeningBalance).
SET XACT_ABORT ON;
IF OBJECT_ID(N'app.UserPermissions', N'U') IS NULL
    THROW 50000, 'The approved secure web identity foundation is required.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission'
               AND definition LIKE N'%opening-balances.write%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission')
        ALTER TABLE app.UserPermissions DROP CONSTRAINT CK_Permission;
    ALTER TABLE app.UserPermissions WITH CHECK ADD CONSTRAINT CK_Permission CHECK (Permission IN (N'estates.read',N'estates.write',
        N'customers.read',N'customers.write',N'opening-balances.read',N'opening-balances.write',N'users.manage'));
    COMMIT TRANSACTION;
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    -- Read the OB/{account} line; correct only its amount (paid and all other statement history stay read-only).
    IF OBJECT_ID(N'dbo.customer_statement', N'U') IS NOT NULL
    BEGIN
        GRANT SELECT ON dbo.customer_statement TO app_runtime;
        GRANT UPDATE (amount) ON dbo.customer_statement TO app_runtime;
    END
    -- dbo.balance SELECT/INSERT/UPDATE and dbo.customer SELECT/UPDATE were granted by 005.
END
