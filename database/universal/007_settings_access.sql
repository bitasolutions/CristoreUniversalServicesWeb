-- TENANT: M06 tenant settings (+ the permissions of the owner-approved M06–M10 batch). Additive only: no table/column/data change,
-- no DELETE. See docs/modules/M06-M10-settings-roles-messaging-mpesa-plan.md.
-- 1. Permission CHECK re-created with the previous values plus settings.*, messages.*, mpesa.* (widening only; every existing row stays valid).
-- 2. Least-privilege runtime access to the single-row settings tables (desktop CompanyDetail / SmsSettings).
SET XACT_ABORT ON;
IF OBJECT_ID(N'app.UserPermissions', N'U') IS NULL
    THROW 50000, 'The approved secure web identity foundation is required.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission'
               AND definition LIKE N'%mpesa.delete%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission')
        ALTER TABLE app.UserPermissions DROP CONSTRAINT CK_Permission;
    ALTER TABLE app.UserPermissions WITH CHECK ADD CONSTRAINT CK_Permission CHECK (Permission IN (N'estates.read',N'estates.write',
        N'customers.read',N'customers.write',N'opening-balances.read',N'opening-balances.write',N'settings.read',N'settings.write',
        N'messages.read',N'messages.write',N'messages.send',N'mpesa.read',N'mpesa.delete',N'users.manage'));
    COMMIT TRANSACTION;
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    -- Company header, logo, WhatsApp/M-Pesa switches (005 already granted SELECT).
    IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL GRANT SELECT, INSERT, UPDATE ON dbo.company_details TO app_runtime;
    -- SMS gateway/API settings.
    IF OBJECT_ID(N'dbo.tblsmssettings', N'U') IS NOT NULL GRANT SELECT, INSERT, UPDATE ON dbo.tblsmssettings TO app_runtime;
END
