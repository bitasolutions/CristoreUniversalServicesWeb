using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M13 regular-customer billing: preview, generation and the run log on the desktop balance/customer_statement tables.
[Collection("Internal tenant SQL")]
public sealed class BillingTests(IsolatedTenantDatabases databases)
{
    private static readonly string[] BillingPermissions = ["billing.read", "billing.generate", "billing.payments", "billing.reverse"];
    private static readonly string[] BillingTables = ["billing_run", "billing_run_line", "regular_payment", "regular_payment_reversal", "regular_payment_effect"];

    [InternalSqlFact]
    public async Task MigrationAddsBillingTablesPermissionsAndReplays()
    {
        foreach (var tenant in new[] { databases.TenantA, databases.TenantB })
        {
            await using var db = new SqlConnection(tenant);
            var tables = (await db.QueryAsync<string>("SELECT name FROM sys.tables WHERE schema_id = SCHEMA_ID('dbo')")).ToHashSet();
            foreach (var t in BillingTables) Assert.Contains(t, tables);
            var granted = (await db.QueryAsync<string>("SELECT Permission FROM app.RolePermissions WHERE RoleCode = N'user'")).ToHashSet();
            foreach (var p in BillingPermissions) Assert.Contains(p, granted);

            await db.OpenAsync();
            await using (var tx = (SqlTransaction)await db.BeginTransactionAsync())
            {
                var account = await db.QuerySingleAsync<int>("SELECT TOP 1 id FROM dbo.money_account", transaction: tx);
                const string insert = "INSERT dbo.money_movement(accountid,[date],amount,sourcekind,sourceid,description,username,recordedutc) VALUES(@account,'2026-01-01',1,@kind,1,'t','t',SYSUTCDATETIME())";
                await db.ExecuteAsync(insert, new { account, kind = "CustomerPayment" }, tx);
                var bogus = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(insert, new { account, kind = "Bogus" }, tx));
                Assert.Equal(547, bogus.Number);
            }

            const string shape = "SELECT (SELECT COUNT(*) FROM app.RolePermissions), (SELECT COUNT(*) FROM sys.tables)";
            var before = await db.QuerySingleAsync<(int, int)>(shape);
            await IsolatedTenantDatabases.Script(tenant, "database/universal/014_regular_billing.sql");
            Assert.Equal(before, await db.QuerySingleAsync<(int, int)>(shape));
        }
    }

    private const int Year = 2027;

    [InternalSqlFact]
    public async Task PreviewComputesNewBfAndFlags()
    {
        var estate = await M13.Estate(databases.TenantA);
        var a = await M13.Customer(databases.TenantA, estate, 500);
        var b = await M13.Customer(databases.TenantA, estate, 500);
        var c = await M13.Customer(databases.TenantA, estate, 500);
        var d = await M13.Customer(databases.TenantA, estate, 400, accountDate: new DateTime(Year, 3, 5));
        await M13.Customer(databases.TenantA, estate, 500, status: "Inactive");
        await M13.Customer(databases.TenantA, estate, 500, category: "Credit");
        await M13.Customer(databases.TenantA, estate, 500, period: 3);
        await M13.Row(databases.TenantA, a, Year - 1, 500, bf: 200, received: 5000);
        await M13.Row(databases.TenantA, b, Year - 1, 500, bf: 0, received: 7000);
        await M13.Row(databases.TenantA, c, Year - 1, 500, bf: 0, received: 0);
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;

        var preview = await M12.Read<BillingPreview>(await client.GetAsync($"/api/billing/preview?year={Year}&estateId={estate}&take=50"));
        Assert.Equal(4, preview.Total);
        Assert.Equal(4, preview.Customers);
        var lines = preview.Items.ToDictionary(l => l.Account);
        Assert.Equal((1200m, 12), (lines[a].NewBf, lines[a].BillLines)); Assert.Empty(lines[a].Flags);
        Assert.Equal(-1000m, lines[b].NewBf); Assert.Equal(["Credit carried"], lines[b].Flags);
        Assert.Equal(6000m, lines[c].NewBf); Assert.Equal(["Paid nothing"], lines[c].Flags);
        Assert.Equal((0m, 3, 10), (lines[d].NewBf, lines[d].StartingMonth, lines[d].BillLines)); Assert.Equal(["New customer"], lines[d].Flags);
        Assert.Equal(12 * 3 + 10, preview.BillLines);
        Assert.Equal(1200m - 1000m + 6000m, preview.TotalBf);
        Assert.Equal(1, preview.FlagCounts["Credit carried"]);

        var credit = await M12.Read<BillingPreview>(await client.GetAsync($"/api/billing/preview?year={Year}&estateId={estate}&flag=Credit%20carried"));
        Assert.Equal(b, Assert.Single(credit.Items).Account);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE [year]=@Year AND account IN @accounts", new { Year, accounts = new[] { a, b, c, d } }));
    }

    [InternalSqlFact]
    public async Task GenerateWritesDesktopRowsBillsAndRun()
    {
        var estate = await M13.Estate(databases.TenantA);
        var a = await M13.Customer(databases.TenantA, estate, 650);
        await M13.Row(databases.TenantA, a, Year - 1, 500, bf: 200, received: 5000);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;

        var run = await M12.Read<BillingRunView>(await client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(Year)), HttpStatusCode.Created);
        Assert.Equal(Year, run.Year);
        await using var db = new SqlConnection(databases.TenantA);
        var row = await db.QuerySingleAsync<(int Id, string Code, decimal Bf, decimal Opening, decimal CBalance, decimal Charges, int Start, int? EstateId, decimal Months)>("""
            SELECT idbalance, code, bf, openingbalance, cbalance, charges, StartingMonth, estateid,
              january+february+march+april+may+june+july+august+september+october+november+december FROM dbo.balance WHERE account=@a AND [year]=@Year
            """, new { a, Year });
        Assert.Equal(("", 1200m, 1200m, 1200m, 650m, 1, (int?)estate, 0m), (row.Code, row.Bf, row.Opening, row.CBalance, row.Charges, row.Start, row.EstateId, row.Months));
        var bills = (await db.QueryAsync<(string No, string Memo, decimal Amount, int BillYear)>(
            "SELECT invoice_no, memo, amount, billyear FROM dbo.customer_statement WHERE cust_acc=@a AND statementcomment='Invoice/Bill' ORDER BY idcustomer_statement", new { a })).ToList();
        Assert.Equal(12, bills.Count);
        Assert.Equal(("Jan/2027", "Jan/2027", 650m, Year), bills[0]);
        Assert.Equal("Dec/2027", bills[11].No);

        var detail = await M12.Read<BillingRunPage>(await client.GetAsync($"/api/billing/runs/{run.Id}?search={a}"));
        var line = Assert.Single(detail.Items);
        Assert.Equal((row.Id, true, 12, 500m, 200m, 5000m, 1200m), (line.BalanceId, line.RowCreated, line.BillLines, line.PreviousCharges, line.PreviousBf, line.PreviousReceived, line.NewBf));
        Assert.Contains((await M12.Read<BillingRunList>(await client.GetAsync("/api/billing/runs"))).Items, r => r.Id == run.Id);
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE Action='BillingGenerated' AND EntityId=@Id", new { run.Id }));
    }

    [InternalSqlFact]
    public async Task RerunFillsOnlyMissingBills()
    {
        var estate = await M13.Estate(databases.TenantA);
        var a = await M13.Customer(databases.TenantA, estate, 300);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        await M12.Read<BillingRunView>(await client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(Year)), HttpStatusCode.Created);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("DELETE dbo.customer_statement WHERE cust_acc=@a AND invoice_no IN ('Mar/2027','Jul/2027')", new { a });
        var b = await M13.Customer(databases.TenantA, estate, 300);

        var second = await M12.Read<BillingRunView>(await client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(Year)), HttpStatusCode.Created);
        var lines = (await M12.Read<BillingRunPage>(await client.GetAsync($"/api/billing/runs/{second.Id}?take=100"))).Items.ToDictionary(l => l.Account);
        Assert.Equal((false, 2), (lines[a].RowCreated, lines[a].BillLines));
        Assert.Equal((true, 12), (lines[b].RowCreated, lines[b].BillLines));
        Assert.Equal(12, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.customer_statement WHERE cust_acc=@a AND billyear=@Year", new { a, Year }));
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE account=@a AND [year]=@Year", new { a, Year }));
        var third = await client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(Year));
        Assert.Equal(HttpStatusCode.BadRequest, third.StatusCode);
        Assert.Contains("Nothing to generate", await third.Content.ReadAsStringAsync());
    }

    [InternalSqlFact]
    public async Task ConcurrentRunsCreateEachRowAndBillOnce()
    {
        var estate = await M13.Estate(databases.TenantA);
        var accounts = new List<string>();
        for (var i = 0; i < 5; i++) accounts.Add(await M13.Customer(databases.TenantA, estate, 100));
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var results = await Task.WhenAll(client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(Year)), client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(Year)));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(results, r => r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(5, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE [year]=@Year AND account IN @accounts", new { Year, accounts }));
        Assert.Equal(60, await db.QuerySingleAsync<int>("SELECT COUNT(DISTINCT cust_acc + invoice_no) FROM dbo.customer_statement WHERE billyear=@Year AND cust_acc IN @accounts", new { Year, accounts }));
        Assert.Equal(60, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.customer_statement WHERE billyear=@Year AND cust_acc IN @accounts", new { Year, accounts }));
    }

    [InternalSqlFact]
    public async Task GenerateNeedsBillingGenerateAndRunsAreTenantIsolated()
    {
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(Year))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/billing/preview?year={Year}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/billing/preview?year=1999")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/billing/estate-options")).StatusCode);
        var otherId = 900000 + Random.Shared.Next(1, 99999);
        await using (var b = new SqlConnection(databases.TenantB))
            await b.ExecuteAsync("SET IDENTITY_INSERT dbo.billing_run ON; INSERT dbo.billing_run(id,[year],username,recordedutc,customers,rowscreated,billlines,totalbf) VALUES(@otherId,2027,'t',SYSUTCDATETIME(),0,0,0,0); SET IDENTITY_INSERT dbo.billing_run OFF;", new { otherId });
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/billing/runs/{otherId}")).StatusCode);
    }

    [InternalSqlFact]
    public async Task CustomersWhoJoinedAfterTheYearAreNotBilledForIt()
    {
        var estate = await M13.Estate(databases.TenantA);
        var later = await M13.Customer(databases.TenantA, estate, 500, accountDate: new DateTime(2027, 1, 5));
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;
        var preview = await M12.Read<BillingPreview>(await client.GetAsync($"/api/billing/preview?year=2026&estateId={estate}"));
        Assert.DoesNotContain(preview.Items, l => l.Account == later);
    }

    [InternalSqlFact]
    public async Task Migration015IndexesTheDesktopBillingLookups()
    {
        foreach (var tenant in new[] { databases.TenantA, databases.TenantB })
        {
            await using var db = new SqlConnection(tenant);
            var names = (await db.QueryAsync<string>("SELECT name FROM sys.indexes WHERE object_id IN (OBJECT_ID('dbo.balance'),OBJECT_ID('dbo.customer_statement'),OBJECT_ID('dbo.paidtoday'))")).ToHashSet();
            Assert.Contains("IX_balance_account_year", names);
            Assert.Contains("IX_customer_statement_account_billyear", names);
            Assert.Contains("IX_paidtoday_transactionno", names);
            await IsolatedTenantDatabases.Script(tenant, "database/universal/015_billing_indexes.sql");
        }
    }

}

