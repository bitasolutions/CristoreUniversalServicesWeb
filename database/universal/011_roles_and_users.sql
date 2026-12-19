-- TENANT: M07 roles with default permissions and web user management. Additive only: no table or column is dropped and no
-- existing user, role assignment or individual permission is changed. See docs/modules/M07-roles-users-handoff.md.
-- 1. app.Roles gains a numeric Id (audit EntityId) and a unique display name; the built-in Admin/User rows are protected.
-- 2. The users' role CHECK no longer lists admin/user only: FK_Users_Roles keeps a role valid (format check stays).
-- 3. app.RolePermissions: a role's default permissions. Effective permissions = role defaults + individual app.UserPermissions.
--    Admin has no rows: it keeps full access in code. Owner decision: the built-in User role gets every permission
--    except users.manage.
-- 4. app.ResetUserPassword: the only password write besides app.ChangeOwnPassword; it refuses the protected administrator.
-- 5. Least-privilege runtime grants for the Users and Roles screens.
SET XACT_ABORT ON;
IF OBJECT_ID(N'app.Roles', N'U') IS NULL OR OBJECT_ID(N'app.UserPermissions', N'U') IS NULL
    THROW 50000, 'The approved secure web identity foundation and protected administrator are required.', 1;
IF COL_LENGTH(N'app.Roles', N'Id') IS NULL
    ALTER TABLE app.Roles ADD Id int IDENTITY(1,1) NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'app.Roles') AND name=N'UX_Roles_Id')
    CREATE UNIQUE INDEX UX_Roles_Id ON app.Roles(Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'app.Roles') AND name=N'UX_Roles_Name')
    CREATE UNIQUE INDEX UX_Roles_Name ON app.Roles(Name);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.Users') AND name=N'CK_Users_RoleNameFormat')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.Users') AND name=N'CK_WebUsers_RoleName')
        ALTER TABLE app.Users DROP CONSTRAINT CK_WebUsers_RoleName;
    ALTER TABLE app.Users WITH CHECK ADD CONSTRAINT CK_Users_RoleNameFormat
        CHECK (DATALENGTH(RoleName) > 0 AND DATALENGTH(RoleName) = DATALENGTH(RTRIM(LTRIM(RoleName))));
    COMMIT TRANSACTION;
END
GO
IF OBJECT_ID(N'app.RolePermissions', N'U') IS NULL
BEGIN
    CREATE TABLE app.RolePermissions (
     RoleCode nvarchar(50) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT FK_RolePermissions_Roles REFERENCES app.Roles(Code),
     Permission nvarchar(100) NOT NULL,
     CONSTRAINT PK_RolePermissions PRIMARY KEY (RoleCode, Permission),
     -- Admin's access is implicit and complete; it never carries rows.
     CONSTRAINT CK_RolePermissions_NotAdmin CHECK (RoleCode <> N'admin'),
     -- Same list as CK_Permission on app.UserPermissions: widen both together when a permission is added.
     CONSTRAINT CK_RolePermissions_Permission CHECK (Permission IN (N'estates.read',N'estates.write',N'customers.read',N'customers.write',
        N'opening-balances.read',N'opening-balances.write',N'settings.read',N'settings.write',N'messages.read',N'messages.write',
        N'messages.send',N'mpesa.read',N'mpesa.delete',N'users.manage')));
    INSERT app.RolePermissions(RoleCode, Permission)
    SELECT N'user', p FROM (VALUES (N'estates.read'),(N'estates.write'),(N'customers.read'),(N'customers.write'),(N'opening-balances.read'),
        (N'opening-balances.write'),(N'settings.read'),(N'settings.write'),(N'messages.read'),(N'messages.write'),(N'messages.send'),
        (N'mpesa.read'),(N'mpesa.delete')) AS v(p)
    WHERE EXISTS (SELECT 1 FROM app.Roles WHERE Code = N'user');
END
GO
CREATE TRIGGER app.TR_Roles_ProtectBuiltIn ON app.Roles AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.Code = d.Code
               WHERE d.Code IN (N'admin', N'user') AND (i.Code IS NULL OR i.Name <> d.Name COLLATE Latin1_General_100_BIN2))
        THROW 50000, 'The built-in Admin and User roles cannot be renamed or deleted.', 1;
    IF UPDATE(Code) THROW 50000, 'A role code is permanent.', 1;
END;
GO
-- Admin-initiated reset: sets a temporary password that must be changed at next login, unlocks the account and revokes its
-- sessions (new stamp). The caller's authority (users.manage, Admin-only targets) is checked by the API; this procedure also
-- refuses the protected administrator, whose password only he may change, and the caller's own account.
CREATE PROCEDURE app.ResetUserPassword
 @ActorId bigint, @UserId bigint, @NewHash nvarchar(1000), @NewStamp nvarchar(36), @CorrelationId nvarchar(100)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF @ActorId = @UserId BEGIN SELECT CAST(0 AS bit); RETURN; END;
    BEGIN TRANSACTION;
    UPDATE app.Users SET PasswordHash=@NewHash, SecurityStamp=@NewStamp, MustChangePassword=1, FailedAttempts=0, LockedUntilUtc=NULL
    WHERE Id=@UserId AND IsProtectedAdministrator=0;
    IF @@ROWCOUNT <> 1 BEGIN ROLLBACK; SELECT CAST(0 AS bit); RETURN; END;
    INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId)
    VALUES(@ActorId,N'UserPasswordReset',N'User',@UserId,N'Temporary password set by a user manager; change required at next login; sessions revoked.',SYSUTCDATETIME(),@CorrelationId);
    COMMIT; SELECT CAST(1 AS bit);
END;
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    GRANT INSERT, DELETE ON app.Roles TO app_runtime;
    GRANT UPDATE (Name) ON app.Roles TO app_runtime;
    GRANT INSERT, DELETE ON app.RolePermissions TO app_runtime;
    GRANT INSERT, DELETE ON app.UserPermissions TO app_runtime;
    -- New accounts; role and enabled changes. Password columns stay writable only through the two procedures.
    GRANT INSERT ON app.Users TO app_runtime;
    GRANT UPDATE (RoleName, Enabled) ON app.Users TO app_runtime;
    GRANT EXECUTE ON app.ResetUserPassword TO app_runtime;
END
