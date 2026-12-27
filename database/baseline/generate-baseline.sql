-- Generates database/baseline/000_desktop_schema.sql from a desktop database's catalog (structure only, no rows).
-- Run against KijaniWaste read-only: sqlcmd -y 0 -f 65001 -i gen-baseline.sql -o out.sql
SET NOCOUNT ON;
DECLARE @skipTable TABLE (name sysname PRIMARY KEY);
INSERT @skipTable VALUES
 -- created by web migrations 012-027
 (N'automation_log'),(N'billing_run'),(N'billing_run_line'),(N'customer_receipt'),(N'customer_receipt_allocation'),(N'document_counter'),
 (N'equity_api_auth'),(N'expense_payment'),(N'money_account'),(N'money_movement'),(N'monthly_reminder_run'),(N'mpesa_billing_payment'),
 (N'payment_inbox'),(N'payment_receipt_queue'),(N'regular_month_edit'),(N'regular_month_edit_effect'),(N'regular_payment'),
 (N'regular_payment_effect'),(N'regular_payment_reversal'),(N'sales_invoice'),(N'sales_invoice_line'),(N'simulated_payment'),
 (N'sms_reminder_batch'),(N'sms_reminder_item'),(N'supplier'),(N'SchemaJournal'),
 -- ad-hoc copies kept in one live database, not part of the desktop schema
 (N'Balances'),(N'balance060225'),(N'balance1'),(N'kijaniCredit'),(N'customer_01');
DECLARE @skipColumn TABLE (t sysname, c sysname, PRIMARY KEY (t, c));
INSERT @skipColumn VALUES
 (N'company_details',N'AccountPrefix'),(N'company_details',N'AutoMatch'),(N'company_details',N'ManualMatchReceipt'),(N'company_details',N'PaymentLinkHash'),
 (N'company_details',N'ReminderDay'),(N'company_details',N'ReminderEnabled'),(N'company_details',N'ReminderSinceUtc'),(N'company_details',N'ReminderTemplateId'),
 (N'company_details',N'ReminderTime'),(N'company_details',N'RequireIdNo'),
 (N'customer',N'IdNo'),(N'customer',N'SmsGatewayAllowed'),(N'customer',N'SystemAccountNo'),
 (N'monthly_expense',N'accountid'),(N'monthly_expense',N'duedate'),(N'monthly_expense',N'onaccount'),(N'monthly_expense',N'paymentmode'),
 (N'monthly_expense',N'reference'),(N'monthly_expense',N'supplierid'),
 (N'mpesa_details',N'BillRefNumber'),(N'mpesa_details',N'FromApi'),(N'mpesa_details',N'Ho'),
 (N'tblMpesaApiAuth',N'IsPaybill'),(N'tblMpesaApiAuth',N'PullEnabled'),(N'tblMpesaApiAuth',N'TillNumber');
DECLARE @skipIndex TABLE (name sysname PRIMARY KEY);
INSERT @skipIndex VALUES (N'IX_balance_account_year'),(N'IX_customer_statement_account_billyear'),(N'IX_paidtoday_transactionno'),
 (N'UX_customer_IdNo'),(N'UX_customer_SystemAccountNo');
DECLARE @skipModule TABLE (name sysname PRIMARY KEY);
INSERT @skipModule VALUES (N'sms_reminder_replace');

DECLARE @out TABLE (n int IDENTITY PRIMARY KEY, s nvarchar(max));
DECLARE @nl nchar(2) = NCHAR(13) + NCHAR(10);

INSERT @out(s) VALUES (N'-- Desktop business schema for a NEW company database (structure only; no rows).' + @nl +
 N'-- Generated from the desktop catalog; see database/baseline/README.md. Applied only by tenant provisioning, never to existing tenants.' + @nl +
 N'-- Web objects are left out: migrations 001+ create them on top of this baseline.' + @nl + N'SET ANSI_NULLS ON;' + @nl + N'SET QUOTED_IDENTIFIER ON;' + @nl + N'SET ANSI_PADDING ON;' + @nl + N'GO');

DECLARE @tables TABLE (object_id int PRIMARY KEY, name sysname);
INSERT @tables SELECT t.object_id, t.name FROM sys.tables t
WHERE t.schema_id=SCHEMA_ID(N'dbo') AND t.is_ms_shipped=0 AND t.name NOT IN (SELECT name FROM @skipTable);

