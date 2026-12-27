-- Tenant addition (27 December 2026): a separate switch for payment receipts when a user matches M-Pesa payments by hand
-- (manual match and Match several). SQL Server 2014. Additive and replay-safe.
-- dbo.company_details.ManualMatchReceipt starts with the value of SendPaymentReceipt, which until now covered every match,
-- so nothing changes for a company until someone changes one of the two settings. SendPaymentReceipt keeps covering
-- automatic matching (and Buy Goods thank-you messages); the desktop still reads it as before.
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'ManualMatchReceipt') IS NULL
BEGIN
    ALTER TABLE dbo.company_details ADD ManualMatchReceipt bit NOT NULL CONSTRAINT DF_company_details_ManualMatchReceipt DEFAULT (0);
    EXEC (N'UPDATE dbo.company_details SET ManualMatchReceipt = ISNULL(SendPaymentReceipt, 0);');
END
GO
