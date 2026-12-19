-- TENANT: M09 M-Pesa payments and raw messages (desktop ProcessedMpesa / MpesaFullMessages). Additive only: no table, column or data
-- change. Least-privilege runtime access: read payments and raw messages; delete moves an unmatched payment to mpesa_details_deleted
-- (INSERT there, DELETE from mpesa_details) in one audited transaction. No UPDATE is granted on any of these tables.
-- See docs/modules/M09-mpesa-handoff.md.
SET XACT_ABORT ON;
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    IF OBJECT_ID(N'dbo.mpesa_details', N'U') IS NOT NULL GRANT SELECT, DELETE ON dbo.mpesa_details TO app_runtime;
    IF OBJECT_ID(N'dbo.mpesa_details_deleted', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.mpesa_details_deleted TO app_runtime;
    IF OBJECT_ID(N'dbo.mpesa_message', N'U') IS NOT NULL GRANT SELECT ON dbo.mpesa_message TO app_runtime;
END