DECLARE @cols TABLE (object_id int, column_id int, text nvarchar(max));
INSERT @cols
SELECT c.object_id, c.column_id,
    QUOTENAME(c.name) + N' ' +
    CASE WHEN c.is_computed=1 THEN N'AS ' + cc.definition + CASE WHEN cc.is_persisted=1 THEN N' PERSISTED' ELSE N'' END
    ELSE
        TYPE_NAME(c.user_type_id) +
        CASE WHEN TYPE_NAME(c.user_type_id) IN (N'varchar',N'char',N'varbinary',N'binary') THEN N'(' + CASE WHEN c.max_length=-1 THEN N'max' ELSE CONVERT(nvarchar(10),c.max_length) END + N')'
             WHEN TYPE_NAME(c.user_type_id) IN (N'nvarchar',N'nchar') THEN N'(' + CASE WHEN c.max_length=-1 THEN N'max' ELSE CONVERT(nvarchar(10),c.max_length/2) END + N')'
             WHEN TYPE_NAME(c.user_type_id) IN (N'decimal',N'numeric') THEN N'(' + CONVERT(nvarchar(10),c.precision) + N',' + CONVERT(nvarchar(10),c.scale) + N')'
             WHEN TYPE_NAME(c.user_type_id) IN (N'datetime2',N'time',N'datetimeoffset') THEN N'(' + CONVERT(nvarchar(10),c.scale) + N')'
             WHEN TYPE_NAME(c.user_type_id)=N'float' AND c.precision<>53 THEN N'(' + CONVERT(nvarchar(10),c.precision) + N')'
             ELSE N'' END +
        CASE WHEN c.collation_name IS NOT NULL AND c.collation_name<>N'SQL_Latin1_General_CP1_CI_AS' THEN N' COLLATE ' + c.collation_name ELSE N'' END +
        CASE WHEN c.is_identity=1 THEN N' IDENTITY(' + CONVERT(nvarchar(30),ic.seed_value) + N',' + CONVERT(nvarchar(30),ic.increment_value) + N')' ELSE N'' END +
        CASE WHEN c.is_nullable=1 THEN N' NULL' ELSE N' NOT NULL' END +
        ISNULL(N' CONSTRAINT ' + QUOTENAME(dc.name) + N' DEFAULT ' + dc.definition, N'')
    END
FROM sys.columns c
JOIN @tables t ON t.object_id=c.object_id
LEFT JOIN sys.computed_columns cc ON cc.object_id=c.object_id AND cc.column_id=c.column_id
LEFT JOIN sys.identity_columns ic ON ic.object_id=c.object_id AND ic.column_id=c.column_id
LEFT JOIN sys.default_constraints dc ON dc.parent_object_id=c.object_id AND dc.parent_column_id=c.column_id
WHERE NOT EXISTS (SELECT 1 FROM @skipColumn s WHERE s.t=t.name AND s.c=c.name);

