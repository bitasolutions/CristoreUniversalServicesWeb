using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M33: a first payment month before the registration month means next year (December + January → January next year), and customers
// registered less than 12 months ago are never flagged "No payment 12 months". The host clock sits in 2045 so no other test's years mix in.
[Collection("Internal tenant SQL")]
public sealed class FirstPaymentYearTests(IsolatedTenantDatabases databases)
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Instant { get; set; }
        public override DateTimeOffset GetUtcNow() => Instant;
    }

    private sealed record Setup(TenantApiHost Host, HttpClient Client, int Estate) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }

    private async Task<Setup> Start(DateTime today)
    {
        var host = new TenantApiHost(databases) { Clock = new Clock { Instant = new DateTimeOffset(today.AddHours(9), TimeSpan.Zero) } };
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return new(host, client, await M13.Estate(databases.TenantA));
    }

    private static string Phone() => "07" + Random.Shared.Next(0, 100_000_000).ToString("D8");

    private static CustomerInput Input(int estate, DateTime accountDate, string month, int? year = null) =>
        new("year test " + Guid.NewGuid().ToString("N")[..6], "YEAR TEST", Phone(), "", "Active", accountDate, "Cash", estate, "H1", "", 1, 300, null, 0,
            true, false, month, null, year);

    private async Task<List<(int Year, int Start, decimal Paid)>> Rows(string account)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return (await db.QueryAsync<(int, int, decimal)>("""
            SELECT [year], StartingMonth, january+february+march+april+may+june+july+august+september+october+november+december
            FROM dbo.balance WHERE account=@account ORDER BY [year]
            """, new { account })).ToList();
    }

    [InternalSqlFact]
    public async Task DecemberWithJanuaryDefaultsToNextYearRow()
    {
        await using var s = await Start(new DateTime(2045, 12, 15));
        var jan = await M12.Read<CustomerView>(await s.Client.PostAsJsonAsync("/api/customers", Input(s.Estate, new DateTime(2045, 12, 15), "January")), HttpStatusCode.Created);
        Assert.Equal([(2046, 1, 0m)], await Rows(jan.Account));

        // A month not before the registration month stays in this year, exactly as before (desktop prepaid months).
        var dec = await M12.Read<CustomerView>(await s.Client.PostAsJsonAsync("/api/customers", Input(s.Estate, new DateTime(2045, 12, 15), "December")), HttpStatusCode.Created);
        Assert.Equal([(2045, 1, 3300m)], await Rows(dec.Account));
    }

    [InternalSqlFact]
    public async Task ExplicitYearIsUsedAndOutOfRangeIs400()
    {
        await using var s = await Start(new DateTime(2045, 12, 15));
        var march = await M12.Read<CustomerView>(await s.Client.PostAsJsonAsync("/api/customers", Input(s.Estate, new DateTime(2045, 12, 10), "March", 2046)), HttpStatusCode.Created);
        Assert.Equal([(2046, 3, 0m)], await Rows(march.Account));
        var thisYear = await M12.Read<CustomerView>(await s.Client.PostAsJsonAsync("/api/customers", Input(s.Estate, new DateTime(2045, 12, 10), "January", 2045)), HttpStatusCode.Created);
        Assert.Equal([(2045, 1, 0m)], await Rows(thisYear.Account));
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Client.PostAsJsonAsync("/api/customers", Input(s.Estate, new DateTime(2045, 12, 10), "January", 2047))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Client.PostAsJsonAsync("/api/customers", Input(s.Estate, new DateTime(2045, 12, 10), "January", 2044))).StatusCode);
    }

    [InternalSqlFact]
    public async Task RecentCustomerIsNotFlagged()
    {
        await using var s = await Start(new DateTime(2046, 6, 15));
        var recent = await M13.Customer(databases.TenantA, s.Estate, 300, accountDate: new DateTime(2045, 9, 1));
        var old = await M13.Customer(databases.TenantA, s.Estate, 300, accountDate: new DateTime(2044, 1, 1));
        await M13.Row(databases.TenantA, recent, 2046, 300, bf: 0, received: 0);
        await M13.Row(databases.TenantA, old, 2046, 300, bf: 0, received: 0);
        var lines = (await M12.Read<BillingPreview>(await s.Client.GetAsync($"/api/billing/preview?year=2047&estateId={s.Estate}&take=100"))).Items.ToDictionary(l => l.Account);
        Assert.DoesNotContain("No payment 12 months", lines[recent].Flags);
        Assert.Contains("No payment 12 months", lines[old].Flags);
    }
}
