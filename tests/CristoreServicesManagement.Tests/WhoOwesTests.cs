using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

[Collection("Internal tenant SQL")]
public sealed class WhoOwesTests(IsolatedTenantDatabases databases)
{
    private sealed class Clock(DateTimeOffset instant) : TimeProvider {
        public DateTimeOffset Instant { get; set; } = instant;
        public override DateTimeOffset GetUtcNow() => Instant;
    }
    private static Clock August() => new(new DateTimeOffset(2026, 8, 29, 12, 0, 0, TimeSpan.Zero));
    private async Task<(TenantApiHost Host, HttpClient Client)> Admin(Clock? clock = null) {
        var host = new TenantApiHost(databases) { Clock = clock ?? August() };
        var user = await host.Seed("admin"); var client = host.Client(); await host.Login(client, user); return (host, client);
    }
    private static string Url(int estate, string extra = "") => $"/api/billing/who-owes?year=2026&estateId={estate}{extra}";

    [InternalSqlFact]
    public async Task UsesCurrentBillingWithPeriodFiltersFullTotalsNaturalOrderAndCompletePaging()
    {
        var estate = await M13.Estate(databases.TenantA);
        async Task<(string Account, int Id)> Add(int period, int start, decimal bf, decimal paid, string house) {
            var account = await M13.Customer(databases.TenantA, estate, 100, period: period);
            var id = await M13.Row(databases.TenantA, account, 2026, 100, bf, paid, start);
            await using var connection = new SqlConnection(databases.TenantA);
            await connection.ExecuteAsync("UPDATE dbo.customer SET gate_house_no=@house WHERE account=@account", new { account, house });
            return (account, id);
        }
        var a = await Add(1, 1, 50, 200, "H2");  // 650 owing at August
        var b = await Add(3, 6, -50, 200, "H10"); // 50 owing; prepayment before StartingMonth still counts
        var c = await Add(6, 9, 0, 0, "H1");     // not started, clear
        var d = await Add(12, 1, -100, 900, "H3"); // 200 credit
        var e = await Add(1, 1, 0, 800, "");
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("UPDATE dbo.customer SET paymentperiod=NULL WHERE account=@account", new { account = e.Account });
        var inactive = await M13.Customer(databases.TenantA, estate, 100, status: "InActive");
        await M13.Row(databases.TenantA, inactive, 2026, 100, 999, 0);
        await M13.Customer(databases.TenantA, estate, 100); // no row: never invent debt
        await M13.Row(databases.TenantA, a.Account, 2025, 100, 9999, 0);
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var owing = await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate)));
        Assert.Equal((2, 8, 700m, 700m, 0m), (owing.Total, owing.UpToMonth, owing.TotalBalance, owing.TotalOwing, owing.TotalCredit));
        Assert.Equal(new[] { a.Id, b.Id }, owing.Items.Select(x => x.RowId));
        var all = await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate, "&balance=all&all=true&skip=999&take=1")));
        Assert.True(all.Complete); Assert.Equal(5, all.Items.Count);
        Assert.Equal((5, -100m, 2100m, 500m, 700m, 200m), (all.Total, all.TotalBf, all.TotalPaid, all.TotalBalance, all.TotalOwing, all.TotalCredit));
        var ids = new[] { c.Id, a.Id, d.Id, b.Id, e.Id }; Assert.Equal(ids, all.Items.Select(x => x.RowId));
        var first = await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate, "&balance=all&take=2")));
        var next = await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate, "&balance=all&take=2&skip=2")));
        Assert.Equal(ids.Take(2), first.Items.Select(x => x.RowId)); Assert.Equal(ids.Skip(2).Take(2), next.Items.Select(x => x.RowId));
        Assert.Equal(all.TotalBalance, next.TotalBalance);
        var monthly = await M12.Read<BillingMonthlyPage>(await client.GetAsync($"/api/billing/monthly?year=2026&estateId={estate}&all=true"));
        foreach (var row in all.Items) { var original = monthly.Items.Single(x => x.RowId == row.RowId); Assert.Equal((original.Paid, original.Balance), (row.Paid, row.Balance)); }
        foreach (var period in new[] { 1, 3, 6, 12 }) {
            var selected = await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate, $"&balance=all&period={period}")));
            Assert.All(selected.Items, row => Assert.Equal(period, row.PaymentPeriod)); Assert.Equal(period == 1 ? 2 : 1, selected.Total);
        }
        Assert.Equal(3, (await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate, "&balance=clear")))).Total);
        Assert.Equal(new[] { a.Id, b.Id }, (await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate, "&balance=all&sort=balance&descending=true&take=2")))).Items.Select(x => x.RowId));
        Assert.Equal(all.Items.OrderBy(row => row.Account).Select(row => row.Account), (await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate, "&balance=all&sort=account")))).Items.Select(row => row.Account));
        Assert.Equal(1, (await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate, $"&search={a.Account}")))).Total);
        Assert.Equal(0, (await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate, "&search=%25")))).Total);
    }

    [InternalSqlFact]
    public async Task HistoricalFutureAndNairobiRolloverMatchAcceptedBillingWithoutChangingRows()
    {
        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 100, status: "InActive");
        await M13.Row(databases.TenantA, account, 2023, 100, 50, 1200);
        await M13.Row(databases.TenantA, account, 2025, 100, -50, 100, 7);
        await M13.Row(databases.TenantA, account, 2026, 100, 0, 0);
        await M13.Row(databases.TenantA, account, 2027, 100, 0, 0);
        var clock = new Clock(new DateTimeOffset(2026, 12, 31, 20, 59, 0, TimeSpan.Zero));
        var (host, client) = await Admin(clock); await using var _h = host; using var _c = client;
        var historical = await M12.Read<BillingDebtPage>(await client.GetAsync($"/api/billing/who-owes?year=2025&estateId={estate}"));
        Assert.Equal(450m, Assert.Single(historical.Items).Balance); Assert.Equal(12, historical.UpToMonth);
        Assert.Equal(50m, Assert.Single((await M12.Read<BillingDebtPage>(await client.GetAsync($"/api/billing/who-owes?year=2023&estateId={estate}"))).Items).Balance);
        Assert.Empty((await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate)))).Items); // current inactive excluded
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("UPDATE dbo.customer SET status='Active' WHERE account=@account", new { account });
        var before = await db.QueryAsync<(int, decimal)>("SELECT [year],bf FROM dbo.balance WHERE account=@account ORDER BY [year]", new { account });
        var futureUrl = $"/api/billing/who-owes?year=2027&estateId={estate}&balance=all";
        Assert.Equal((0, 0m), ((await M12.Read<BillingDebtPage>(await client.GetAsync(futureUrl))).UpToMonth, (await M12.Read<BillingDebtPage>(await client.GetAsync(futureUrl))).TotalBalance));
        clock.Instant = clock.Instant.AddMinutes(2);
        var newYear = await M12.Read<BillingDebtPage>(await client.GetAsync(futureUrl));
        Assert.Equal((1, 100m, new DateTime(2027, 1, 1)), (newYear.UpToMonth, newYear.TotalBalance, newYear.AsOf));
        Assert.Equal(1200m, (await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate)))).TotalBalance);
        Assert.Equal(before, await db.QueryAsync<(int, decimal)>("SELECT [year],bf FROM dbo.balance WHERE account=@account ORDER BY [year]", new { account }));
    }

    [InternalSqlFact]
    public async Task RequiresBillingReadAndValidatesAllBrowserSortAndScopeInputs()
    {
        var (host, client) = await M12.SignIn(databases, "customers.read"); await using var _h = host; using var _c = client;
        var estate = await M13.Estate(databases.TenantA);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url(estate))).StatusCode);
        using var anonymous = host.Client(); Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url(estate))).StatusCode);
        var admin = await host.Seed("admin"); using var allowed = host.Client(); await host.Login(allowed, admin);
        Assert.Empty((await M12.Read<BillingDebtPage>(await allowed.GetAsync(Url(estate)))).Items);
        foreach (var suffix in new[] { "&period=2", "&balance=invalid", "&sort=name%3BDROP", "&search=" + new string('a', 101) })
            Assert.Equal(HttpStatusCode.BadRequest, (await allowed.GetAsync(Url(estate, suffix))).StatusCode);
        foreach (var query in new[] { "year=0", "year=2026&estateId=0", "year=2026&estateId=2147483647" })
            Assert.Equal(HttpStatusCode.BadRequest, (await allowed.GetAsync("/api/billing/who-owes?" + query)).StatusCode);
    }

    [InternalSqlFact]
    public async Task IdenticalAccountsStayTenantLocalWithDifferentPeriodsAndBalances()
    {
        var first = await M13.Customer(databases.TenantA, await M13.Estate(databases.TenantA), 100, period: 3);
        var second = await M13.Customer(databases.TenantB, await M13.Estate(databases.TenantB), 100, period: 12);
        await using var db = new SqlConnection(databases.TenantB);
        await db.ExecuteAsync("UPDATE dbo.customer SET account=@first WHERE account=@second", new { first, second });
        await M13.Row(databases.TenantA, first, 2026, 100, 0, 100);
        await M13.Row(databases.TenantB, first, 2026, 100, 500, 0);
        await using var host = new TenantApiHost(databases) { Clock = August() }; var user = await host.Seed("admin", mirror: true);
        using var one = host.Client(); using var two = host.Client(); await host.Login(one, user); await host.Login(two, user, "tenant-b");
        var url = $"/api/billing/who-owes?year=2026&search={first}";
        var a = await M12.Read<BillingDebtPage>(await one.GetAsync(url)); var b = await M12.Read<BillingDebtPage>(await two.GetAsync(url));
        Assert.Equal((3, 700m), (Assert.Single(a.Items).PaymentPeriod, a.TotalBalance));
        Assert.Equal((12, 1300m), (Assert.Single(b.Items).PaymentPeriod, b.TotalBalance));
        Assert.Empty((await M12.Read<BillingDebtPage>(await two.GetAsync(url + "&period=3"))).Items);
    }

    [InternalSqlFact]
    public async Task CompleteReportsRefuseOversizeButPreviewStillPagesAllMatchingBalanceRows()
    {
        var estate = await M13.Estate(databases.TenantA); var account = await M13.Customer(databases.TenantA, estate, 100);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("""
            INSERT dbo.balance(account,[year],estateid,charges,StartingMonth,bf,openingbalance,cbalance)
            SELECT TOP(5001) @account,2026,@estate,100,1,0,0,0 FROM sys.all_objects a CROSS JOIN sys.all_objects b
            """, new { account, estate });
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var page = await M12.Read<BillingDebtPage>(await client.GetAsync(Url(estate, "&take=10000")));
        Assert.Equal((5001, 100, 4000800m), (page.Total, page.Items.Count, page.TotalOwing));
        var refused = await client.GetAsync(Url(estate, "&all=true")); Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("no partial report", await refused.Content.ReadAsStringAsync());
    }
}