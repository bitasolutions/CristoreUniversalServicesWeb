-- TENANT: M10 M-Pesa API settings (desktop Frm/Config/MpesaApiSettings -> dbo.tblMpesaApiAuth). Additive only: no table, column or data
-- change. Least-privilege runtime access to the single-row settings table; secrets stay in the desktop-compatible columns and are never
-- returned by the API. See docs/modules/M10-mpesa-api-settings-handoff.md.
SET XACT_ABORT ON;
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL AND OBJECT_ID(N'dbo.tblMpesaApiAuth', N'U') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE ON dbo.tblMpesaApiAuth TO app_runtime;
