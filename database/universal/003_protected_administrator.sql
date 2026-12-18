-- TENANT: owner-authorized bootstrap account. Never reset on migration replay.
SET XACT_ABORT ON;
CREATE TABLE app.Roles (
 Code nvarchar(50) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
 Name nvarchar(50) NOT NULL
);
INSERT app.Roles(Code,Name) VALUES(N'admin',N'Admin'),(N'user',N'User');
ALTER TABLE app.Users ADD
 MustChangePassword bit NOT NULL CONSTRAINT DF_Users_MustChangePassword DEFAULT 0 WITH VALUES,
 IsProtectedAdministrator bit NOT NULL CONSTRAINT DF_Users_Protected DEFAULT 0 WITH VALUES;
GO
ALTER TABLE app.Users ADD CONSTRAINT FK_Users_Roles FOREIGN KEY(RoleName) REFERENCES app.Roles(Code);
ALTER TABLE app.Users ADD CONSTRAINT CK_Users_ProtectedAdmin CHECK(IsProtectedAdministrator=0 OR (RoleName=N'admin' AND Username=N'peter' AND Enabled=1));
CREATE UNIQUE INDEX UX_Users_ProtectedAdministrator ON app.Users(IsProtectedAdministrator) WHERE IsProtectedAdministrator=1;
GO
IF EXISTS(SELECT 1 FROM app.Users WHERE Username=N'peter')
 THROW 50000, 'Reserved bootstrap username already exists. Review without promoting or resetting the account.',1;
INSERT app.Users(Username,PasswordHash,SecurityStamp,RoleName,MustChangePassword,IsProtectedAdministrator)
VALUES(N'peter',N'AQAAAAIAAYagAAAAEJaElsmmInvcywpaejtVcWRqKbFp+5pd2bskAEXdtws8vRNNYvofz/eDkIk/eTZADQ==',CONVERT(nvarchar(36),NEWID()),N'admin',1,1);
INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId)
SELECT Id,N'BootstrapAdministratorCreated',N'User',Id,N'Owner-authorized protected tenant administrator; password change required.',SYSUTCDATETIME(),CONVERT(nvarchar(36),NEWID()) FROM app.Users WHERE IsProtectedAdministrator=1;
GO
CREATE TRIGGER app.TR_Users_ProtectAdministrator ON app.Users AFTER UPDATE,DELETE
AS
BEGIN
 SET NOCOUNT ON;
 IF EXISTS(SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.Id=d.Id WHERE d.IsProtectedAdministrator=1 AND
 (i.Id IS NULL OR i.IsProtectedAdministrator<>1 OR i.RoleName<>d.RoleName OR i.Username<>d.Username OR i.Enabled<>1))
 THROW 50000,'The protected administrator identity and role are permanent.',1;
 IF EXISTS(SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id WHERE i.IsProtectedAdministrator<>d.IsProtectedAdministrator)
 THROW 50000,'Protected administrator status is immutable.',1;
END;
GO
-- Actor and old hash come from the authenticated API, never a browser target user ID.
-- Ownership chaining grants password writes without granting table UPDATE permission.
CREATE PROCEDURE app.ChangeOwnPassword
 @ActorId bigint,@OldHash nvarchar(1000),@Stamp nvarchar(36),@NewHash nvarchar(1000),@NewStamp nvarchar(36),@CorrelationId nvarchar(100)
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 BEGIN TRANSACTION;
 UPDATE app.Users SET PasswordHash=@NewHash,SecurityStamp=@NewStamp,MustChangePassword=0,FailedAttempts=0,LockedUntilUtc=NULL
 WHERE Id=@ActorId AND PasswordHash=@OldHash AND SecurityStamp=@Stamp AND Enabled=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @@ROWCOUNT<>1 BEGIN ROLLBACK; SELECT CAST(0 AS bit); RETURN; END;
 INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId)
 VALUES(@ActorId,N'PasswordChanged',N'User',@ActorId,N'Password changed by account owner; previous sessions revoked.',SYSUTCDATETIME(),@CorrelationId);
 COMMIT; SELECT CAST(1 AS bit);
END;
GO
GRANT EXECUTE ON app.ChangeOwnPassword TO app_runtime;
