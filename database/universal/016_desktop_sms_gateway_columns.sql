-- TENANT: bring older desktop databases up to the desktop columns the web reads. Additive and replay-safe.
-- The desktop adds these in Upgrade/TableUpdates/Update002.cs (ALTER TABLE ... ADD ... bit NOT NULL DEFAULT 0). A database
-- last opened by an older desktop build (found on a restored KijaniWaste, 21 December 2026) lacks company_details.UseSmsGatewayApp,
-- so Settings failed with "Invalid column name". Each column is added only where its table exists and the column does not;
-- existing rows get 0, the desktop default. Nothing is dropped or changed.
IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.company_details', N'UseSmsGatewayApp') IS NULL
    ALTER TABLE dbo.company_details ADD UseSmsGatewayApp bit NOT NULL CONSTRAINT DF_company_details_UseSmsGatewayApp DEFAULT 0;
GO
IF OBJECT_ID(N'dbo.customer', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.customer', N'SmsGatewayAllowed') IS NULL
    ALTER TABLE dbo.customer ADD SmsGatewayAllowed bit NOT NULL CONSTRAINT DF_customer_SmsGatewayAllowed DEFAULT 0;
