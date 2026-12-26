-- Tenant M22 correction (26 December 2026). SQL Server 2014. Additive and replay-safe.
-- These two changes were added to 023_payment_intake.sql after 023 had already been applied to the Development tenants;
-- 023 is restored to its applied text and the changes live here instead.
-- 1. dbo.payment_inbox.nextattemptutc: a failed processing attempt waits until this time before it is retried.
-- 2. app_runtime may DELETE from dbo.equity_api_auth (removing a saved Equity login).
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.payment_inbox', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.payment_inbox', N'nextattemptutc') IS NULL
    ALTER TABLE dbo.payment_inbox ADD nextattemptutc datetime2 NULL;
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL AND OBJECT_ID(N'dbo.equity_api_auth', N'U') IS NOT NULL
    GRANT DELETE ON dbo.equity_api_auth TO app_runtime;
GO
