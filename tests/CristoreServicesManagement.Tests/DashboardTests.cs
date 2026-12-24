using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M23: admin dashboard. Figures reuse Who owes (balance) and Collections by date (paidtoday), so they must match those reports.
[Collection("Internal tenant SQL")]
public sealed class DashboardTests(IsolatedTenantDatabases databases)
{
    private sealed class Clock : TimeProvider
    {
        // 15 March 2031, 10:00 EAT: a year no other test writes to, so "today" and 2031 hold only this test's rows.
        public override DateTimeOffset GetUtcNow() => new(2031, 3, 15, 7, 0, 0, TimeSpan.Zero);
    }

    private async Task<(TenantApiHost Host, HttpClient Client)> Admin()
    {
        var host = new TenantApiHost(databases) { Clock = new Clock() };
        var user = await host.Seed("admin"); var client = host.Client(); await host.Login(client, user);
        return (host, client);
    }

    private async Task Paid(string account, DateTime entry, decimal amount)
    {
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("INSERT dbo.paidtoday([date],amount,payment_id,username,entrydate,paidmode,customer) VALUES(@entry,@amount,'T','test',@entry,'CASH',@account)",
            new { entry, amount, account });
    }

    [InternalSqlFact]
    public async Task DashboardFiguresMatchTheReports()
    {
        var e = await M13.Estate(databases.TenantA);
        var f = await M13.Estate(databases.TenantA);
        var a = await M13.Customer(databases.TenantA, e, 100, accountDate: new DateTime(2031, 3, 2));
        var b = await M13.Customer(databases.TenantA, e, 200);
        var inactive = await M13.Customer(databases.TenantA, e, 100, status: "InActive");
        var other = await M13.Customer(databases.TenantA, f, 100);
        await M13.Row(databases.TenantA, a, 2031, 100, 50, 120, startingMonth: 1, month: 1);
        await M13.Row(databases.TenantA, b, 2031, 200, 0, 0, startingMonth: 3);
        await M13.Row(databases.TenantA, inactive, 2031, 100, 0, 0);
        await M13.Row(databases.TenantA, other, 2031, 100, 0, 0);
        await M13.Row(databases.TenantA, a, 2030, 100, 0, 0);
        await Paid(a, new DateTime(2031, 1, 10), 120);
        await Paid(a, new DateTime(2031, 3, 5), 300);
        await Paid(other, new DateTime(2031, 3, 6), 999);

        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var view = await M12.Read<DashboardView>(await client.GetAsync($"/api/dashboard?year=2031&month=3&estateId={e}"));
        Assert.Equal((2031, 3, e), (view.Year, view.Month, view.EstateId));
        Assert.Equal(12, view.Months.Count);
        Assert.Equal(new DashboardMonth(1, 100, 120), view.Months[0]);
        Assert.Equal(new DashboardMonth(3, 300, 300), view.Months[2]);
        Assert.All(view.Months.Skip(3), m => Assert.Equal((0m, 0m), (m.Billed, m.Collected)));
        var t = view.Tiles;
        Assert.Equal((300m, 300m, 430m, 2), (t.Billed, t.Collected, t.Outstanding, t.OwingCustomers));
        Assert.Equal((2, 1, 1), (t.ActiveCustomers, t.InactiveCustomers, t.NewThisMonth));
        var row = Assert.Single(view.Estates);
        Assert.Equal((e, 2, 300m, 300m, 430m), (row.EstateId, row.Customers, row.Billed, row.Collected, row.Outstanding));
        Assert.Equal((2, 300m, 300m, 430m), (view.Total.Customers, view.Total.Billed, view.Total.Collected, view.Total.Outstanding));

        // Review fix: an earlier month of this year still shows what is owed today (Who owes); billed follows the month.
        var january = await M12.Read<DashboardView>(await client.GetAsync($"/api/dashboard?year=2031&month=1&estateId={e}"));
        Assert.Equal((430m, 2, 100m), (january.Tiles.Outstanding, january.Tiles.OwingCustomers, january.Tiles.Billed));

        // A past year counts all 12 months, as Who owes does.
        var past = await M12.Read<DashboardView>(await client.GetAsync($"/api/dashboard?year=2030&month=6&estateId={e}"));
        Assert.Equal(1200m, past.Tiles.Outstanding);
    }

