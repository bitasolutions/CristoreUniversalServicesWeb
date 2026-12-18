-- TENANT DATABASE. Add secure web role metadata; preserve all legacy identities/data.
-- Apply explicitly after 001_web_foundation.sql (or the existing isolated foundation).
-- No automatic promotion of existing users. Role assignment is an audited operator action.
SET XACT_ABORT ON;
IF OBJECT_ID(N'app.Users',N'U') IS NULL
    THROW 50000, 'The approved secure web identity foundation is required.', 1;
IF COL_LENGTH(N'app.Users',N'RoleName') IS NULL
BEGIN
    ALTER TABLE app.Users ADD RoleName nvarchar(50) COLLATE Latin1_General_100_BIN2
        NOT NULL CONSTRAINT DF_WebUsers_RoleName DEFAULT N'user' WITH VALUES;
END;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.Users') AND name=N'CK_WebUsers_RoleName')
    ALTER TABLE app.Users WITH CHECK ADD CONSTRAINT CK_WebUsers_RoleName
        CHECK (RoleName IN (N'user',N'admin') AND DATALENGTH(RoleName) IN (8,10)
            AND DATALENGTH(RoleName)=DATALENGTH(RTRIM(RoleName)));
GO
-- Audit privileged role changes, including changes made by deployment/DB operators.
CREATE TRIGGER app.TR_WebUsers_RoleAudit ON app.Users AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId)
    SELECT i.Id,N'RoleChanged',N'User',i.Id,
        N'Role changed from '+d.RoleName+N' to '+i.RoleName+N' by database principal '+ORIGINAL_LOGIN(),
        SYSUTCDATETIME(),CONVERT(nvarchar(36),NEWID())
    FROM inserted i INNER JOIN deleted d ON i.Id=d.Id
    WHERE i.RoleName<>d.RoleName;
END;
