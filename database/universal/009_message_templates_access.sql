-- TENANT: M08 message templates (desktop Frm/Communication/Templates/SmsTemplate -> dbo.TblSms). Additive only: no table, column or
-- data change, and no DELETE (the desktop has no template delete). Least-privilege runtime access for list, create and update.
-- See docs/modules/M08-message-templates-handoff.md.
SET XACT_ABORT ON;
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL AND OBJECT_ID(N'dbo.TblSms', N'U') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE ON dbo.TblSms TO app_runtime;
