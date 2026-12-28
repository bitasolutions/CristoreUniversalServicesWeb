using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M32 Generate a year: customers with no payment in 12 months who owe can be left out and set InActive, and reactivated later.
// Each test works on its own billing year (the host clock is set in it), so generating never touches another test's customers.
[Collection("Internal tenant SQL")]
public sealed class YearExcludeTests(IsolatedTenantDatabases databases)
{
    private const string Flag = "No payment 12 months";

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Instant { get; set; }
        public override DateTimeOffset GetUtcNow() => Instant;
    }

    private sealed record Setup(TenantApiHost Host, HttpClient Client, Clock Clock, int Estate, int Year) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }

    /// <summary>A signed-in host whose business today is 15 June of <paramref name="year"/> (EAT).</summary>
    private async Task<Setup> Start(int year, string[]? permissions = null, int month = 6)
    {
        var clock = new Clock { Instant = new DateTimeOffset(year, month, 15, 9, 0, 0, TimeSpan.Zero) };
        var host = new TenantApiHost(databases) { Clock = clock };
        var user = await host.Seed(permissions is null ? "admin" : IsolatedTenantDatabases.NoPermissionRole);
        if (permissions is not null)
        {
            await using var db = new SqlConnection(databases.TenantA);
            foreach (var p in permissions) await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,@p)", new { user.Id, p });
        }
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return new(host, client, clock, await M13.Estate(databases.TenantA), year);
    }

    /// <summary>An active customer with a previous-year row: owing 6000 when bf is 0, in credit when bf is -7000.</summary>
    private async Task<string> Customer(Setup s, decimal bf = 0)
    {
        var account = await M13.Customer(databases.TenantA, s.Estate, 500);
        await M13.Row(databases.TenantA, account, s.Year - 1, 500, bf: bf, received: 0);
        return account;
    }

    private async Task Pay(string account, DateTime date, decimal paid)
    {
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("""
            INSERT dbo.customer_statement(invoice_no,cust_acc,[date],amount,paid,memo,entrydate,statementcomment,billyear,IsOpeningAcc)
            VALUES('X',@account,@date,0,@paid,'test',@date,'Payment',YEAR(@date),0)
            """, new { account, date, paid });
    }

    private static async Task<BillingPreview> Preview(Setup s, bool exclude) =>
        await M12.Read<BillingPreview>(await s.Client.GetAsync($"/api/billing/preview?year={s.Year}&estateId={s.Estate}&take=100&excludeUnpaid={(exclude ? "true" : "false")}"));

    private static async Task<BillingRunView> Generate(Setup s, bool exclude) =>
        await M12.Read<BillingRunView>(await s.Client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(s.Year, exclude)), HttpStatusCode.Created);

    private async Task<(string Status, int Rows, int Bills)> State(string account, int year)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return await db.QuerySingleAsync<(string, int, int)>("""
            SELECT (SELECT status FROM dbo.customer WHERE account=@account),
                   (SELECT COUNT(*) FROM dbo.balance WHERE account=@account AND [year]=@year),
                   (SELECT COUNT(*) FROM dbo.customer_statement WHERE cust_acc=@account AND billyear=@year AND statementcomment='Invoice/Bill')
            """, new { account, year });
    }

    [InternalSqlFact]
    public async Task MigrationAddsTableAndReplays()
    {
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name='billing_run_inactive' AND schema_id=SCHEMA_ID('dbo')"));
        const string shape = "SELECT (SELECT COUNT(*) FROM sys.tables) * 1000 + (SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.billing_run_inactive'))";
        var before = await db.QuerySingleAsync<int>(shape);
        await IsolatedTenantDatabases.Script(databases.TenantA, "database/universal/030_billing_run_inactive.sql");
        Assert.Equal(before, await db.QuerySingleAsync<int>(shape));
    }

    [InternalSqlFact]
    public async Task NoPaymentAndOwingIsFlaggedOthersAreNot()
    {
        await using var s = await Start(2031);
        var owing = await Customer(s);
        var paid = await Customer(s); await Pay(paid, new DateTime(2030, 9, 1), 500);
        var credit = await Customer(s, bf: -7000);
        var reversed = await Customer(s); await Pay(reversed, new DateTime(2030, 9, 1), 500); await Pay(reversed, new DateTime(2030, 10, 1), -500);
        var old = await Customer(s); await Pay(old, new DateTime(2030, 6, 1), 500);

        var lines = (await Preview(s, false)).Items.ToDictionary(l => l.Account);
        Assert.Contains(Flag, lines[owing].Flags);
        Assert.DoesNotContain(Flag, lines[paid].Flags);
        Assert.DoesNotContain(Flag, lines[credit].Flags);
        Assert.Contains(Flag, lines[reversed].Flags);
        Assert.Contains(Flag, lines[old].Flags);
        var only = await M12.Read<BillingPreview>(await s.Client.GetAsync($"/api/billing/preview?year={s.Year}&estateId={s.Estate}&flag=No%20payment%2012%20months"));
        Assert.Equal(new[] { owing, reversed, old }.Order(), only.Items.Select(i => i.Account).Order());
    }

    [InternalSqlFact]
    public async Task TickedBoxLeavesThemOutOfTotalsAndCountsThem()
    {
        await using var s = await Start(2032);
        await Customer(s);
        var paid = await Customer(s); await Pay(paid, new DateTime(2031, 9, 1), 500);

        var open = await Preview(s, false);
        Assert.Equal((2, 24, 12000m, 0), (open.Customers, open.BillLines, open.TotalBf, open.ToInactivate));
        var ticked = await Preview(s, true);
        Assert.Equal((1, 12, 6000m, 1), (ticked.Customers, ticked.BillLines, ticked.TotalBf, ticked.ToInactivate));
        Assert.Equal(2, ticked.Items.Count);
    }

    [InternalSqlFact]
    public async Task GenerateWithBoxMakesThemInactiveWithoutRowsAndListsThem()
    {
        await using var s = await Start(2033);
        var owing = await Customer(s);
        var paid = await Customer(s); await Pay(paid, new DateTime(2032, 9, 1), 500);

        var run = await Generate(s, true);
        Assert.Equal(("InActive", 0, 0), await State(owing, s.Year));
        Assert.Equal(("Active", 1, 12), await State(paid, s.Year));
        Assert.Equal(1, run.Inactivated);
        Assert.Equal(1, run.Customers);
        var list = await M12.Read<BillingRunInactivePage>(await s.Client.GetAsync($"/api/billing/runs/{run.Id}/inactive"));
        var line = Assert.Single(list.Items);
        Assert.Equal((owing, "InActive", 6000m, (DateTime?)null), (line.Account, line.Status, line.NewBf, line.ReactivatedUtc));
        Assert.NotNull(line.CustomerId);
    }

    [InternalSqlFact]
    public async Task GenerateWithoutBoxChangesNobodysStatus()
    {
        await using var s = await Start(2034);
        var owing = await Customer(s);
        var run = await Generate(s, false);
        Assert.Equal(("Active", 1, 12), await State(owing, s.Year));
        Assert.Equal(0, run.Inactivated);
        Assert.Empty((await M12.Read<BillingRunInactivePage>(await s.Client.GetAsync($"/api/billing/runs/{run.Id}/inactive"))).Items);
    }

    private async Task<int> CustomerId(string account)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return await db.QuerySingleAsync<int>("SELECT idcustomer FROM dbo.customer WHERE account=@account", new { account });
    }

    private static Task<HttpResponseMessage> Reactivate(Setup s, int id) => s.Client.PostAsync($"/api/customers/{id}/reactivate", null);

    private async Task<decimal> Bf(string account, int year)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return await db.QuerySingleAsync<decimal>("SELECT bf FROM dbo.balance WHERE account=@account AND [year]=@year", new { account, year });
    }

    [InternalSqlFact]
    public async Task ReactivateSetsActiveAddsTheMissedYearAndMarksTheLine()
    {
        await using var s = await Start(2038);
        var owing = await Customer(s);
        var run = await Generate(s, true);
        Assert.Equal(("InActive", 0, 0), await State(owing, s.Year));

        var result = await M12.Read<CustomerReactivation>(await Reactivate(s, await CustomerId(owing)));
        Assert.Equal([2038], result.YearsAdded);
        Assert.Equal(owing, result.Account);
        Assert.Equal(("Active", 1, 12), await State(owing, s.Year));
        Assert.Equal(6000m, await Bf(owing, s.Year));
        var line = Assert.Single((await M12.Read<BillingRunInactivePage>(await s.Client.GetAsync($"/api/billing/runs/{run.Id}/inactive"))).Items);
        Assert.Equal("Active", line.Status);
        Assert.NotNull(line.ReactivatedUtc);
        Assert.False(string.IsNullOrEmpty(line.ReactivatedBy));
    }

    [InternalSqlFact]
    public async Task ReactivatingAnActiveCustomerIs409()
    {
        await using var s = await Start(2039);
        var active = await Customer(s);
        Assert.Equal(HttpStatusCode.Conflict, (await Reactivate(s, await CustomerId(active))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Reactivate(s, int.MaxValue)).StatusCode);
        Assert.Equal(("Active", 0, 0), await State(active, s.Year));
    }

    [InternalSqlFact]
    public async Task ReactivateAddsYearsOldestFirst()
    {
        await using var s = await Start(2040, month: 12);
        var owing = await Customer(s);
        var paid = await Customer(s); await Pay(paid, new DateTime(2040, 9, 1), 500);
        await Generate(s, true);
        await M12.Read<BillingRunView>(await s.Client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(2041)), HttpStatusCode.Created);
        Assert.Equal(("InActive", 0, 0), await State(owing, 2041));

        var result = await M12.Read<CustomerReactivation>(await Reactivate(s, await CustomerId(owing)));
        Assert.Equal([2040, 2041], result.YearsAdded);
        Assert.Equal(6000m, await Bf(owing, 2040));
        Assert.Equal(12000m, await Bf(owing, 2041)); // from the 2040 row just added: 6000 + 12 x 500, nothing received
    }

    [InternalSqlFact]
    public async Task ReactivateWithoutCustomersWriteIs403()
    {
        await using var s = await Start(2042, ["billing.read", "customers.read"]);
        var account = await M13.Customer(databases.TenantA, s.Estate, 500, status: "InActive");
        Assert.Equal(HttpStatusCode.Forbidden, (await Reactivate(s, await CustomerId(account))).StatusCode);
        Assert.Equal(("InActive", 0, 0), await State(account, s.Year));
    }
}
