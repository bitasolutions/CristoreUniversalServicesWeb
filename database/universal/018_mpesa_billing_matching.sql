-- Tenant: M14 M-Pesa matching provenance and least-privilege status updates.
-- SQL Server 2014. No historical backfill or business data changes.
SET XACT_ABORT ON;
IF OBJECT_ID(N'dbo.mpesa_billing_payment', N'U') IS NULL
   AND OBJECT_ID(N'dbo.regular_payment', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.mpesa_billing_payment (
        paymentid int NOT NULL CONSTRAINT PK_mpesa_billing_payment PRIMARY KEY,
        mpesaid int NOT NULL,
        CONSTRAINT FK_mpesa_billing_payment_payment FOREIGN KEY (paymentid) REFERENCES dbo.regular_payment(id));
    -- Multiple historical matches are retained after reversal. The receipt may later be soft-deleted by M09;
    -- its original id survives here and in mpesa_details_deleted, so intentionally no FK to mpesa_details.
    CREATE INDEX IX_mpesa_billing_payment_receipt ON dbo.mpesa_billing_payment(mpesaid, paymentid);
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    IF OBJECT_ID(N'dbo.mpesa_billing_payment', N'U') IS NOT NULL
        GRANT SELECT, INSERT ON dbo.mpesa_billing_payment TO app_runtime;
    IF OBJECT_ID(N'dbo.mpesa_details', N'U') IS NOT NULL
        GRANT UPDATE (status) ON dbo.mpesa_details TO app_runtime;
END
