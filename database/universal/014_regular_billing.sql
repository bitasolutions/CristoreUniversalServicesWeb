-- TENANT: M13 regular-customer billing and payments. Additive only: no table or column is dropped and no existing row is changed.
-- Owner decisions of 19 December 2026 (approach A): keep the desktop tables (balance, paidtoday, customer_statement) and write them
-- exactly as the desktop does; add a run log, a payment record with every touched value (before/after) and reversal instead of edits;
-- record every regular payment as income in the money accounts (dbo.money_movement, source kind CustomerPayment).
-- Owner-checked calls: credits are carried as negative bf; a zero-bf customer who paid nothing is billed the full year; new customers are
-- billed from their starting month; income starts at go-live (no back-posting); a payment counts in the month it was received.
-- See docs/superpowers/specs/2026-12-19-m13-regular-billing-design.md.
-- 1. Permission CHECKs re-created with the previous values plus billing.read/generate/payments/reverse (widening only); the built-in
--    User role gets them (M07 rule: everything except users.manage).
-- 2. CK_money_movement_sourcekind widened with CustomerPayment.
-- 3. billing_run(+_line), regular_payment(+_reversal, +_effect), created only when the desktop billing tables exist.
-- 4. Least-privilege grants: the new tables are insert-only; paidtoday and customer_statement gain SELECT, INSERT.
SET XACT_ABORT ON;
IF OBJECT_ID(N'dbo.money_movement', N'U') IS NULL
    THROW 50000, 'The approved money accounts migration (013) is required.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission'
               AND definition LIKE N'%billing.reverse%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission')
        ALTER TABLE app.UserPermissions DROP CONSTRAINT CK_Permission;
    ALTER TABLE app.UserPermissions WITH CHECK ADD CONSTRAINT CK_Permission CHECK (Permission IN (N'estates.read',N'estates.write',
        N'customers.read',N'customers.write',N'opening-balances.read',N'opening-balances.write',N'settings.read',N'settings.write',
        N'messages.read',N'messages.write',N'messages.send',N'mpesa.read',N'mpesa.delete',N'users.manage',
        N'expenses.read',N'expenses.write',N'expenses.pay',N'services.read',N'services.write',
        N'invoices.read',N'invoices.write',N'payments.receive',N'accounts.read',N'accounts.write',
        N'billing.read',N'billing.generate',N'billing.payments',N'billing.reverse'));
    COMMIT TRANSACTION;
END
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.RolePermissions') AND name=N'CK_RolePermissions_Permission'
               AND definition LIKE N'%billing.reverse%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.RolePermissions') AND name=N'CK_RolePermissions_Permission')
        ALTER TABLE app.RolePermissions DROP CONSTRAINT CK_RolePermissions_Permission;
    ALTER TABLE app.RolePermissions WITH CHECK ADD CONSTRAINT CK_RolePermissions_Permission CHECK (Permission IN (N'estates.read',N'estates.write',
        N'customers.read',N'customers.write',N'opening-balances.read',N'opening-balances.write',N'settings.read',N'settings.write',
        N'messages.read',N'messages.write',N'messages.send',N'mpesa.read',N'mpesa.delete',N'users.manage',
        N'expenses.read',N'expenses.write',N'expenses.pay',N'services.read',N'services.write',
        N'invoices.read',N'invoices.write',N'payments.receive',N'accounts.read',N'accounts.write',
        N'billing.read',N'billing.generate',N'billing.payments',N'billing.reverse'));
    COMMIT TRANSACTION;
END
GO
INSERT app.RolePermissions(RoleCode, Permission)
SELECT N'user', v.p FROM (VALUES (N'billing.read'),(N'billing.generate'),(N'billing.payments'),(N'billing.reverse')) AS v(p)
WHERE EXISTS (SELECT 1 FROM app.Roles WHERE Code = N'user')
  AND NOT EXISTS (SELECT 1 FROM app.RolePermissions rp WHERE rp.RoleCode = N'user' AND rp.Permission = v.p);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.money_movement') AND name=N'CK_money_movement_sourcekind'
               AND definition LIKE N'%CustomerPayment%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.money_movement') AND name=N'CK_money_movement_sourcekind')
        ALTER TABLE dbo.money_movement DROP CONSTRAINT CK_money_movement_sourcekind;
    ALTER TABLE dbo.money_movement WITH CHECK ADD CONSTRAINT CK_money_movement_sourcekind
        CHECK (sourcekind IN ('InvoicePayment','ExpensePayment','ExpensePaidNow','Reversal','CustomerPayment'));
    COMMIT TRANSACTION;