/// <summary>Synthetic desktop estates, regular customers and balance rows for M13 tests (no production rows).</summary>
internal static class M13
{
    public static async Task<int> Estate(string tenant)
    {
        await using var db = new SqlConnection(tenant);
        var code = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        return await db.QuerySingleAsync<int>("INSERT dbo.estate(estate_no,estate,charges) OUTPUT inserted.id VALUES(@code,@name,100)", new { code, name = "BILLING ESTATE " + code });
    }

    public static async Task<string> Customer(string tenant, int estateId, decimal charges, DateTime? accountDate = null, string status = "Active", string category = "Cash", int period = 1)
    {
        var account = "B" + Guid.NewGuid().ToString("N")[..9].ToUpperInvariant();
        await using var db = new SqlConnection(tenant);
        await db.ExecuteAsync("""
            INSERT dbo.customer(account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no,paymentperiod,charges,estateid)
            VALUES(@account,@name,@phone,'',@status,@d,@category,'X001','H1',@period,@charges,@estateId)
            """, new { account, name = "BILLING TEST " + account, phone = "07" + Random.Shared.Next(10000000, 99999999), status, d = accountDate ?? new DateTime(2020, 1, 1), category, period, charges, estateId });
        return account;
    }

    /// <summary>A desktop balance row; <paramref name="received"/> is put in January (or the given month).</summary>
    public static async Task<int> Row(string tenant, string account, int year, decimal charges, decimal bf, decimal received, int startingMonth = 1, int month = 1)
    {
        await using var db = new SqlConnection(tenant);
        var column = CristoreServicesManagement.Domain.BillingRules.MonthColumn(month);
        return await db.QuerySingleAsync<int>($"""
            INSERT dbo.balance(account,code,[year],estateid,charges,bf,openingbalance,cbalance,StartingMonth,{column})
            OUTPUT inserted.idbalance
            SELECT @account,'',@year,c.estateid,@charges,@bf,@bf,@bf,@startingMonth,@received FROM dbo.customer c WHERE c.account=@account
            """, new { account, year, charges, bf, startingMonth, received });
    }
}
