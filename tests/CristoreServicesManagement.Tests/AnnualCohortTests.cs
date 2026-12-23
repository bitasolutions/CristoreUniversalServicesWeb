using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

[Collection("Internal tenant SQL")]
public sealed class AnnualCohortTests : IAsyncLifetime
{
    private readonly IsolatedTenantDatabases databases = new();
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Instant { get; set; } = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Instant;
    }
    public Task InitializeAsync() => databases.InitializeAsync();
    public Task DisposeAsync() => databases.DisposeAsync();

    private async Task<(TenantApiHost Host, HttpClient Client)> Login(Clock? clock = null)
    {
        var host = new TenantApiHost(databases) { Clock = clock ?? new Clock() };
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client);
    }
    private async Task<string> Customer(int estate, int? previousYear, string status = "Active")
    {
        var account = await M13.Customer(databases.TenantA, estate, 300, status: status);
        if (previousYear is { } year) await M13.Row(databases.TenantA, account, year, 300, bf: 1000, received: 600);
        return account;
    }

    [InternalSqlFact]
    public async Task NewAnnualListUsesOnlyPreviousYearMembersStillActiveNow()
    {
        var estate = await M13.Estate(databases.TenantA);
        var active = await Customer(estate, 2026);
        var inactive = await Customer(estate, 2026, "Inactive");
        var gap = await Customer(estate, 2025);
        var absent = await Customer(estate, null);
        var (host, client) = await Login(); await using var _h = host; using var _c = client;
        var preview = await M12.Read<BillingPreview>(await client.GetAsync("/api/billing/preview?year=2027"));
        Assert.Equal(active, Assert.Single(preview.Items).Account);
        Assert.Equal(4000m, preview.Items.Single().NewBf);
        await M12.Read<BillingRunView>(await client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(2027)), HttpStatusCode.Created);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal([active], await db.QueryAsync<string>("SELECT account FROM dbo.balance WHERE [year]=2027"));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE [year]=2027 AND account IN @excluded", new { excluded = new[] { inactive, gap, absent } }));
        Assert.Equal(1000m, await db.ExecuteScalarAsync<decimal>("SELECT bf FROM dbo.balance WHERE [year]=2025 AND account=@gap", new { gap }));
    }

    [InternalSqlFact]
    public async Task HistoricalAnnualViewsKeepStoredMembersAfterCustomerDisablement()
    {
        var estate = await M13.Estate(databases.TenantA);
        var account = await Customer(estate, 2025);
        var (host, client) = await Login(); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("UPDATE dbo.customer SET status='Inactive' WHERE account=@account", new { account });
        var page = await M12.Read<BillingMonthlyPage>(await client.GetAsync("/api/billing/monthly?year=2025"));
        Assert.Equal(account, Assert.Single(page.Items).Account);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE [year]=2025"));
    }

    [InternalSqlFact]
    public async Task PriorYearsRejectGenerationOpeningChargesAndReversalWithoutChangingHistory()
    {
        var estate = await M13.Estate(databases.TenantA);
        var account = await Customer(estate, 2025);
        var clock = new Clock { Instant = new(2025, 8, 29, 9, 0, 0, TimeSpan.Zero) };
        var (host, client) = await Login(clock); await using var _h = host; using var _c = client;
        var payment = await M12.Read<RegularPaymentView>(await RegularPaymentTests.Pay(client, account, 300, new DateTime(2025, 8, 29), "Cash"), HttpStatusCode.Created);
        await using var db = new SqlConnection(databases.TenantA);
        var id = await db.ExecuteScalarAsync<int>("SELECT idbalance FROM dbo.balance WHERE account=@account AND [year]=2025", new { account });
        var row = await M12.Read<BalanceRowView>(await client.GetAsync($"/api/opening-balances/{id}"));
        var original = new BalanceSnapshot(row.Charges, row.Bf, row.OpeningBalance, row.CBalance, row.Paid);
        clock.Instant = new(2026, 8, 29, 9, 0, 0, TimeSpan.Zero);
        await host.Login(client, await host.Seed("admin")); await TestHost.Csrf(client);
        var counts = await db.QuerySingleAsync<(int, int, int)>("SELECT (SELECT COUNT(*) FROM dbo.customer_statement),(SELECT COUNT(*) FROM dbo.money_movement),(SELECT COUNT(*) FROM app.AuditEvents)");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(2025))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/opening-balances/{id}/opening", new OpeningBalanceChange(original, 2000, 1200, 300, "Test correction"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/opening-balances/{id}/charges", new BalanceChargesChange(original, 400, "Test rate change"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/billing/payments/{payment.Id}/reverse", new RegularPaymentReverseInput("Test reversal"))).StatusCode);
        Assert.Equal(row, await M12.Read<BalanceRowView>(await client.GetAsync($"/api/opening-balances/{id}")));
        Assert.Equal(counts, await db.QuerySingleAsync<(int, int, int)>("SELECT (SELECT COUNT(*) FROM dbo.customer_statement),(SELECT COUNT(*) FROM dbo.money_movement),(SELECT COUNT(*) FROM app.AuditEvents)"));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.regular_payment_reversal WHERE paymentid=@Id", payment));
    }
}
