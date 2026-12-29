using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

[Collection("Internal tenant SQL")]
public sealed class CurrentYearPaymentTests(IsolatedTenantDatabases databases)
{
    private sealed class Clock(DateTimeOffset instant) : TimeProvider
    {
        public DateTimeOffset Instant { get; set; } = instant;
        public override DateTimeOffset GetUtcNow() => Instant;
    }

    private static Clock AugustClock() => new(new DateTimeOffset(2026, 8, 29, 12, 0, 0, TimeSpan.Zero));
    private async Task<(TenantApiHost Host, HttpClient Client)> Login(Clock clock, IsolatedTenantDatabases? targets = null)
    {
        var host = new TenantApiHost(targets ?? databases) { Clock = clock };
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client);
    }

    private async Task<(string Account, Dictionary<int, int> Rows)> Customer(params int[] years)
    {
        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 300);
        var rows = new Dictionary<int, int>();
        foreach (var year in years) rows[year] = await M13.Row(databases.TenantA, account, year, 300, 1000, 0);
        return (account, rows);
    }

    private static Task<HttpResponseMessage> Pay(HttpClient client, string account, int year, string date) =>
        client.PostAsJsonAsync("/api/billing/payments", new { account, year, month = 8, date, amount = 300, mode = "Cash" });

    [InternalSqlFact]
    public async Task ReceivingRejectsOtherBillingYearsAndOtherPaymentDateYearsWithoutWrites()
    {
        var (account, _) = await Customer(2025, 2026);
        var (host, client) = await Login(AugustClock()); await using var _h = host; using var _c = client;
        foreach (var (year, date) in new[] { (2025, "2026-08-29"), (2027, "2026-08-29"), (2026, "2025-12-31") })
            Assert.Equal(HttpStatusCode.BadRequest, (await Pay(client, account, year, date)).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.regular_payment WHERE account=@account", new { account }));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.paidtoday WHERE customer=@account", new { account }));
        var payment = await M12.Read<RegularPaymentView>(await Pay(client, account, 2026, "2026-08-29"), HttpStatusCode.Created);
        Assert.Equal(2026, payment.Year);
    }

    [InternalSqlFact]
    public async Task MatchingRejectsOtherBillingYearsAndPaymentDatesWithoutConsumingReceipt()
    {
        var (account, _) = await Customer(2025, 2026);
        var code = "Y" + Guid.NewGuid().ToString("N")[..12];
        await using var db = new SqlConnection(databases.TenantA);
        var id = await db.ExecuteScalarAsync<int>("INSERT dbo.mpesa_details(transaction_number,entry_date,amount,status) OUTPUT inserted.idvouchermpesa VALUES(@code,'20260829',300,0)", new { code });
        var (host, client) = await Login(AugustClock()); await using var _h = host; using var _c = client;
        foreach (var (year, date) in new[] { (2025, new DateTime(2026, 8, 29)), (2027, new DateTime(2026, 8, 29)), (2026, new DateTime(2025, 12, 31)) })
        {
            var response = await client.PostAsJsonAsync($"/api/mpesa/payments/{id}/match", new MpesaMatchInput(account, year, 8, date, code, 300, 0));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT status FROM dbo.mpesa_details WHERE idvouchermpesa=@id", new { id }));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.mpesa_billing_payment WHERE mpesaid=@id", new { id }));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.regular_payment WHERE account=@account", new { account }));
    }

    [InternalSqlFact]
    public async Task AnnualGenerationCarriesOlderDebtAndAnOlderReceiptCreditsTheCurrentYearOnly()
    {
        // Own fixture: generation affects all active regular customers, so keep this carry-forward proof independent.
        await using var targets = new IsolatedTenantDatabases(); await targets.InitializeAsync();
        var estate = await M13.Estate(targets.TenantA);
        var account = await M13.Customer(targets.TenantA, estate, 300);
        await M13.Row(targets.TenantA, account, 2024, 300, bf: 500, received: 1000);
        var clock = AugustClock(); clock.Instant = new(2025, 8, 29, 12, 0, 0, TimeSpan.Zero);
        var (host, client) = await Login(clock, targets); await using var _h = host; using var _c = client;
        await M12.Read<BillingRunView>(await client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(2025)), HttpStatusCode.Created);
        await using var db = new SqlConnection(targets.TenantA);
        Assert.Equal(3100m, await db.ExecuteScalarAsync<decimal>("SELECT bf FROM dbo.balance WHERE account=@account AND [year]=2025", new { account })); // 3600 + inherited 500 - 1000
        await db.ExecuteAsync("UPDATE dbo.balance SET january=600 WHERE account=@account AND [year]=2025", new { account }); // synthetic historical payment
        clock.Instant = new(2026, 8, 29, 12, 0, 0, TimeSpan.Zero);
        await host.Login(client, await host.Seed("admin")); await TestHost.Csrf(client);
        await M12.Read<BillingRunView>(await client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(2026)), HttpStatusCode.Created);
        Assert.Equal(6100m, await db.ExecuteScalarAsync<decimal>("SELECT bf FROM dbo.balance WHERE account=@account AND [year]=2026", new { account })); // 3600 + 3100 - 600
        var code = "Y" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var id = await db.ExecuteScalarAsync<int>("INSERT dbo.mpesa_details(transaction_number,entry_date,amount,status) OUTPUT inserted.idvouchermpesa VALUES(@code,'20251230',300,0)", new { code });
        var payment = await M12.Read<RegularPaymentView>(await client.PostAsJsonAsync($"/api/mpesa/payments/{id}/match",
            new MpesaMatchInput(account, 2026, 8, new DateTime(2026, 8, 29), code, 300, 0)), HttpStatusCode.Created);
        Assert.Equal((2026, 8, 300m), (payment.Year, payment.Month, payment.Amount));
        var monthly = await M12.Read<BillingMonthlyPage>(await client.GetAsync($"/api/billing/monthly?year=2026&search={account}"));
        Assert.Equal(8200m, monthly.Items.Single().Balance); // inherited 6100 + eight months x 300 - 300
        Assert.Equal((1000m, 600m, 300m), await db.QuerySingleAsync<(decimal, decimal, decimal)>("""
            SELECT (SELECT january FROM dbo.balance WHERE account=@account AND [year]=2024),
                (SELECT january FROM dbo.balance WHERE account=@account AND [year]=2025),
                (SELECT august FROM dbo.balance WHERE account=@account AND [year]=2026)
            """, new { account }));
        Assert.Equal(new DateTime(2025, 12, 30), await db.ExecuteScalarAsync<DateTime>("SELECT entry_date FROM dbo.mpesa_details WHERE idvouchermpesa=@id", new { id }));
    }

    [InternalSqlFact]
    public async Task MonthEditsRejectOtherRowYearsAndOtherPaymentDateYears()
    {
        var (account, rows) = await Customer(2025, 2026, 2027);
        var (host, client) = await Login(AugustClock()); await using var _h = host; using var _c = client;
        foreach (var (year, date) in new[] { (2025, new DateTime(2026, 8, 29)), (2027, new DateTime(2026, 8, 29)), (2026, new DateTime(2025, 12, 31)) })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/billing/monthly/{rows[year]}/months/8",
                new RegularMonthEditInput(0, 300, date, "Cash", null, null, "Test correction"))).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.regular_month_edit WHERE account=@account", new { account }));
        Assert.Equal(0m, await db.ExecuteScalarAsync<decimal>("SELECT SUM(august) FROM dbo.balance WHERE account=@account", new { account }));
    }

    [InternalSqlFact]
    public async Task OpenMonthsOnlyOffersTheCurrentYearAndNeverFallsBack()
    {
        var (account, _) = await Customer(2025, 2026);
        var (missing, _) = await Customer(2025);
        var (host, client) = await Login(AugustClock()); await using var _h = host; using var _c = client;
        var years = await M12.Read<List<RegularOpenMonths>>(await client.GetAsync($"/api/billing/customers/{account}/months"));
        Assert.Equal([2026], years.Select(y => y.Year));
        Assert.Empty(await M12.Read<List<RegularOpenMonths>>(await client.GetAsync($"/api/billing/customers/{missing}/months")));
    }

    // Owner 29 Dec 2026: once a later year's list exists for the customer, monthly payments go only to that latest year.
    [InternalSqlFact]
    public async Task OnceNextYearIsGeneratedPaymentsGoOnlyToThatYear()
    {
        var (account, _) = await Customer(2026, 2027);
        var (host, client) = await Login(AugustClock()); await using var _h = host; using var _c = client;
        var years = await M12.Read<List<RegularOpenMonths>>(await client.GetAsync($"/api/billing/customers/{account}/months"));
        Assert.Equal([2027], years.Select(y => y.Year));
        var refused = await Pay(client, account, 2026, "2026-08-29");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("2027", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await Pay(client, account, 2027, "2025-12-31")).StatusCode); // the date stays in today's year
        var payment = await M12.Read<RegularPaymentView>(await Pay(client, account, 2027, "2026-08-29"), HttpStatusCode.Created);
        Assert.Equal(2027, payment.Year);
        var reversed = await client.PostAsJsonAsync($"/api/billing/payments/{payment.Id}/reverse", new RegularPaymentReverseInput("Wrong month"));
        Assert.True(reversed.IsSuccessStatusCode, await reversed.Content.ReadAsStringAsync());
    }

    [InternalSqlFact]
    public async Task OnceNextYearIsGeneratedMatchingGoesOnlyToThatYear()
    {
        var (account, _) = await Customer(2026, 2027);
        var code = "Y" + Guid.NewGuid().ToString("N")[..12];
        await using var db = new SqlConnection(databases.TenantA);
        var id = await db.ExecuteScalarAsync<int>("INSERT dbo.mpesa_details(transaction_number,entry_date,amount,status) OUTPUT inserted.idvouchermpesa VALUES(@code,'20260829',300,0)", new { code });
        var (host, client) = await Login(AugustClock()); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/mpesa/payments/{id}/match",
            new MpesaMatchInput(account, 2026, 8, new DateTime(2026, 8, 29), code, 300, 0))).StatusCode);
        var payment = await M12.Read<RegularPaymentView>(await client.PostAsJsonAsync($"/api/mpesa/payments/{id}/match",
            new MpesaMatchInput(account, 2027, 1, new DateTime(2026, 8, 29), code, 300, 0)), HttpStatusCode.Created);
        Assert.Equal((2027, 1), (payment.Year, payment.Month));
    }

    [InternalSqlFact]
    public async Task CurrentYearRollsAtNairobiMidnightAndRejectsAStalePreviousYearRequest()
    {
        var clock = new Clock(new DateTimeOffset(2026, 12, 31, 20, 59, 0, TimeSpan.Zero));
        var (account, _) = await Customer(2026);
        var (host, client) = await Login(clock); await using var _h = host; using var _c = client;
        var before = await M12.Read<List<RegularOpenMonths>>(await client.GetAsync($"/api/billing/customers/{account}/months"));
        Assert.Equal([2026], before.Select(y => y.Year));
        await M13.Row(databases.TenantA, account, 2027, 300, 0, 0);
        clock.Instant = new DateTimeOffset(2026, 12, 31, 21, 1, 0, TimeSpan.Zero); // 1 January 2027 in Nairobi, still 2026 in UTC.
        var after = await M12.Read<List<RegularOpenMonths>>(await client.GetAsync($"/api/billing/customers/{account}/months"));
        Assert.Equal([2027], after.Select(y => y.Year));
        Assert.Equal(HttpStatusCode.BadRequest, (await Pay(client, account, 2026, "2026-12-31")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Pay(client, account, 2027, "2027-01-01")).StatusCode);
    }
}
