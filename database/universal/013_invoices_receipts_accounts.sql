-- TENANT: M12 invoices for credit customers, payments received and money accounts. Additive only: no table or column is dropped
-- and no existing row is changed. The desktop invoice tables (invoice_summary, invoice_items, invoicehistory, invoicepayment) and
-- dbo.accounts are not used (owner decision 19 December 2026, approach B). See
-- docs/superpowers/specs/2026-12-19-m12-invoices-receipts-accounts-design.md.
-- 1. Permission CHECKs re-created with the previous values plus invoices.read/write, payments.receive, accounts.read/write
--    (widening only). The built-in User role gets them too (M07 decision: everything except users.manage).
-- 2. dbo.money_account (Petty cash and Mobile money seeded once; users add bank accounts) and dbo.money_movement (every amount
--    in or out; balance = opening balance + movements).
-- 3. dbo.document_counter (gap-free INV-/RCT- numbers), dbo.sales_invoice(+_line), dbo.customer_receipt(+_allocation).
-- 4. M11 expenses and bill payments gain a nullable accountid (older rows have none).
-- 5. Least-privilege runtime grants. No DELETE anywhere; movements, lines and allocations are insert-only.
SET XACT_ABORT ON;
IF OBJECT_ID(N'app.UserPermissions', N'U') IS NULL OR OBJECT_ID(N'app.RolePermissions', N'U') IS NULL
    THROW 50000, 'The approved secure web identity foundation and roles (011) are required.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission'
               AND definition LIKE N'%accounts.write%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission')
        ALTER TABLE app.UserPermissions DROP CONSTRAINT CK_Permission;
    ALTER TABLE app.UserPermissions WITH CHECK ADD CONSTRAINT CK_Permission CHECK (Permission IN (N'estates.read',N'estates.write',
        N'customers.read',N'customers.write',N'opening-balances.read',N'opening-balances.write',N'settings.read',N'settings.write',
        N'messages.read',N'messages.write',N'messages.send',N'mpesa.read',N'mpesa.delete',N'users.manage',
        N'expenses.read',N'expenses.write',N'expenses.pay',N'services.read',N'services.write',
        N'invoices.read',N'invoices.write',N'payments.receive',N'accounts.read',N'accounts.write'));
    COMMIT TRANSACTION;
END
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.RolePermissions') AND name=N'CK_RolePermissions_Permission'
               AND definition LIKE N'%accounts.write%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.RolePermissions') AND name=N'CK_RolePermissions_Permission')
        ALTER TABLE app.RolePermissions DROP CONSTRAINT CK_RolePermissions_Permission;
    ALTER TABLE app.RolePermissions WITH CHECK ADD CONSTRAINT CK_RolePermissions_Permission CHECK (Permission IN (N'estates.read',N'estates.write',
        N'customers.read',N'customers.write',N'opening-balances.read',N'opening-balances.write',N'settings.read',N'settings.write',
        N'messages.read',N'messages.write',N'messages.send',N'mpesa.read',N'mpesa.delete',N'users.manage',
        N'expenses.read',N'expenses.write',N'expenses.pay',N'services.read',N'services.write',
        N'invoices.read',N'invoices.write',N'payments.receive',N'accounts.read',N'accounts.write'));
    COMMIT TRANSACTION;
END
GO
INSERT app.RolePermissions(RoleCode, Permission)
SELECT N'user', v.p FROM (VALUES (N'invoices.read'),(N'invoices.write'),(N'payments.receive'),(N'accounts.read'),(N'accounts.write')) AS v(p)
WHERE EXISTS (SELECT 1 FROM app.Roles WHERE Code = N'user')
  AND NOT EXISTS (SELECT 1 FROM app.RolePermissions rp WHERE rp.RoleCode = N'user' AND rp.Permission = v.p);