-- Key/index column list helper is inlined as FOR XML PATH subqueries.
INSERT @out(s)
SELECT N'IF OBJECT_ID(N''dbo.' + t.name + N''', N''U'') IS NULL' + @nl + N'CREATE TABLE dbo.' + QUOTENAME(t.name) + N' (' + @nl + N'    ' +
    STUFF((SELECT N',' + @nl + N'    ' + x.text FROM @cols x WHERE x.object_id=t.object_id ORDER BY x.column_id FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 7, N'') +
    ISNULL((SELECT N',' + @nl + N'    CONSTRAINT ' + QUOTENAME(i.name) + N' PRIMARY KEY ' + CASE WHEN i.type=1 THEN N'CLUSTERED' ELSE N'NONCLUSTERED' END + N' (' +
        STUFF((SELECT N', ' + QUOTENAME(c.name) + CASE WHEN k.is_descending_key=1 THEN N' DESC' ELSE N'' END FROM sys.index_columns k JOIN sys.columns c ON c.object_id=k.object_id AND c.column_id=k.column_id
               WHERE k.object_id=i.object_id AND k.index_id=i.index_id AND k.is_included_column=0 ORDER BY k.key_ordinal FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') + N')'
        FROM sys.indexes i WHERE i.object_id=t.object_id AND i.is_primary_key=1), N'') +
    @nl + N');' + @nl + N'GO'
FROM @tables t ORDER BY t.name;

-- Unique constraints and indexes (other than primary keys).
INSERT @out(s)
SELECT N'IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N''dbo.' + t.name + N''') AND name=N''' + i.name + N''')' + @nl +
    CASE WHEN i.is_unique_constraint=1
         THEN N'ALTER TABLE dbo.' + QUOTENAME(t.name) + N' ADD CONSTRAINT ' + QUOTENAME(i.name) + N' UNIQUE ' + CASE WHEN i.type=1 THEN N'CLUSTERED' ELSE N'NONCLUSTERED' END + N' ('
         ELSE N'CREATE ' + CASE WHEN i.is_unique=1 THEN N'UNIQUE ' ELSE N'' END + CASE WHEN i.type=1 THEN N'CLUSTERED' ELSE N'NONCLUSTERED' END + N' INDEX ' + QUOTENAME(i.name) + N' ON dbo.' + QUOTENAME(t.name) + N' (' END +
    STUFF((SELECT N', ' + QUOTENAME(c.name) + CASE WHEN k.is_descending_key=1 THEN N' DESC' ELSE N'' END FROM sys.index_columns k JOIN sys.columns c ON c.object_id=k.object_id AND c.column_id=k.column_id
           WHERE k.object_id=i.object_id AND k.index_id=i.index_id AND k.is_included_column=0 ORDER BY k.key_ordinal FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') + N')' +
    ISNULL(N' INCLUDE (' + STUFF((SELECT N', ' + QUOTENAME(c.name) FROM sys.index_columns k JOIN sys.columns c ON c.object_id=k.object_id AND c.column_id=k.column_id
           WHERE k.object_id=i.object_id AND k.index_id=i.index_id AND k.is_included_column=1 ORDER BY c.name FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') + N')', N'') +
    ISNULL(N' WHERE ' + i.filter_definition, N'') + N';' + @nl + N'GO'
FROM @tables t JOIN sys.indexes i ON i.object_id=t.object_id
WHERE i.type>0 AND i.is_primary_key=0 AND i.name NOT IN (SELECT name FROM @skipIndex)
ORDER BY t.name, i.name;

-- Check constraints (desktop only).
INSERT @out(s)
SELECT N'IF OBJECT_ID(N''dbo.' + ck.name + N''', N''C'') IS NULL' + @nl + N'ALTER TABLE dbo.' + QUOTENAME(t.name) + N' WITH CHECK ADD CONSTRAINT ' + QUOTENAME(ck.name) + N' CHECK ' + ck.definition + N';' + @nl + N'GO'
FROM @tables t JOIN sys.check_constraints ck ON ck.parent_object_id=t.object_id
WHERE ck.name NOT IN (N'CK_company_details_ReminderDay')
ORDER BY t.name, ck.name;

-- Foreign keys between desktop tables.
INSERT @out(s)
SELECT N'IF OBJECT_ID(N''dbo.' + fk.name + N''', N''F'') IS NULL' + @nl + N'ALTER TABLE dbo.' + QUOTENAME(t.name) + N' WITH CHECK ADD CONSTRAINT ' + QUOTENAME(fk.name) + N' FOREIGN KEY (' +
    STUFF((SELECT N', ' + QUOTENAME(COL_NAME(f.parent_object_id, f.parent_column_id)) FROM sys.foreign_key_columns f WHERE f.constraint_object_id=fk.object_id ORDER BY f.constraint_column_id FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') +
    N') REFERENCES dbo.' + QUOTENAME(OBJECT_NAME(fk.referenced_object_id)) + N' (' +
    STUFF((SELECT N', ' + QUOTENAME(COL_NAME(f.referenced_object_id, f.referenced_column_id)) FROM sys.foreign_key_columns f WHERE f.constraint_object_id=fk.object_id ORDER BY f.constraint_column_id FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') + N')' +
    CASE fk.delete_referential_action WHEN 1 THEN N' ON DELETE CASCADE' WHEN 2 THEN N' ON DELETE SET NULL' WHEN 3 THEN N' ON DELETE SET DEFAULT' ELSE N'' END +
    CASE fk.update_referential_action WHEN 1 THEN N' ON UPDATE CASCADE' WHEN 2 THEN N' ON UPDATE SET NULL' WHEN 3 THEN N' ON UPDATE SET DEFAULT' ELSE N'' END + N';' + @nl + N'GO'
FROM @tables t JOIN sys.foreign_keys fk ON fk.parent_object_id=t.object_id
WHERE fk.referenced_object_id IN (SELECT object_id FROM @tables)
  AND NOT EXISTS (SELECT 1 FROM sys.foreign_key_columns f JOIN @skipColumn s ON s.t=t.name AND s.c=COL_NAME(f.parent_object_id, f.parent_column_id) WHERE f.constraint_object_id=fk.object_id)
ORDER BY t.name, fk.name;

-- Views first, then procedures and functions; each created through EXEC so it can sit behind a guard.
INSERT @out(s)
SELECT N'IF OBJECT_ID(N''dbo.' + o.name + N''') IS NULL' + @nl + N'EXEC(N''' + REPLACE(m.definition, N'''', N'''''') + N''');' + @nl + N'GO'
FROM sys.objects o JOIN sys.sql_modules m ON m.object_id=o.object_id
WHERE o.schema_id=SCHEMA_ID(N'dbo') AND o.is_ms_shipped=0 AND o.type IN ('V','P','FN','IF','TF') AND o.name NOT IN (SELECT name FROM @skipModule)
ORDER BY CASE o.type WHEN 'V' THEN 0 ELSE 1 END, o.name;

SELECT s FROM @out ORDER BY n;
