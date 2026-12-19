-- TENANT: M11 expenses, suppliers, services, payables and receivables. Additive only: no table or column is dropped and no
-- existing expense, type or service row is changed. See docs/modules/M11-expenses-payables-plan.md.
-- 1. Permission CHECKs re-created with the previous values plus expenses.read/write/pay and services.read/write (widening only).
--    Owner decision (M07): the built-in User role gets every permission except users.manage, so it gets these too.
-- 2. dbo.monthly_expense (desktop expenses) gains nullable columns: supplierid, onaccount (1 = bill to pay later; NULL/0 = paid
--    when entered, which is every desktop row), duedate, paymentmode and reference. The desktop ignores columns it does not map.
-- 3. New dbo.supplier and dbo.expense_payment (payments against bills).
-- 4. Expense types seed (owner decision): a database without types gets all 12; one that has types gets only the names that do
--    not exist and have no close existing equivalent (COMMISSIONS, PAPERS, SUBSCRIPTIONS, SAFARICOM CHARGES, REPAIRS).
-- 5. Least-privilege runtime grants. No DELETE anywhere, like the desktop.
SET XACT_ABORT ON;
IF OBJECT_ID(N'app.UserPermissions', N'U') IS NULL OR OBJECT_ID(N'app.RolePermissions', N'U') IS NULL
    THROW 50000, 'The approved secure web identity foundation and roles (011) are required.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission'
               AND definition LIKE N'%services.write%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.UserPermissions') AND name=N'CK_Permission')
        ALTER TABLE app.UserPermissions DROP CONSTRAINT CK_Permission;
    ALTER TABLE app.UserPermissions WITH CHECK ADD CONSTRAINT CK_Permission CHECK (Permission IN (N'estates.read',N'estates.write',
        N'customers.read',N'customers.write',N'opening-balances.read',N'opening-balances.write',N'settings.read',N'settings.write',
        N'messages.read',N'messages.write',N'messages.send',N'mpesa.read',N'mpesa.delete',N'users.manage',
        N'expenses.read',N'expenses.write',N'expenses.pay',N'services.read',N'services.write'));
    COMMIT TRANSACTION;
END
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.RolePermissions') AND name=N'CK_RolePermissions_Permission'
               AND definition LIKE N'%services.write%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'app.RolePermissions') AND name=N'CK_RolePermissions_Permission')
        ALTER TABLE app.RolePermissions DROP CONSTRAINT CK_RolePermissions_Permission;
    ALTER TABLE app.RolePermissions WITH CHECK ADD CONSTRAINT CK_RolePermissions_Permission CHECK (Permission IN (N'estates.read',N'estates.write',
        N'customers.read',N'customers.write',N'opening-balances.read',N'opening-balances.write',N'settings.read',N'settings.write',
        N'messages.read',N'messages.write',N'messages.send',N'mpesa.read',N'mpesa.delete',N'users.manage',
        N'expenses.read',N'expenses.write',N'expenses.pay',N'services.read',N'services.write'));
    COMMIT TRANSACTION;
END
GO
INSERT app.RolePermissions(RoleCode, Permission)
SELECT N'user', v.p FROM (VALUES (N'expenses.read'),(N'expenses.write'),(N'expenses.pay'),(N'services.read'),(N'services.write')) AS v(p)
WHERE EXISTS (SELECT 1 FROM app.Roles WHERE Code = N'user')
  AND NOT EXISTS (SELECT 1 FROM app.RolePermissions rp WHERE rp.RoleCode = N'user' AND rp.Permission = v.p);