END
GO
-- Billing needs the desktop customer, balance, statement and payment tables (absent in a bare web-only database, as 012/013 allow).
IF OBJECT_ID(N'dbo.billing_run', N'U') IS NULL AND OBJECT_ID(N'dbo.customer', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.balance', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.customer_statement', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.paidtoday', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.billing_run (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_billing_run PRIMARY KEY,
     [year] int NOT NULL,
     username varchar(45) NOT NULL,
     recordedutc datetime2(0) NOT NULL,
     customers int NOT NULL,
     rowscreated int NOT NULL,
     billlines int NOT NULL,
     totalbf decimal(15,2) NOT NULL);
    CREATE INDEX IX_billing_run_year ON dbo.billing_run([year], id);
END
GO
IF OBJECT_ID(N'dbo.billing_run_line', N'U') IS NULL AND OBJECT_ID(N'dbo.billing_run', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.billing_run_line (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_billing_run_line PRIMARY KEY,
     runid int NOT NULL CONSTRAINT FK_billing_run_line_run REFERENCES dbo.billing_run(id),
     account varchar(45) NOT NULL,
     balanceid int NOT NULL,
     rowcreated bit NOT NULL,
     billlines int NOT NULL,
     startingmonth int NOT NULL,
     previousyearfound bit NOT NULL,
     previouscharges decimal(10,2) NULL,
     previousbf decimal(10,2) NULL,
     previousreceived decimal(15,2) NULL,
     newbf decimal(10,2) NOT NULL,
     flags varchar(80) NOT NULL);
    CREATE INDEX IX_billing_run_line_run ON dbo.billing_run_line(runid, id);
END
GO
IF OBJECT_ID(N'dbo.regular_payment', N'U') IS NULL AND OBJECT_ID(N'dbo.billing_run', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.regular_payment (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_regular_payment PRIMARY KEY,
     number varchar(12) NOT NULL,
     account varchar(45) NOT NULL,
     [date] date NOT NULL,
     [year] int NOT NULL,
     amount decimal(15,2) NOT NULL CONSTRAINT CK_regular_payment_amount CHECK (amount > 0),
     mode varchar(15) NOT NULL CONSTRAINT CK_regular_payment_mode CHECK (mode IN ('Cash','M-Pesa','Bank transfer')),
     accountid int NOT NULL CONSTRAINT FK_regular_payment_account REFERENCES dbo.money_account(id),
     reference varchar(50) NULL,
     notes varchar(255) NULL,
     username varchar(45) NOT NULL,
     recordedutc datetime2(0) NOT NULL);
    CREATE UNIQUE INDEX UX_regular_payment_number ON dbo.regular_payment(number);
    CREATE INDEX IX_regular_payment_account ON dbo.regular_payment(account, [date]);
    CREATE INDEX IX_regular_payment_reference ON dbo.regular_payment(reference);
END
GO
IF OBJECT_ID(N'dbo.regular_payment_reversal', N'U') IS NULL AND OBJECT_ID(N'dbo.regular_payment', N'U') IS NOT NULL
    CREATE TABLE dbo.regular_payment_reversal (
     paymentid int NOT NULL CONSTRAINT PK_regular_payment_reversal PRIMARY KEY CONSTRAINT FK_regular_payment_reversal_payment REFERENCES dbo.regular_payment(id),
     reason varchar(150) NOT NULL,
     username varchar(45) NOT NULL,
     recordedutc datetime2(0) NOT NULL);
GO
IF OBJECT_ID(N'dbo.regular_payment_effect', N'U') IS NULL AND OBJECT_ID(N'dbo.regular_payment', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.regular_payment_effect (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_regular_payment_effect PRIMARY KEY,
     paymentid int NOT NULL CONSTRAINT FK_regular_payment_effect_payment REFERENCES dbo.regular_payment(id),
     reversal bit NOT NULL,
     tablename varchar(30) NOT NULL,
     rowid int NOT NULL,
     columnname varchar(30) NOT NULL,
     [before] decimal(15,2) NULL,
     [after] decimal(15,2) NULL);
    CREATE INDEX IX_regular_payment_effect_payment ON dbo.regular_payment_effect(paymentid, id);
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    -- Run, payment, reversal and effect rows are never edited or deleted: a mistake is reversed.
    IF OBJECT_ID(N'dbo.billing_run', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.billing_run TO app_runtime;
    IF OBJECT_ID(N'dbo.billing_run_line', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.billing_run_line TO app_runtime;
    IF OBJECT_ID(N'dbo.regular_payment', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.regular_payment TO app_runtime;
    IF OBJECT_ID(N'dbo.regular_payment_reversal', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.regular_payment_reversal TO app_runtime;
    IF OBJECT_ID(N'dbo.regular_payment_effect', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.regular_payment_effect TO app_runtime;
    IF OBJECT_ID(N'dbo.paidtoday', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.paidtoday TO app_runtime;
    IF OBJECT_ID(N'dbo.customer_statement', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.customer_statement TO app_runtime;
    IF OBJECT_ID(N'dbo.balance', N'U') IS NOT NULL GRANT SELECT, INSERT, UPDATE ON dbo.balance TO app_runtime;
END
