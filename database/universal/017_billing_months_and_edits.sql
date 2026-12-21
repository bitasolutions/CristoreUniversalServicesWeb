-- TENANT: M13 follow-up (owner, 21 December 2026). Additive only: nothing is dropped and no existing row is changed.
-- 1. A regular payment is now received FOR a chosen month (any generated year, only a month with nothing paid): regular_payment gains
--    paidmonth (1-12). Older rows keep NULL, meaning the month of their date, as before. The amount is a lump sum in that month.
-- 2. billing.edit: change a month's amount directly from the Month by month grid (the desktop GeneralList cell edit). The built-in
--    User role gets it (M07 owner rule: everything but users.manage); an administrator can take it off a role.
-- 3. A month edit sets the month to a new amount. The difference is income (rise) or a correction (drop) in the chosen money account:
--    regular_month_edit keeps who, when, before, after and the reason; regular_month_edit_effect keeps every value it touched.
--    money_movement gains source kind CustomerPaymentEdit.
-- 4. Least-privilege grants: the new tables are insert-only for the runtime.
SET XACT_ABORT ON;
IF OBJECT_ID(N'dbo.regular_payment', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.regular_payment', N'paidmonth') IS NULL
    ALTER TABLE dbo.regular_payment ADD paidmonth tinyint NULL CONSTRAINT CK_regular_payment_paidmonth CHECK (paidmonth BETWEEN 1 AND 12);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission'
               AND definition LIKE N'%billing.edit%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission')
        ALTER TABLE app.UserPermissions DROP CONSTRAINT CK_Permission;
    ALTER TABLE app.UserPermissions WITH CHECK ADD CONSTRAINT CK_Permission CHECK (Permission IN (N'estates.read',N'estates.write',
        N'customers.read',N'customers.write',N'opening-balances.read',N'opening-balances.write',N'settings.read',N'settings.write',
        N'messages.read',N'messages.write',N'messages.send',N'mpesa.read',N'mpesa.delete',N'users.manage',
        N'expenses.read',N'expenses.write',N'expenses.pay',N'services.read',N'services.write',
        N'invoices.read',N'invoices.write',N'payments.receive',N'accounts.read',N'accounts.write',
        N'billing.read',N'billing.generate',N'billing.payments',N'billing.reverse',N'billing.edit'));
    COMMIT TRANSACTION;
END
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.RolePermissions') AND name=N'CK_RolePermissions_Permission'
               AND definition LIKE N'%billing.edit%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.RolePermissions') AND name=N'CK_RolePermissions_Permission')
        ALTER TABLE app.RolePermissions DROP CONSTRAINT CK_RolePermissions_Permission;
    ALTER TABLE app.RolePermissions WITH CHECK ADD CONSTRAINT CK_RolePermissions_Permission CHECK (Permission IN (N'estates.read',N'estates.write',
        N'customers.read',N'customers.write',N'opening-balances.read',N'opening-balances.write',N'settings.read',N'settings.write',
        N'messages.read',N'messages.write',N'messages.send',N'mpesa.read',N'mpesa.delete',N'users.manage',
        N'expenses.read',N'expenses.write',N'expenses.pay',N'services.read',N'services.write',
        N'invoices.read',N'invoices.write',N'payments.receive',N'accounts.read',N'accounts.write',
        N'billing.read',N'billing.generate',N'billing.payments',N'billing.reverse',N'billing.edit'));
    COMMIT TRANSACTION;
END
GO
INSERT app.RolePermissions(RoleCode, Permission)
SELECT N'user', N'billing.edit'
WHERE EXISTS (SELECT 1 FROM app.Roles WHERE Code = N'user')
  AND NOT EXISTS (SELECT 1 FROM app.RolePermissions rp WHERE rp.RoleCode = N'user' AND rp.Permission = N'billing.edit');
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.money_movement') AND name=N'CK_money_movement_sourcekind'
               AND definition LIKE N'%CustomerPaymentEdit%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.money_movement') AND name=N'CK_money_movement_sourcekind')
        ALTER TABLE dbo.money_movement DROP CONSTRAINT CK_money_movement_sourcekind;
    ALTER TABLE dbo.money_movement WITH CHECK ADD CONSTRAINT CK_money_movement_sourcekind
        CHECK (sourcekind IN ('InvoicePayment','ExpensePayment','ExpensePaidNow','Reversal','CustomerPayment','CustomerPaymentEdit'));
    COMMIT TRANSACTION;
END
GO
IF OBJECT_ID(N'dbo.regular_month_edit', N'U') IS NULL AND OBJECT_ID(N'dbo.regular_payment', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.regular_month_edit (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_regular_month_edit PRIMARY KEY,
     number varchar(12) NOT NULL,
     account varchar(45) NOT NULL,
     balanceid int NOT NULL,
     [year] int NOT NULL,
     [month] tinyint NOT NULL CONSTRAINT CK_regular_month_edit_month CHECK ([month] BETWEEN 1 AND 12),
     [before] decimal(15,2) NOT NULL,
     [after] decimal(15,2) NOT NULL CONSTRAINT CK_regular_month_edit_after CHECK ([after] >= 0),
     [date] date NOT NULL,
     mode varchar(15) NOT NULL CONSTRAINT CK_regular_month_edit_mode CHECK (mode IN ('Cash','M-Pesa','Bank transfer')),
     accountid int NOT NULL CONSTRAINT FK_regular_month_edit_account REFERENCES dbo.money_account(id),
     reference varchar(50) NULL,
     reason varchar(150) NOT NULL,
     username varchar(45) NOT NULL,
     recordedutc datetime2(0) NOT NULL,
     CONSTRAINT CK_regular_month_edit_changed CHECK ([after] <> [before]));
    CREATE UNIQUE INDEX UX_regular_month_edit_number ON dbo.regular_month_edit(number);
    CREATE INDEX IX_regular_month_edit_account ON dbo.regular_month_edit(account, [year], [month]);
END
GO
IF OBJECT_ID(N'dbo.regular_month_edit_effect', N'U') IS NULL AND OBJECT_ID(N'dbo.regular_month_edit', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.regular_month_edit_effect (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_regular_month_edit_effect PRIMARY KEY,
     editid int NOT NULL CONSTRAINT FK_regular_month_edit_effect_edit REFERENCES dbo.regular_month_edit(id),
     tablename varchar(30) NOT NULL,
     rowid int NOT NULL,
     columnname varchar(30) NOT NULL,
     [before] decimal(15,2) NULL,
     [after] decimal(15,2) NULL);
    CREATE INDEX IX_regular_month_edit_effect_edit ON dbo.regular_month_edit_effect(editid, id);
END
GO
IF OBJECT_ID(N'dbo.document_counter', N'U') IS NOT NULL
    INSERT dbo.document_counter(kind, nextnumber)
    SELECT 'MonthEdit', 1 WHERE NOT EXISTS (SELECT 1 FROM dbo.document_counter WHERE kind = 'MonthEdit');
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    -- Edits and their effects are never changed or deleted: a wrong edit is corrected by another edit.
    IF OBJECT_ID(N'dbo.regular_month_edit', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.regular_month_edit TO app_runtime;
    IF OBJECT_ID(N'dbo.regular_month_edit_effect', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.regular_month_edit_effect TO app_runtime;
END
