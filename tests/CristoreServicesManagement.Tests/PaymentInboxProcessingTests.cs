using System.Net;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using CristoreServicesManagement.Api.Payments;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace CristoreServicesManagement.Tests;

// M22: the inbox becomes mpesa_details rows exactly once; failures retry and end as "failed", never lost.
[Collection("Internal tenant SQL")]
public sealed class PaymentInboxProcessingTests(IsolatedTenantDatabases databases)
{
    private sealed record Row(string Transaction_number, string? Customer_name, decimal Amount, string? Transaction_date, string? Transaction_time,
        string? Tel, int? Status, string? Ho, bool FromApi, string? BillRefNumber, string? Username);

    private sealed record Setup(TenantApiHost Host, HttpClient Client, string Secret, IsolatedTenantDatabases Db) : IAsyncDisposable
    {
        public Task<HttpResponseMessage> Post(string path, string body) => M22.Post(Client, $"/api/pay/tenant-a/{Secret}/{path}", body);
        public Task<int> Drain() => Host.Services.GetRequiredService<PaymentInboxQueue>().DrainTenant(Db.TenantAId, CancellationToken.None);
        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private async Task<Setup> Start(TimeProvider? clock = null)
    {
        await M22.Clear(databases.TenantA); await M22.Clear(databases.TenantB);
        var secret = await M22.SetLink(databases.TenantA);
        var host = new TenantApiHost(databases) { Clock = clock };
        return new(host, host.Client(), secret, databases);
    }

    private async Task<List<Row>> Payments(string tenant)
    {
        await using var db = new SqlConnection(tenant);
        return (await db.QueryAsync<Row>("""
            SELECT transaction_number, customer_name, amount, transaction_date, transaction_time, tel, status, Ho, FromApi, BillRefNumber, username
            FROM dbo.mpesa_details WHERE transaction_number LIKE 'TST%' ORDER BY transaction_number
            """)).ToList();
    }

    private async Task<List<(string Status, string? Reference, string Message)>> Log()
    {
        await using var db = new SqlConnection(databases.TenantA);
        return (await db.QueryAsync<(string, string?, string)>("SELECT status, reference, message FROM dbo.automation_log WHERE kind = 'intake' ORDER BY id")).ToList();
    }

    private async Task<(string Status, int Attempts)> InboxRow(string source, string id)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return await db.QuerySingleAsync<(string, int)>("SELECT status, attempts FROM dbo.payment_inbox WHERE source = @source AND transactionid = @id", new { source, id });
    }

    [InternalSqlFact]
    public async Task ReceivedPaymentBecomesOneApiRow()
    {
        await using var s = await Start();
        Assert.Equal(HttpStatusCode.OK, (await s.Post("c2b/confirm", M22.C2b("TST200001"))).StatusCode);
        Assert.Equal(1, await s.Drain());
        var row = Assert.Single(await Payments(databases.TenantA));
        Assert.Equal(new Row("TST200001", "JANE DOE", 1500m, "2026-12-24", "09:30:15", "0712345678", 0, "600100", true, "K12", "api"), row);
        Assert.Equal(("done", "TST200001"), (Log().Result[0].Status, Log().Result[0].Reference));
        Assert.Equal(("done", 0), await InboxRow("c2b", "TST200001"));
        Assert.Empty(await Payments(databases.TenantB));
        Assert.Equal(0, await s.Drain());
    }

    [InternalSqlFact]
    public async Task SameCodeFromPullOrSmsIsRecordedOnce()
    {
        await using var s = await Start();
        await s.Post("c2b/confirm", M22.C2b("TST200002"));
        await s.Post("family/notify", M22.C2b("TST200002"));
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("INSERT dbo.mpesa_details(transaction_number, customer_name, amount, status) VALUES('TST200003', 'SMS COPY', 50, 0)");
        await s.Post("c2b/confirm", M22.C2b("TST200003"));
        Assert.Equal(3, await s.Drain());

        Assert.Equal(["TST200002", "TST200003"], (await Payments(databases.TenantA)).Select(p => p.Transaction_number));
        Assert.Equal("SMS COPY", (await Payments(databases.TenantA))[1].Customer_name);
        Assert.Equal(("duplicate", 0), await InboxRow("family", "TST200002"));
        Assert.Equal(("duplicate", 0), await InboxRow("c2b", "TST200003"));
        var log = await Log();
        Assert.Equal(1, log.Count(l => l.Status == "done"));
        Assert.Equal(2, log.Count(l => l.Status == "skipped" && l.Message == "Already recorded"));
    }

