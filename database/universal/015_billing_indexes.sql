-- TENANT: M13 indexes for the desktop billing tables. Additive only: three non-unique, non-clustered indexes; no table, column or row
-- is changed. Without them every per-customer lookup during "Generate a year" and every M-Pesa duplicate check scans the whole table
-- under serializable locks (live tenants hold 78,000-120,000 statement rows and no index but the primary key; checked read-only
-- 19 December 2026). The desktop reads and writes these tables unchanged; its queries only get faster.
IF OBJECT_ID(N'dbo.balance', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.balance') AND name = N'IX_balance_account_year')
    CREATE INDEX IX_balance_account_year ON dbo.balance(account, [year]);
GO
IF OBJECT_ID(N'dbo.customer_statement', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.customer_statement') AND name = N'IX_customer_statement_account_billyear')
    CREATE INDEX IX_customer_statement_account_billyear ON dbo.customer_statement(cust_acc, billyear) INCLUDE (invoice_no, statementcomment);
GO
IF OBJECT_ID(N'dbo.paidtoday', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.paidtoday') AND name = N'IX_paidtoday_transactionno')
    CREATE INDEX IX_paidtoday_transactionno ON dbo.paidtoday(transactionno);