GO
IF OBJECT_ID(N'dbo.money_account', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.money_account (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_money_account PRIMARY KEY,
     name varchar(60) NOT NULL,
     kind varchar(12) NOT NULL CONSTRAINT CK_money_account_kind CHECK (kind IN ('Cash','MobileMoney','Bank')),
     bankname varchar(60) NULL,
     accountnumber varchar(40) NULL,
     openingbalance decimal(15,2) NOT NULL CONSTRAINT DF_money_account_openingbalance DEFAULT ((0)),
     openingdate date NOT NULL,
     active bit NOT NULL CONSTRAINT DF_money_account_active DEFAULT ((1)),
     createdby varchar(45) NOT NULL,
     createdutc datetime2(0) NOT NULL,
     CONSTRAINT CK_money_account_name CHECK (DATALENGTH(name) > 0 AND DATALENGTH(name) = DATALENGTH(RTRIM(LTRIM(name)))));
    CREATE UNIQUE INDEX UX_money_account_name ON dbo.money_account(name);
    -- One Petty cash and one Mobile money account: Cash and M-Pesa payments always use them.
    CREATE UNIQUE INDEX UX_money_account_fixed_kind ON dbo.money_account(kind) WHERE kind IN ('Cash','MobileMoney');
END
GO
IF NOT EXISTS (SELECT 1 FROM dbo.money_account)
    INSERT dbo.money_account(name, kind, openingbalance, openingdate, createdby, createdutc)
    VALUES ('Petty cash', 'Cash', 0, CAST(GETDATE() AS date), 'system', SYSUTCDATETIME()),
           ('Mobile money', 'MobileMoney', 0, CAST(GETDATE() AS date), 'system', SYSUTCDATETIME());
GO
IF OBJECT_ID(N'dbo.money_movement', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.money_movement (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_money_movement PRIMARY KEY,
     accountid int NOT NULL CONSTRAINT FK_money_movement_account REFERENCES dbo.money_account(id),
     [date] date NOT NULL,
     amount decimal(15,2) NOT NULL CONSTRAINT CK_money_movement_amount CHECK (amount <> 0),
     sourcekind varchar(20) NOT NULL CONSTRAINT CK_money_movement_sourcekind CHECK (sourcekind IN ('InvoicePayment','ExpensePayment','ExpensePaidNow','Reversal')),
     sourceid int NOT NULL,
     description varchar(150) NOT NULL,
     username varchar(45) NOT NULL,
     recordedutc datetime2(0) NOT NULL);
    CREATE INDEX IX_money_movement_account ON dbo.money_movement(accountid, [date], id);
END
GO
IF OBJECT_ID(N'dbo.document_counter', N'U') IS NULL
    CREATE TABLE dbo.document_counter (
     kind varchar(12) NOT NULL CONSTRAINT PK_document_counter PRIMARY KEY,
     nextnumber int NOT NULL CONSTRAINT CK_document_counter_next CHECK (nextnumber > 0));
GO
INSERT dbo.document_counter(kind, nextnumber)
SELECT v.kind, 1 FROM (VALUES ('Invoice'),('Receipt')) AS v(kind)
WHERE NOT EXISTS (SELECT 1 FROM dbo.document_counter d WHERE d.kind = v.kind);
GO
-- Invoices and receipts need the desktop customer and service tables (absent in a bare web-only database, as 012 allows).
IF OBJECT_ID(N'dbo.sales_invoice', N'U') IS NULL AND OBJECT_ID(N'dbo.customer', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.service', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.sales_invoice (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_sales_invoice PRIMARY KEY,
     number varchar(12) NOT NULL,
     customerid int NOT NULL CONSTRAINT FK_sales_invoice_customer REFERENCES dbo.customer(idcustomer),
     [date] date NOT NULL,
     duedate date NOT NULL,
     notes varchar(255) NULL,
     total decimal(15,2) NOT NULL CONSTRAINT CK_sales_invoice_total CHECK (total > 0),
     status varchar(10) NOT NULL CONSTRAINT CK_sales_invoice_status CHECK (status IN ('Open','Cancelled')),
     createdby varchar(45) NOT NULL,
     createdutc datetime2(0) NOT NULL,
     cancelledby varchar(45) NULL,
     cancelledutc datetime2(0) NULL,
     cancelreason varchar(150) NULL,
     CONSTRAINT CK_sales_invoice_due CHECK (duedate >= [date]));
    CREATE UNIQUE INDEX UX_sales_invoice_number ON dbo.sales_invoice(number);
    CREATE INDEX IX_sales_invoice_customer ON dbo.sales_invoice(customerid, status);
END
GO
IF OBJECT_ID(N'dbo.sales_invoice_line', N'U') IS NULL AND OBJECT_ID(N'dbo.sales_invoice', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.sales_invoice_line (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_sales_invoice_line PRIMARY KEY,
     invoiceid int NOT NULL CONSTRAINT FK_sales_invoice_line_invoice REFERENCES dbo.sales_invoice(id),
     serviceid int NULL CONSTRAINT FK_sales_invoice_line_service REFERENCES dbo.service(idservice),
     description varchar(255) NOT NULL,
     quantity decimal(9,2) NOT NULL CONSTRAINT CK_sales_invoice_line_quantity CHECK (quantity > 0),
     unitprice decimal(15,2) NOT NULL CONSTRAINT CK_sales_invoice_line_price CHECK (unitprice >= 0),
     linetotal decimal(15,2) NOT NULL);
    CREATE INDEX IX_sales_invoice_line_invoice ON dbo.sales_invoice_line(invoiceid);
END
GO
IF OBJECT_ID(N'dbo.customer_receipt', N'U') IS NULL AND OBJECT_ID(N'dbo.sales_invoice', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.customer_receipt (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_customer_receipt PRIMARY KEY,
     number varchar(12) NOT NULL,
     customerid int NOT NULL CONSTRAINT FK_customer_receipt_customer REFERENCES dbo.customer(idcustomer),
     [date] date NOT NULL,
     amount decimal(15,2) NOT NULL CONSTRAINT CK_customer_receipt_amount CHECK (amount > 0),
     mode varchar(15) NOT NULL CONSTRAINT CK_customer_receipt_mode CHECK (mode IN ('Cash','M-Pesa','Bank transfer')),
     accountid int NOT NULL CONSTRAINT FK_customer_receipt_account REFERENCES dbo.money_account(id),
     reference varchar(50) NULL,
     notes varchar(255) NULL,
     username varchar(45) NOT NULL,
     recordedutc datetime2(0) NOT NULL,
     reversedby varchar(45) NULL,
     reversedutc datetime2(0) NULL,
     reversereason varchar(150) NULL);
    CREATE UNIQUE INDEX UX_customer_receipt_number ON dbo.customer_receipt(number);
    CREATE INDEX IX_customer_receipt_customer ON dbo.customer_receipt(customerid);
END
GO
IF OBJECT_ID(N'dbo.customer_receipt_allocation', N'U') IS NULL AND OBJECT_ID(N'dbo.customer_receipt', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.customer_receipt_allocation (
     receiptid int NOT NULL CONSTRAINT FK_customer_receipt_allocation_receipt REFERENCES dbo.customer_receipt(id),
     invoiceid int NOT NULL CONSTRAINT FK_customer_receipt_allocation_invoice REFERENCES dbo.sales_invoice(id),
     amount decimal(15,2) NOT NULL CONSTRAINT CK_customer_receipt_allocation_amount CHECK (amount > 0),
     CONSTRAINT PK_customer_receipt_allocation PRIMARY KEY (receiptid, invoiceid));
    CREATE INDEX IX_customer_receipt_allocation_invoice ON dbo.customer_receipt_allocation(invoiceid);
END
GO
IF OBJECT_ID(N'dbo.monthly_expense', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.monthly_expense', N'accountid') IS NULL
    ALTER TABLE dbo.monthly_expense ADD accountid int NULL CONSTRAINT FK_monthly_expense_account REFERENCES dbo.money_account(id);
IF OBJECT_ID(N'dbo.expense_payment', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.expense_payment', N'accountid') IS NULL
    ALTER TABLE dbo.expense_payment ADD accountid int NULL CONSTRAINT FK_expense_payment_account REFERENCES dbo.money_account(id);
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT, UPDATE ON dbo.money_account TO app_runtime;
    GRANT SELECT, INSERT, UPDATE ON dbo.document_counter TO app_runtime;
    -- Money movements, invoice lines and allocations are never edited: a mistake is reversed, not overwritten.
    GRANT SELECT, INSERT ON dbo.money_movement TO app_runtime;
    IF OBJECT_ID(N'dbo.sales_invoice', N'U') IS NOT NULL GRANT SELECT, INSERT, UPDATE ON dbo.sales_invoice TO app_runtime;
    IF OBJECT_ID(N'dbo.customer_receipt', N'U') IS NOT NULL GRANT SELECT, INSERT, UPDATE ON dbo.customer_receipt TO app_runtime;
    IF OBJECT_ID(N'dbo.sales_invoice_line', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.sales_invoice_line TO app_runtime;
    IF OBJECT_ID(N'dbo.customer_receipt_allocation', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.customer_receipt_allocation TO app_runtime;
END