    [InternalSqlFact]
    public async Task FutureMonthShowsZeros()
    {
        var e = await M13.Estate(databases.TenantA);
        var a = await M13.Customer(databases.TenantA, e, 100);
        await M13.Row(databases.TenantA, a, 2031, 100, 0, 0);
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var view = await M12.Read<DashboardView>(await client.GetAsync($"/api/dashboard?year=2032&month=1&estateId={e}"));
        Assert.Equal((0m, 0m, 0m), (view.Tiles.Billed, view.Tiles.Collected, view.Tiles.Outstanding));
        Assert.All(view.Months, m => Assert.Equal(0m, m.Billed));
    }

    [InternalSqlFact]
    public async Task AttentionListsWhatNeedsFixing()
    {
        var e = await M13.Estate(databases.TenantA);
        var zero = await M13.Customer(databases.TenantA, e, 0);
        await M13.Row(databases.TenantA, zero, 2031, 0, 0, 0);
        await using var db = new SqlConnection(databases.TenantA);
        var bare = await db.QuerySingleAsync<int>("INSERT dbo.estate(estate_no,estate,charges) OUTPUT inserted.id VALUES('ZC' + LEFT(CONVERT(varchar(36),NEWID()),3),'AAA NO CHARGES ESTATE',0)");
        await db.ExecuteAsync("INSERT dbo.mpesa_details(transaction_number, customer_name, amount, status, entry_date) VALUES('TSTDB' + LEFT(CONVERT(varchar(36),NEWID()),8), 'DASH', 10, 0, '2031-03-15')");

        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var view = await M12.Read<DashboardView>(await client.GetAsync($"/api/dashboard?year=2031&month=3&estateId={e}"));
        var keys = view.Attention.ToDictionary(x => x.Key);
        Assert.Equal(1, keys["zero-charges"].Count);
        Assert.Contains("AAA NO CHARGES ESTATE", keys["estate-no-charges"].Text);
        Assert.True(keys["mpesa-unmatched"].Count >= 1);
        Assert.True(view.Tiles.MpesaUnmatchedToday >= 1);
        var mustChange = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.Users WHERE MustChangePassword=1 AND IsProtectedAdministrator=0");
        Assert.Equal(mustChange, keys.TryGetValue("must-change-password", out var m) ? m.Count : 0);
        Assert.DoesNotContain(view.Attention, x => x.Count == 0);
        await db.ExecuteAsync("DELETE dbo.estate WHERE id=@bare", new { bare });
    }

    [InternalSqlFact]
    public async Task OnlyAdminsOpenTheDashboard()
    {
        var e = await M13.Estate(databases.TenantA);
        var (userHost, user) = await M12.SignIn(databases, Permissions.All);
        await using (userHost) using (user)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/dashboard")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/dashboard/estates/export")).StatusCode);
        }
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/dashboard")).StatusCode);
        var export = await client.GetAsync("/api/dashboard/estates/export?year=2031&month=3");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", export.Content.Headers.ContentType!.MediaType);
        using var zip = new ZipArchive(await export.Content.ReadAsStreamAsync());
        using var sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var xml = await sheet.ReadToEndAsync();
        await using var db = new SqlConnection(databases.TenantA);
        var name = await db.QuerySingleAsync<string>("SELECT estate FROM dbo.estate WHERE id=@e", new { e });
        Assert.Contains(name, xml);
        Assert.Contains("Collection rate", xml);
    }

    [InternalSqlFact]
    public async Task BadFiltersAreRefused()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/dashboard?year=2031&month=13")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/dashboard?year=2031&month=3&estateId=999999")).StatusCode);
    }
}
