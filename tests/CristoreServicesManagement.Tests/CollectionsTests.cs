using System.Net;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

/// <summary>M20 Collections by date: a read of every dbo.paidtoday row (desktop and web) by entry date. Uses 2018/2019 dates no other test writes.</summary>
[Collection("Internal tenant SQL")]
public sealed class CollectionsTests(IsolatedTenantDatabases databases)
{
    private static async Task<int> Paid(string tenant, string account, string entryDate, decimal amount, string? mode, string? reference, string month = "march/2019")
    {
        await using var db = new SqlConnection(tenant);
        return await db.QuerySingleAsync<int>("""
            INSERT dbo.paidtoday([date],amount,payment_id,username,entrydate,paidmode,customer,paidmonth,transactionno)
            OUTPUT inserted.idpaidtoday VALUES(@entryDate,@amount,'','desk-test',@entryDate,@mode,@account,@month,@reference)
            """, new { account, entryDate, amount, mode, reference, month });
    }

    private static string Url(string extra = "") => "/api/billing/collections?from=2019-03-01&to=2019-03-03" + extra;

    [InternalSqlFact]
    public async Task ListsEveryCollectionNewestFirstWithDayAndModeTotalsIncludingDeletedAccountsAndReversals()
    {
        var estate = await M13.Estate(databases.TenantA);
        var a = await M13.Customer(databases.TenantA, estate, 100);
        var b = await M13.Customer(databases.TenantA, estate, 100);
        var gone = "GONE" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var code = "T" + Guid.NewGuid().ToString("N")[..9].ToUpperInvariant();
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("INSERT dbo.mpesa_details(transaction_number,transaction_date) VALUES(@code,'01/03/19 10:00')", new { code });
        var r1 = await Paid(databases.TenantA, a, "2019-03-01", 500, "Mpesa", code);
        var r2 = await Paid(databases.TenantA, b, "2019-03-01", 300, "CASH", "C-1");
        var r3 = await Paid(databases.TenantA, gone, "2019-03-02", 200, "MPESA", "X-1");
        var r4 = await Paid(databases.TenantA, a, "2019-03-03", -500, "Mpesa", "REV-1");
        var r5 = await Paid(databases.TenantA, b, "2019-03-03", 40, null, null);
        await Paid(databases.TenantA, a, "2019-03-04", 999, "Mpesa", "LATER");
        await Paid(databases.TenantA, a, "2019-02-28", 777, "Mpesa", "EARLIER");
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;

        var page = await M12.Read<CollectionsPage>(await client.GetAsync(Url()));
        Assert.Equal((5, 540m), (page.Total, page.TotalAmount));
        Assert.Equal(new[] { r5, r4, r3, r2, r1 }, page.Items.Select(x => x.Id));
        var first = page.Items.Single(x => x.Id == r1);
        Assert.Equal((a, "BILLING TEST " + a, code, "01/03/19 10:00", "MPESA", 500m, new DateTime(2019, 3, 1)),
            (first.Account, first.Name, first.Reference, first.MpesaDate, first.Mode, first.Amount, first.EntryDate));
        Assert.StartsWith("BILLING ESTATE", first.EstateName);
        var deleted = page.Items.Single(x => x.Id == r3);
        Assert.Equal((gone, (string?)null, (string?)null), (deleted.Account, deleted.Name, deleted.EstateName));
        Assert.Equal("Not recorded", page.Items.Single(x => x.Id == r5).Mode);
        Assert.Equal(new[] { (new DateTime(2019, 3, 3), 2, -460m), (new DateTime(2019, 3, 2), 1, 200m), (new DateTime(2019, 3, 1), 2, 800m) },
            page.ByDay.Select(d => (d.Date, d.Count, d.Amount)));
        Assert.Equal(new[] { ("CASH", 1, 300m), ("MPESA", 3, 200m), ("Not recorded", 1, 40m) }, page.ByMode.Select(m => (m.Mode, m.Count, m.Amount)));

        var one = await M12.Read<CollectionsPage>(await client.GetAsync(Url("&take=2")));
        var two = await M12.Read<CollectionsPage>(await client.GetAsync(Url("&take=2&skip=2")));
        Assert.Equal(new[] { r5, r4 }, one.Items.Select(x => x.Id)); Assert.Equal(new[] { r3, r2 }, two.Items.Select(x => x.Id));
        Assert.Equal((5, 540m, 3), (two.Total, two.TotalAmount, two.ByDay.Count));
        var all = await M12.Read<CollectionsPage>(await client.GetAsync(Url("&all=true&skip=4&take=1")));
        Assert.True(all.Complete); Assert.Equal(5, all.Items.Count);

        Assert.Equal((1, 300m), Totals(await M12.Read<CollectionsPage>(await client.GetAsync(Url("&mode=cash")))));
        Assert.Equal((1, 40m), Totals(await M12.Read<CollectionsPage>(await client.GetAsync(Url("&mode=Not%20recorded")))));
        Assert.Equal((2, 340m), Totals(await M12.Read<CollectionsPage>(await client.GetAsync(Url($"&search={b}")))));
        Assert.Equal((1, 200m), Totals(await M12.Read<CollectionsPage>(await client.GetAsync(Url($"&search={gone}")))));
        Assert.Equal((1, 500m), Totals(await M12.Read<CollectionsPage>(await client.GetAsync(Url($"&search={code}")))));
        Assert.Equal((2, 0m), Totals(await M12.Read<CollectionsPage>(await client.GetAsync(Url($"&search=BILLING%20TEST%20{a}")))));
        var inEstate = await M12.Read<CollectionsPage>(await client.GetAsync(Url($"&estateId={estate}")));
        Assert.Equal((4, 340m), Totals(inEstate)); Assert.Equal(estate, inEstate.EstateId); Assert.StartsWith("BILLING ESTATE", inEstate.EstateName);
        Assert.Equal(0, (await M12.Read<CollectionsPage>(await client.GetAsync(Url("&search=%25")))).Total);
        Assert.Equal((1, 999m), Totals(await M12.Read<CollectionsPage>(await client.GetAsync("/api/billing/collections?from=2019-03-04&to=2019-03-04"))));
    }

