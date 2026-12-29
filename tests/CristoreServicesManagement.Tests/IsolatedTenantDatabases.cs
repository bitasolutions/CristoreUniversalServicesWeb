using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

public sealed class InternalSqlFactAttribute : FactAttribute
{
    public InternalSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SQL_ADMIN")))
            Skip = "Set CRISTORE_INTERNAL_SQL_ADMIN to explicitly authorize creation of fresh isolated internal databases.";
    }
}

[CollectionDefinition("Internal tenant SQL", DisableParallelization = true)]
public sealed class InternalTenantCollection : ICollectionFixture<IsolatedTenantDatabases>;

public sealed class IsolatedTenantDatabases : IAsyncLifetime, IAsyncDisposable
{
    private readonly string prefix = "CristoreServicesManagement_Internal_" + Guid.NewGuid().ToString("N")[..12];
    public string Master { get; private set; } = "";
    public string TenantA { get; private set; } = "";
    public string TenantB { get; private set; } = "";
    public string ServerName { get; private set; } = "";
    /// <summary>A synthetic role without default permissions (fixture-only).</summary>
    public const string NoPermissionRole = "test-none";
    public Guid TenantAId { get; } = Guid.NewGuid();
    public Guid TenantBId { get; } = Guid.NewGuid();
    public static string Root
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
            return directory?.FullName ?? Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SOURCE_ROOT") ?? throw new InvalidOperationException("Set CRISTORE_INTERNAL_SOURCE_ROOT to the workspace.");
        }
    }

    public async Task InitializeAsync()
    {
        // xUnit does not call DisposeAsync when InitializeAsync throws, so a failed setup cleans up here.
        try { await CreateAsync(); }
        catch { await InternalDatabases.DropAsync(prefix); throw; }
    }

    private async Task CreateAsync()
    {
        var admin =Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SQL_ADMIN");
        if (string.IsNullOrWhiteSpace(admin)) return;
        var settings = new SqlConnectionStringBuilder(admin);
        if (!settings.IntegratedSecurity || settings.DataSource is not ("localhost" or "." or "(local)"))
            throw new InvalidOperationException("Internal fixtures require explicitly configured local Windows authentication.");
        settings.InitialCatalog = "master";
        await using var db = new SqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        ServerName = await db.QuerySingleAsync<string>("SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName'))");
        var connections = new List<string>();
        foreach (var suffix in new[] { "Master", "A", "B" })
        {
            var name = prefix + "_" + suffix;
            if (!Regex.IsMatch(name, "^CristoreServicesManagement_Internal_[a-f0-9]{12}_(Master|A|B)$")) throw new InvalidOperationException("Unsafe test database name.");
            await db.ExecuteAsync($"CREATE DATABASE [{name}]");
            settings.InitialCatalog = name;
            connections.Add(settings.ConnectionString);
        }
        (Master, TenantA, TenantB) = (connections[0], connections[1], connections[2]);
        await Script(Master, "database/migrations/sqlserver/master/0001_tenant_registry.sql");
        // Reproduce the owner's failure on the original migration before applying the correction.
        await using var master = new SqlConnection(Master);
        var error = await Assert.ThrowsAsync<SqlException>(() => Register(master, TenantAId, "tenant-a", "TenantOne", TenantA));
        Assert.Equal(547, error.Number);
        await Script(Master, "database/migrations/sqlserver/master/0002_fix_tenant_code_validation.sql");
        await Script(Master, "database/migrations/sqlserver/master/0002_fix_tenant_code_validation.sql");
        await Register(master, TenantAId, "tenant-a", "TenantOne", TenantA);
        // Licences (owner 29 Dec 2026), twice to prove it is safe to run again.
        await Script(Master, "database/migrations/sqlserver/master/0003_tenant_licences.sql");
        await Script(Master, "database/migrations/sqlserver/master/0003_tenant_licences.sql");
        await Register(master, TenantBId, "tenant-b", "TenantTwo", TenantB);
        foreach (var connection in new[] { TenantA, TenantB })
        {
            await Script(connection, "database/universal/001_web_foundation.sql");
            await Script(connection, "database/universal/002_web_roles.sql");
            await Script(connection, "database/universal/003_protected_administrator.sql");
            await using (var tenant = new SqlConnection(connection)) await tenant.ExecuteAsync(DesktopEstateTable);
            await Script(connection, "database/universal/004_estate_runtime_access.sql");
            await using (var tenant = new SqlConnection(connection)) await tenant.ExecuteAsync(DesktopCustomerTables);
            await Script(connection, "database/universal/005_customer_runtime_access.sql");
            await Script(connection, "database/universal/006_opening_balances_access.sql");
            await Script(connection, "database/universal/007_settings_access.sql");
            await Script(connection, "database/universal/008_mpesa_api_settings_access.sql");
            await Script(connection, "database/universal/009_message_templates_access.sql");
            await Script(connection, "database/universal/010_mpesa_access.sql");
            await Script(connection, "database/universal/011_roles_and_users.sql");
            await using (var tenant = new SqlConnection(connection)) await tenant.ExecuteAsync(DesktopExpenseTables);
            await Script(connection, "database/universal/012_expenses_payables.sql");
            await Script(connection, "database/universal/013_invoices_receipts_accounts.sql");
            await using (var tenant = new SqlConnection(connection)) await tenant.ExecuteAsync(DesktopPaymentTables);
            await Script(connection, "database/universal/014_regular_billing.sql");
            await Script(connection, "database/universal/015_billing_indexes.sql");
            await Script(connection, "database/universal/016_desktop_sms_gateway_columns.sql");
            await Script(connection, "database/universal/017_billing_months_and_edits.sql");
            await Script(connection, "database/universal/018_mpesa_billing_matching.sql");
            await Script(connection, "database/universal/019_sms_reminders.sql");
            await Script(connection, "database/universal/020_messaging_customers_custom_text.sql");
            await Script(connection, "database/universal/021_sms_reminder_replace.sql");
            await Script(connection, "database/universal/022_customer_numbers_automation_log.sql");
            await Script(connection, "database/universal/023_payment_intake.sql");
            await Script(connection, "database/universal/024_auto_matching_receipts.sql");
            await Script(connection, "database/universal/025_monthly_reminders.sql");
            await Script(connection, "database/universal/026_payment_intake_retry.sql");
            await Script(connection, "database/universal/027_simulated_payments.sql");
            await Script(connection, "database/universal/028_manual_match_receipts.sql");
            await Script(connection, "database/universal/029_sms_delivery.sql");
            await Script(connection, "database/universal/030_billing_run_inactive.sql");
            await Script(connection, "database/universal/031_customer_pickup_day.sql");
            // The built-in User role now carries defaults (M07); "no permission" tests use this synthetic role instead.
            await using (var tenant = new SqlConnection(connection))
                await tenant.ExecuteAsync("INSERT app.Roles(Code,Name) VALUES(@NoPermissionRole,N'Test no permissions')", new { NoPermissionRole });
        }
    }

    // Synthetic copy of the desktop dbo.paidtoday as in evidence/legacy/schema.sql and KijaniWaste (inspected read-only). No production rows are copied.
    public const string DesktopPaymentTables = """
        CREATE TABLE dbo.paidtoday (
         idpaidtoday int IDENTITY(1,1) NOT NULL CONSTRAINT primary24 PRIMARY KEY, [date] date NOT NULL, amount decimal(15,2) NOT NULL,
         payment_id varchar(45) NOT NULL, username varchar(45) NOT NULL, entrydate date NULL, paidmode varchar(55) NULL, customer varchar(50) NULL,
         paidmonth varchar(50) NULL, transactionno varchar(100) NULL);
        """;

    // Synthetic copies of the desktop expense and service tables as in evidence/legacy/schema.sql (types, nullability, keys), with the
    // 11 expense types both local tenants hold, so the M11 seed takes its "existing database" path. No production rows are copied.
    public const string DesktopExpenseTables = """
        CREATE TABLE dbo.expenses_category (id int IDENTITY(1,1) NOT NULL CONSTRAINT primary10 PRIMARY KEY, expenses_category varchar(105) NOT NULL);
        CREATE TABLE dbo.monthly_expense (
         idmonthly_expense int IDENTITY(1,1) NOT NULL CONSTRAINT primary17 PRIMARY KEY, expenseid int NULL, amount decimal(15,2) NOT NULL,
         [date] date NOT NULL, username varchar(45) NOT NULL, expensememo varchar(255) NULL);
        CREATE TABLE dbo.service (idservice int IDENTITY(1,1) NOT NULL CONSTRAINT primary29 PRIMARY KEY, service varchar(255) NOT NULL, charges decimal(15,2) NOT NULL);
        INSERT dbo.expenses_category(expenses_category) VALUES ('SALARY & WAGES'),('FUEL'),('TRANSPORT'),('BULK SMS'),('AIRTIME'),('INTERNET'),
         ('INSURANCE'),('MOTOR VEHICLE SERVICING'),('PERMITS & LICENSES'),('SOFTWARE'),('AUDITING');
        """;

    // Synthetic copy of the canonical desktop dbo.estate definition, as inspected read-only in the
    // universal tenant (column types, default, PK and both unique indexes). No production rows are copied.
    public const string DesktopEstateTable = """
        CREATE TABLE dbo.estate (
         id int IDENTITY(1,1) NOT NULL CONSTRAINT primary9 PRIMARY KEY,
         estate_no varchar(5) NOT NULL, estate varchar(255) NOT NULL,
         start_no int NOT NULL DEFAULT ((1)), charges decimal(15,2) NOT NULL);
        CREATE UNIQUE INDEX estate_no_unique ON dbo.estate(estate_no);
        CREATE UNIQUE INDEX estate_unique ON dbo.estate(estate);
        """;

    // Synthetic copies of the canonical desktop customer-side tables as inspected read-only in universal
    // (types, nullability, defaults, keys, unique indexes). company_details and tblsmssettings are full copies (M06).
    // Seeded with a numbering row only; no production rows are copied.
    public const string DesktopCustomerTables = """
        CREATE TABLE dbo.customer (
         idcustomer int IDENTITY(1,1) NOT NULL CONSTRAINT PK_customer_copy_idcustomer PRIMARY KEY,
         account varchar(45) NOT NULL, name varchar(100) NOT NULL, contact1 varchar(10) NOT NULL, contact2 varchar(10) NOT NULL,
         status varchar(45) NOT NULL, account_date date NOT NULL, category varchar(45) NOT NULL, estate_no varchar(255) NOT NULL,
         gate_house_no varchar(45) NOT NULL, paymentperiod int NULL DEFAULT ((1)), charges decimal(15,2) NOT NULL DEFAULT ((0.00)),
         previouspaydate date NULL, mpesaname varchar(255) NULL, estateid int NULL, currentbalance decimal(35,2) NOT NULL DEFAULT ((0.00)),
         smsallowed bit NOT NULL DEFAULT ((1)), whatsappallowed bit NOT NULL DEFAULT ((0)),
         FirstPaymentMonth varchar(50) NOT NULL DEFAULT ('January'), CustomerRd varchar(150) NULL);
        CREATE UNIQUE INDEX account_unique ON dbo.customer(account);
        CREATE UNIQUE INDEX contact1_unique ON dbo.customer(contact1);
        CREATE TABLE dbo.customer_statement (
         idcustomer_statement int IDENTITY(1,1) NOT NULL CONSTRAINT primary7 PRIMARY KEY,
         invoice_no varchar(45) NOT NULL, cust_acc varchar(45) NOT NULL, date date NOT NULL, amount decimal(15,2) NOT NULL,
         paid decimal(15,2) NOT NULL DEFAULT ((0.00)), memo varchar(55) NULL, entrydate date NULL, statementcomment varchar(100) NULL,
         billyear int NULL, IsOpeningAcc bit NOT NULL DEFAULT ((0)));
        CREATE TABLE dbo.balance (
         idbalance int IDENTITY(1,1) NOT NULL CONSTRAINT primary2 PRIMARY KEY, account varchar(45) NOT NULL, code varchar(45) NOT NULL DEFAULT ((0)),
         january decimal(15,0) NOT NULL DEFAULT ((0)), february decimal(15,0) NOT NULL DEFAULT ((0)), march decimal(15,0) NOT NULL DEFAULT ((0)),
         april decimal(15,0) NOT NULL DEFAULT ((0)), may decimal(15,0) NOT NULL DEFAULT ((0)), june decimal(15,0) NOT NULL DEFAULT ((0)),
         july decimal(15,0) NOT NULL DEFAULT ((0)), august decimal(15,0) NOT NULL DEFAULT ((0)), september decimal(15,0) NOT NULL DEFAULT ((0)),
         october decimal(15,0) NOT NULL DEFAULT ((0)), november decimal(15,0) NOT NULL DEFAULT ((0)), december decimal(15,0) NOT NULL DEFAULT ((0)),
         [year] int NOT NULL DEFAULT ((2000)), estateid int NULL, openingbalance decimal(15,2) NOT NULL DEFAULT ((0.00)),
         charges decimal(10,2) NOT NULL DEFAULT ((0.00)), bf decimal(10,2) NOT NULL DEFAULT ((0.00)), cbalance decimal(15,2) NOT NULL DEFAULT ((0.00)),
         StartingMonth int NOT NULL DEFAULT ((1)));
        CREATE TABLE dbo.system_code (
         idsystem_code int NOT NULL CONSTRAINT primary30 PRIMARY KEY, customer_acc bigint NOT NULL DEFAULT ((1)), payment_code bigint NOT NULL DEFAULT ((1)),
         supplier_acc bigint NOT NULL DEFAULT ((1)), expenses_acc bigint NOT NULL DEFAULT ((1)), service_code bigint NOT NULL DEFAULT ((1)),
         invoice_no bigint NOT NULL DEFAULT ((1)), delivery_no bigint NOT NULL DEFAULT ((1)), estate_code bigint NOT NULL DEFAULT ((1)));
        INSERT dbo.system_code(idsystem_code,customer_acc) VALUES(1,500000);
        CREATE TABLE dbo.company_details (
         idcompany int NOT NULL CONSTRAINT primary5 PRIMARY KEY, name varchar(255) NOT NULL, address varchar(110) NULL, contact varchar(50) NULL,
         footer1 varchar(max) NULL, footer2 varchar(max) NULL, email varchar(100) NOT NULL, image varbinary(max) NOT NULL, lnm varchar(30) NULL,
         EnableWhatsApp bit NOT NULL DEFAULT ((0)), AutoClear bit NOT NULL DEFAULT ((0)), SendPaymentReceipt bit NOT NULL DEFAULT ((0)),
         MpesaApi bit NOT NULL DEFAULT ((0)), ServerUrl varchar(150) NULL, UseWhatApi bit NULL DEFAULT ((0)),
         WhatApibaseUrl varchar(150) NOT NULL DEFAULT ('https://api.apiwap.com/api/v1'), WhatApiKey varchar(150) NOT NULL DEFAULT (''),
         IsThirdPartyWhatApp bit NOT NULL DEFAULT ((0)), SenderNo varchar(50) NULL, InstanceName varchar(50) NULL,
         CurrentMonthAsStartMonth bit NOT NULL DEFAULT ((0)), UseSmsGatewayApp bit NOT NULL DEFAULT ((0)));
        CREATE UNIQUE INDEX name_unique1 ON dbo.company_details(name);
        INSERT dbo.company_details(idcompany,name,address,contact,email,image,WhatApiKey) VALUES(1,'SYNTHETIC CO','NAIROBI','0700000000','',0x89504E470D0A1A0A,'synthetic-whatsapp-key');
        CREATE TABLE dbo.tblsmssettings (
         id int IDENTITY(1,1) NOT NULL CONSTRAINT primary34 PRIMARY KEY, comno varchar(55) NULL, baud int NULL, gsmtimeout int NULL,
         apiaddress varchar(100) NULL, apikey varchar(100) NULL, senderid varchar(100) NULL, partnerid varchar(100) NULL, mode int NULL, pin int NULL,
         whatsapp varchar(13) NULL);
        CREATE TABLE dbo.tblMpesaApiAuth (
         Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_tblMpesaApiAuth_Id PRIMARY KEY, [Key] varchar(150) NULL, Secret varchar(150) NULL,
         Shortcode varchar(50) NULL, HoCode varchar(50) NULL, Initiator varchar(50) NULL, [Security] varchar(max) NULL,
         Uploaded int NOT NULL DEFAULT ((0)), BaseUrl varchar(100) NOT NULL DEFAULT ('https://portal.example.test'));
        CREATE TABLE dbo.TblSms (
         id int IDENTITY(1,1) NOT NULL CONSTRAINT primary33 PRIMARY KEY, templatetype varchar(100) NULL, messagetitle varchar(55) NULL,
         template varchar(160) NULL, memberidentifiers varchar(55) NULL, balanceidentifiers varchar(55) NULL, nameidentifiers varchar(55) NULL,
         telidentifiers varchar(55) NULL, monthidentifiers varchar(55) NOT NULL DEFAULT (''), paididentifiers varchar(55) NOT NULL DEFAULT (''));
        CREATE TABLE dbo.mpesa_details (
         idvouchermpesa int IDENTITY(1,1) NOT NULL CONSTRAINT primary18 PRIMARY KEY, transaction_number varchar(225) NOT NULL, customer_name varchar(200) NULL,
         entry_date date NULL, amount decimal(15,2) NULL, transaction_date varchar(15) NULL, transaction_time varchar(15) NULL, full_message varchar(max) NULL,
         status int NULL, username varchar(45) NULL, tel varchar(15) NULL, usedat varchar(50) NULL, fullmessageid int NULL);
        CREATE UNIQUE INDEX uq__transaction ON dbo.mpesa_details(transaction_number);
        CREATE TABLE dbo.mpesa_details_deleted (
         idvouchermpesa int IDENTITY(1,1) NOT NULL CONSTRAINT PK__idvouchermpesa PRIMARY KEY, transaction_number varchar(225) NOT NULL,
         customer_name varchar(200) NULL, entry_date date NULL, amount decimal(15,2) NULL, transaction_date varchar(15) NULL DEFAULT (NULL),
         transaction_time varchar(15) NULL DEFAULT (NULL), full_message text NULL, status int NULL DEFAULT ('0'), username varchar(45) NULL, tel varchar(15) NULL,
         usedat varchar(50) NULL, fullmessageid int NULL, IsVerified bit NOT NULL DEFAULT ((0)), VerifiedBy varchar(50) NULL, VerifiedTime datetime NULL,
         BranchId int NOT NULL DEFAULT ((0)), RemoteUploaded bit NOT NULL DEFAULT ((0)), IsKbcTran bit NULL DEFAULT ((0)), Ho varchar(50) NULL,
         FromApi bit NOT NULL DEFAULT ((0)), ProcessingDate date NOT NULL DEFAULT (getdate()), DeletedBy varchar(225) NULL, DeleteDate datetime NULL,
         DeletedIdvoucherMpesa int NULL, CONSTRAINT UQ__mpesa_transaction_number UNIQUE (transaction_number));
        CREATE TABLE dbo.mpesa_message (
         idmpesa_message int IDENTITY(1,1) NOT NULL CONSTRAINT primary19 PRIMARY KEY, [date] datetime2 NULL, message varchar(max) NULL, used bigint NULL);
        """;

    private Task<int> Register(SqlConnection db, Guid id, string code, string key, string connection) => db.ExecuteAsync(
        "INSERT platform.Tenants(Id,Code,Name,ConnectionName,DatabaseServerName,DatabaseName,Enabled) VALUES(@id,@code,@code,@key,@ServerName,@database,1)",
        new { id, code, key, ServerName, database = new SqlConnectionStringBuilder(connection).InitialCatalog });

    /// <summary>The run's database name prefix; extra databases are this plus _P1.._P9.</summary>
    public string Prefix => prefix;

    /// <summary>Creates an empty extra database (suffix P1..P9) that DisposeAsync drops with the rest; returns its connection string.</summary>
    public async Task<string> CreateExtraDatabaseAsync(string suffix)
    {
        if (!Regex.IsMatch(suffix, "^P[1-9]$")) throw new InvalidOperationException("Unsafe test database suffix.");
        var settings = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SQL_ADMIN")) { InitialCatalog = "master" };
        var name = prefix + "_" + suffix;
        await using (var db = new SqlConnection(settings.ConnectionString))
        {
            await db.OpenAsync();
            await db.ExecuteAsync($"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END; CREATE DATABASE [{name}] COLLATE SQL_Latin1_General_CP1_CI_AS");
        }
        settings.InitialCatalog = name;
        return settings.ConnectionString;
    }

    public static async Task Script(string connection, string relativePath)
    {
        var name = new SqlConnectionStringBuilder(connection).InitialCatalog;
        if (!name.StartsWith("CristoreServicesManagement_Internal_", StringComparison.Ordinal)) throw new InvalidOperationException("Internal database required.");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(Root, relativePath));
        foreach (var batch in Regex.Split(sql, @"^\s*GO\s*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch)) await db.ExecuteAsync(batch);
    }

    // Owner rule (19 December 2026): isolated test databases are always deleted after the tests.
    public Task DisposeAsync() => InternalDatabases.DropAsync(prefix);
    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());
}

/// <summary>Drops the throwaway databases of one test run. Only exact isolated test names are accepted.</summary>
public static class InternalDatabases
{
    private static readonly Regex Prefix = new("^CristoreServicesManagement_Internal_[a-f0-9]{12}$");

    public static async Task DropAsync(string prefix)
    {
        if (!Prefix.IsMatch(prefix)) throw new InvalidOperationException("Unsafe test database prefix.");
        var admin = Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SQL_ADMIN");
        if (string.IsNullOrWhiteSpace(admin)) return;
        var settings = new SqlConnectionStringBuilder(admin);
        if (!settings.IntegratedSecurity || settings.DataSource is not ("localhost" or "." or "(local)"))
            throw new InvalidOperationException("Internal fixtures require explicitly configured local Windows authentication.");
        settings.InitialCatalog = "master";
        SqlConnection.ClearAllPools();
        await using var db = new SqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        // _P1.._P9: databases created inside a test (tenant provisioning, baseline checks).
        foreach (var suffix in new[] { "Master", "A", "B", "P1", "P2", "P3", "P4", "P5", "P6", "P7", "P8", "P9" })
        {
            var name = prefix + "_" + suffix;
            await db.ExecuteAsync($"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END");
        }
    }
}
