-- Tenant M19.2: owner-approved replacement of a user's previous reminder list (24 December 2026).
-- SQL Server 2014. Additive: one procedure and its EXECUTE grant. Runtime keeps no table DELETE permission;
-- ownership chaining lets it remove only the calling user's own lists that are no longer sending.
SET XACT_ABORT ON;
IF OBJECT_ID(N'dbo.sms_reminder_replace', N'P') IS NULL
    EXEC(N'CREATE PROCEDURE dbo.sms_reminder_replace AS RETURN 0;');
GO
-- @ActorId comes from the authenticated API session, never from the browser.
-- A list still sending (a Pending item before its expiry) is kept; expired and finished lists are removed.
ALTER PROCEDURE dbo.sms_reminder_replace @ActorId bigint, @Keep uniqueidentifier, @NowUtc datetime2
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @old TABLE(id uniqueidentifier PRIMARY KEY);
    INSERT @old(id)
    SELECT b.id FROM dbo.sms_reminder_batch b
    WHERE b.actorid=@ActorId AND b.id<>@Keep
      AND (b.expiresutc<=@NowUtc OR NOT EXISTS(SELECT 1 FROM dbo.sms_reminder_item i WHERE i.batchid=b.id AND i.state='Pending'));
    DELETE i FROM dbo.sms_reminder_item i JOIN @old o ON o.id=i.batchid;
    DELETE b FROM dbo.sms_reminder_batch b JOIN @old o ON o.id=b.id;
    SELECT COUNT(*) FROM @old;
END;
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
    GRANT EXECUTE ON dbo.sms_reminder_replace TO app_runtime;