    [InternalSqlFact]
    public async Task MaskedNumberIsStoredAsNoNumber()
    {
        await using var s = await Start();
        await s.Post("c2b/confirm", M22.C2b("TST200004", msisdn: "2547****678"));
        await s.Drain();
        Assert.Null(Assert.Single(await Payments(databases.TenantA)).Tel);
    }

    [InternalSqlFact]
    public async Task UnprocessablePaymentRetriesThenFails()
    {
        var clock = new Clock();
        await using var s = await Start(clock);
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("INSERT dbo.payment_inbox(source, transactionid, payload, receivedutc) VALUES('c2b', 'TST200005', 'garbage', SYSUTCDATETIME())");
        await s.Drain();
        Assert.Equal(("pending", 1), await InboxRow("c2b", "TST200005"));
        Assert.Empty(await Log());
        // Review fix I3: a failed attempt waits 1, 5, 15 then 60 minutes, so a short outage cannot use up all five attempts.
        Assert.Equal(0, await s.Drain());
        Assert.Equal(("pending", 1), await InboxRow("c2b", "TST200005"));
        foreach (var (minutes, expected) in new[] { (1, 2), (5, 3), (15, 4) })
        {
            clock.Now = clock.Now.AddMinutes(minutes).AddSeconds(1);
            await s.Drain(); await s.Drain();
            Assert.Equal(("pending", expected), await InboxRow("c2b", "TST200005"));
        }
        clock.Now = clock.Now.AddMinutes(60).AddSeconds(1);
        await s.Drain();
        Assert.Equal(("failed", 5), await InboxRow("c2b", "TST200005"));
        var failed = Assert.Single(await Log());
        Assert.Equal(("failed", "TST200005"), (failed.Status, failed.Reference));
        Assert.Equal(0, await s.Drain());
        Assert.Empty(await Payments(databases.TenantA));
    }

    [InternalSqlFact]
    public async Task ApiPaymentsShowSourceAndAccountTyped()
    {
        await using (var s = await Start())
        {
            await s.Post("c2b/confirm", M22.C2b("TST200006", bill: "U44"));
            await s.Drain();
        }
        var today = BusinessTime.Today(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd");
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("INSERT dbo.mpesa_details(transaction_number, customer_name, amount, status, entry_date) VALUES('TST200007', 'SMS COPY', 50, 0, @today)", new { today });
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            var page = await M12.Read<MpesaPaymentPage>(await client.GetAsync($"/api/mpesa/payments?from={today}&to={today}&search=TST20000"));
            var api = Assert.Single(page.Items, p => p.TransactionNumber == "TST200006");
            Assert.True(api.FromApi);
            Assert.Equal("U44", api.BillRef);
            var sms = Assert.Single(page.Items, p => p.TransactionNumber == "TST200007");
            Assert.False(sms.FromApi);
            Assert.Null(sms.BillRef);
        }
    }

    // Review fix I1: a payment the user deleted is not brought back by pull or a repeat callback.
    [InternalSqlFact]
    public async Task DeletedPaymentIsNotRecordedAgain()
    {
        await using var s = await Start();
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("INSERT dbo.mpesa_details_deleted(transaction_number) VALUES('TST200008')");
        await s.Post("c2b/confirm", M22.C2b("TST200008"));
        Assert.Equal(1, await s.Drain());
        Assert.Empty(await Payments(databases.TenantA));
        Assert.Equal(("duplicate", 0), await InboxRow("c2b", "TST200008"));
        var line = Assert.Single(await Log());
        Assert.Equal(("skipped", "Deleted earlier"), (line.Status, line.Message));
    }

}
