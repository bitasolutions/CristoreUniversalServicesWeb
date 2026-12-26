-- Tenant M26 addition (26 December 2026): simulated payments saved for real in Development. SQL Server 2014. Additive and replay-safe.
-- dbo.simulated_payment remembers each SIM... code queued by the automation simulator: the number its receipt / thank-you SMS goes to
-- (instead of the customer's), the scenario, who queued it, and when it was undone (reversed / deleted) by "Undo simulated payments".
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.simulated_payment', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.simulated_payment (
        transactionid varchar(30) NOT NULL CONSTRAINT PK_simulated_payment PRIMARY KEY,
        smsphone varchar(20) NOT NULL,
        scenario nvarchar(30) NULL,
        username nvarchar(100) NOT NULL,
        createdutc datetime2 NOT NULL,
        undoneutc datetime2 NULL,
        undonenote nvarchar(300) NULL);
    CREATE INDEX IX_simulated_payment_open ON dbo.simulated_payment(undoneutc, createdutc);
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE ON dbo.simulated_payment TO app_runtime;
GO