GO
IF OBJECT_ID(N'dbo.supplier', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.supplier (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_supplier PRIMARY KEY,
     name varchar(105) NOT NULL,
     phone varchar(20) NULL,
     notes varchar(255) NULL,
     active bit NOT NULL CONSTRAINT DF_supplier_active DEFAULT ((1)),
     CONSTRAINT CK_supplier_name CHECK (DATALENGTH(name) > 0 AND DATALENGTH(name) = DATALENGTH(RTRIM(LTRIM(name)))));
    -- Case-insensitive (database collation) unique names: the supplier list is picked by name.
    CREATE UNIQUE INDEX UX_supplier_name ON dbo.supplier(name);
END
GO
IF OBJECT_ID(N'dbo.monthly_expense', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.monthly_expense', N'supplierid') IS NULL ALTER TABLE dbo.monthly_expense ADD supplierid int NULL CONSTRAINT FK_monthly_expense_supplier REFERENCES dbo.supplier(id);
    IF COL_LENGTH(N'dbo.monthly_expense', N'onaccount') IS NULL ALTER TABLE dbo.monthly_expense ADD onaccount bit NULL;
    IF COL_LENGTH(N'dbo.monthly_expense', N'duedate') IS NULL ALTER TABLE dbo.monthly_expense ADD duedate date NULL;
    IF COL_LENGTH(N'dbo.monthly_expense', N'paymentmode') IS NULL ALTER TABLE dbo.monthly_expense ADD paymentmode varchar(30) NULL;
    IF COL_LENGTH(N'dbo.monthly_expense', N'reference') IS NULL ALTER TABLE dbo.monthly_expense ADD reference varchar(50) NULL;
END
GO
IF OBJECT_ID(N'dbo.monthly_expense', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.expense_payment', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.expense_payment (
     id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_expense_payment PRIMARY KEY,
     expenseid int NOT NULL CONSTRAINT FK_expense_payment_expense REFERENCES dbo.monthly_expense(idmonthly_expense),
     amount decimal(15,2) NOT NULL CONSTRAINT CK_expense_payment_amount CHECK (amount > 0),
     [date] date NOT NULL,
     paymentmode varchar(30) NOT NULL,
     reference varchar(50) NULL,
     username varchar(45) NOT NULL,
     recordedutc datetime2(0) NOT NULL);
    CREATE INDEX IX_expense_payment_expense ON dbo.expense_payment(expenseid);
END
GO
IF OBJECT_ID(N'dbo.expenses_category', N'U') IS NOT NULL
BEGIN
    DECLARE @seed TABLE (name varchar(105) NOT NULL, existingDatabase bit NOT NULL);
    INSERT @seed(name, existingDatabase) VALUES
     ('FUEL',0),('SALARIES',0),('COMMISSIONS',1),('PAPERS',1),('FEES AND LICENSES',0),('BULK SMS PURCHASES',0),('INTERNET',0),
     ('AIRTIME',0),('SUBSCRIPTIONS',1),('SAFARICOM CHARGES',1),('REPAIRS',1),('VEHICLE REPAIRS',0);
    DECLARE @empty bit = CASE WHEN EXISTS (SELECT 1 FROM dbo.expenses_category) THEN 0 ELSE 1 END;
    INSERT dbo.expenses_category(expenses_category)
    SELECT s.name FROM @seed s
    WHERE (@empty = 1 OR s.existingDatabase = 1)
      AND NOT EXISTS (SELECT 1 FROM dbo.expenses_category c WHERE UPPER(LTRIM(RTRIM(c.expenses_category))) = s.name);
END
GO
IF DATABASE_PRINCIPAL_ID(N'app_runtime') IS NOT NULL
BEGIN
    IF OBJECT_ID(N'dbo.expenses_category', N'U') IS NOT NULL GRANT SELECT, INSERT, UPDATE ON dbo.expenses_category TO app_runtime;
    IF OBJECT_ID(N'dbo.service', N'U') IS NOT NULL GRANT SELECT, INSERT, UPDATE ON dbo.service TO app_runtime;
    IF OBJECT_ID(N'dbo.monthly_expense', N'U') IS NOT NULL GRANT SELECT, INSERT, UPDATE ON dbo.monthly_expense TO app_runtime;
    GRANT SELECT, INSERT, UPDATE ON dbo.supplier TO app_runtime;
    -- Payments are never edited: a wrong payment is reversed by the owner, not overwritten.
    IF OBJECT_ID(N'dbo.expense_payment', N'U') IS NOT NULL GRANT SELECT, INSERT ON dbo.expense_payment TO app_runtime;
END