    private static (int, decimal) Totals(CollectionsPage page) => (page.Total, page.TotalAmount);

    [InternalSqlFact]
    public async Task RequiresBillingReadAndValidatesDatesAndFilters()
    {
        var (host, client) = await M12.SignIn(databases, "customers.read"); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url())).StatusCode);
        using var anonymous = host.Client(); Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url())).StatusCode);
        var (readerHost, allowed) = await M12.SignIn(databases, "billing.read"); await using var _r = readerHost; using var _a = allowed;
        Assert.Equal(HttpStatusCode.OK, (await allowed.GetAsync(Url())).StatusCode);
        foreach (var query in new[] { "from=2019-03-03&to=2019-03-01", "to=2019-03-01", "from=2019-03-01", "from=1999-12-31&to=2019-03-01", "from=2019-03-01&to=2101-01-01",
                     "from=2019-03-01&to=2019-03-03&estateId=0", "from=2019-03-01&to=2019-03-03&estateId=2147483647",
                     "from=2019-03-01&to=2019-03-03&search=" + new string('a', 101), "from=2019-03-01&to=2019-03-03&mode=" + new string('m', 56) })
            Assert.Equal(HttpStatusCode.BadRequest, (await allowed.GetAsync("/api/billing/collections?" + query)).StatusCode);
    }

    [InternalSqlFact]
    public async Task IdenticalAccountsStayTenantLocal()
    {
        var account = "ISO" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
        await Paid(databases.TenantA, account, "2019-04-10", 111, "Mpesa", "ISO-A");
        await Paid(databases.TenantB, account, "2019-04-10", 222, "Mpesa", "ISO-B");
        await using var host = new TenantApiHost(databases); var user = await host.Seed("admin", mirror: true);
        using var one = host.Client(); using var two = host.Client(); await host.Login(one, user); await host.Login(two, user, "tenant-b");
        var url = $"/api/billing/collections?from=2019-04-10&to=2019-04-10&search={account}";
        Assert.Equal((1, 111m), Totals(await M12.Read<CollectionsPage>(await one.GetAsync(url))));
        Assert.Equal((1, 222m), Totals(await M12.Read<CollectionsPage>(await two.GetAsync(url))));
    }

    [InternalSqlFact]
    public async Task CompleteReportsRefuseOversizeButTheScreenStillPages()
    {
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("""
                INSERT dbo.paidtoday([date],amount,payment_id,username,entrydate,paidmode,customer,paidmonth,transactionno)
                SELECT TOP(20001) '20180105',1,'','bulk-test','20180105','CASH','BULK','january/2018',NULL FROM sys.all_objects a CROSS JOIN sys.all_objects b
                """);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        const string url = "/api/billing/collections?from=2018-01-05&to=2018-01-05";
        var page = await M12.Read<CollectionsPage>(await client.GetAsync(url + "&take=10000"));
        Assert.Equal((20001, 100, 20001m), (page.Total, page.Items.Count, page.TotalAmount));
        var refused = await client.GetAsync(url + "&all=true"); Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("no partial report", await refused.Content.ReadAsStringAsync());
    }
}
