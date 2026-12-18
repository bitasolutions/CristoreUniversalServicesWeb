-- TENANT: M04 customers. Least-privilege runtime access to the canonical desktop tables used by
-- customer list/create/edit (desktop Customer.SaveCustomer parity). Additive only: no table/column/data change.
-- No DELETE anywhere. Each grant is guarded so a tenant without the desktop schema still migrates;
-- such a tenant needs the desktop tables provisioned and these grants applied deliberately.
SET XACT_ABORT ON;
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    IF OBJECT_ID(N'dbo.customer', N'U') IS NOT NULL GRANT SELECT, INSERT, UPDATE ON dbo.customer TO app_runtime;
    -- Opening-balance line on create only (no update of statement history).
    IF OBJECT_ID(N'dbo.customer_statement', N'U') IS NOT NULL GRANT INSERT ON dbo.customer_statement TO app_runtime;
    -- Cash/Monthly balance row on create (insert, then the desktop's prepaid-month and opening updates).
    IF OBJECT_ID(N'dbo.balance', N'U') IS NOT NULL GRANT SELECT, INSERT, UPDATE ON dbo.balance TO app_runtime;
    -- Customer account numbering.
    IF OBJECT_ID(N'dbo.system_code', N'U') IS NOT NULL GRANT SELECT, UPDATE ON dbo.system_code TO app_runtime;
    -- CurrentMonthAsStartMonth setting (read only).
    IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL GRANT SELECT ON dbo.company_details TO app_runtime;
END
