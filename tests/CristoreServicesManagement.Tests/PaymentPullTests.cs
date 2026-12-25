using System.Net;
using System.Text;
using System.Text.Json;
using CristoreServicesManagement.Api.Payments;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace CristoreServicesManagement.Tests;

// M22: scheduled pull asks Safaricom for the last hour of payments and feeds them into the same inbox.
[Collection("Internal tenant SQL")]
public sealed class PaymentPullTests(IsolatedTenantDatabases databases)
{
    internal sealed class Safaricom : HttpMessageHandler
    {
        public List<(string Path, string? Auth, string Body)> Calls { get; } = [];
        public HttpStatusCode QueryStatus { get; set; } = HttpStatusCode.OK;
        public bool Unreachable { get; set; }
        public string ResponseCode { get; set; } = "0";
        public string Items { get; set; } = """
            [{"transactionId":"TSTPL0001","trxDate":"2026-12-24T09:00:00","msisdn":"254712345678","sender":"MPESA","transactiontype":"c2b-pay-bill-debit","billreference":"K7","amount":"700","organizationname":"X"},
             {"transactionId":"TSTPL0002","trxDate":"2026-12-24T09:05:00","msisdn":"2547****111","sender":"MPESA","transactiontype":"c2b-buy-goods-debit","billreference":"","amount":"80","organizationname":"X"}]
            """;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Unreachable) throw new HttpRequestException("Synthetic network failure");
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            lock (Calls) Calls.Add((request.RequestUri!.PathAndQuery, request.Headers.Authorization?.ToString(), body));
            if (request.RequestUri.AbsolutePath.EndsWith("/oauth/v1/generate", StringComparison.Ordinal))
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"synthetic-token","expires_in":"3599"}""") };
            if (QueryStatus != HttpStatusCode.OK) return new(QueryStatus) { Content = new StringContent("{}") };
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"ResponseRefID":"R1","ResponseCode":"{{ResponseCode}}","ResponseMessage":"{{(ResponseCode == "0" ? "Success" : "Shortcode not enabled")}}","Response":[{{Items}}]}""", Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed record Setup(TenantApiHost Host, Safaricom Gateway) : IAsyncDisposable
    {
        public Task<int> Run(Guid tenant) => Host.Services.GetRequiredService<PaymentPull>().RunTenant(tenant, CancellationToken.None);
        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }

    private async Task<Setup> Start(bool pull = true, string? shortcode = "600100")
    {
        await M22.Clear(databases.TenantA); await M22.Clear(databases.TenantB);
        var protector = new DesktopSecretProtector(TenantApiHost.SyntheticCipherKey, TenantApiHost.SyntheticCipherIv);
        await using (var c = new SqlConnection(databases.TenantA))
            await c.ExecuteAsync("""
                DELETE dbo.tblMpesaApiAuth;
                INSERT dbo.tblMpesaApiAuth([Key], Secret, Shortcode, HoCode, PullEnabled) VALUES(@key, @secret, @shortcode, '500999', @pull);
                """, new { key = protector.Protect("synthetic-consumer-key"), secret = protector.Protect("synthetic-consumer-secret"), shortcode, pull });
        var gateway = new Safaricom();
        var host = new TenantApiHost(databases) { MpesaGateway = gateway };
        host.Client().Dispose();
        return new(host, gateway);
    }

    private async Task<List<(string Status, string Message)>> PullLog()
    {
        await using var db = new SqlConnection(databases.TenantA);
        return (await db.QueryAsync<(string, string)>("SELECT status, message FROM dbo.automation_log WHERE kind = 'pull' ORDER BY id")).ToList();
    }

    [InternalSqlFact]
    public async Task PullOffCallsNothing()
    {
        await using var s = await Start(pull: false);
        Assert.Equal(0, await s.Run(databases.TenantAId));
        Assert.Empty(s.Gateway.Calls);
        Assert.Empty(await PullLog());
    }

    [InternalSqlFact]
    public async Task PulledPaymentsGoToTheInboxOnce()
    {
        await using var s = await Start();
        Assert.Equal(2, await s.Run(databases.TenantAId));
        Assert.Equal(2, await M22.Inbox(databases.TenantA, "pull"));
        Assert.Equal(0, await M22.Inbox(databases.TenantB));

        var auth = s.Gateway.Calls[0];
        Assert.Equal("/oauth/v1/generate?grant_type=client_credentials", auth.Path);
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("synthetic-consumer-key:synthetic-consumer-secret")), auth.Auth);
        var query = s.Gateway.Calls[1];
        Assert.Equal("/pulltransactions/v1/query", query.Path);
        Assert.Equal("Bearer synthetic-token", query.Auth);
        var body = JsonDocument.Parse(query.Body).RootElement;
        Assert.Equal("600100", body.GetProperty("ShortCode").GetString());
        Assert.Equal("0", body.GetProperty("OffSetValue").GetString());
        var start = DateTime.Parse(body.GetProperty("StartDate").GetString()!);
        var end = DateTime.Parse(body.GetProperty("EndDate").GetString()!);
        Assert.Equal(TimeSpan.FromMinutes(60), end - start);

        Assert.Equal(0, await s.Run(databases.TenantAId));
        Assert.Equal(["2 new of 2", "0 new of 2"], (await PullLog()).Select(l => l.Message));

        await s.Host.Services.GetRequiredService<PaymentInboxQueue>().DrainTenant(databases.TenantAId, CancellationToken.None);
        await using var db = new SqlConnection(databases.TenantA);
        var rows = (await db.QueryAsync<(string, string?, string?, decimal)>(
            "SELECT transaction_number, tel, BillRefNumber, amount FROM dbo.mpesa_details WHERE transaction_number LIKE 'TSTPL%' ORDER BY 1")).ToList();
        Assert.Equal([("TSTPL0001", "0712345678", "K7", 700m), ("TSTPL0002", null, null, 80m)], rows);
    }

    [InternalSqlFact]
    public async Task ShortcodeFallsBackToHoCode()
    {
        await using var s = await Start(shortcode: null);
        await s.Run(databases.TenantAId);
        Assert.Equal("500999", JsonDocument.Parse(s.Gateway.Calls[1].Body).RootElement.GetProperty("ShortCode").GetString());
    }

    [InternalSqlFact]
    public async Task SafaricomErrorsAreLoggedNotThrown()
    {
        await using var s = await Start();
        s.Gateway.QueryStatus = HttpStatusCode.InternalServerError;
        Assert.Equal(0, await s.Run(databases.TenantAId));
        s.Gateway.Unreachable = true;
        Assert.Equal(0, await s.Run(databases.TenantAId));
        var log = await PullLog();
        Assert.Equal(["failed", "failed"], log.Select(l => l.Status));
        Assert.DoesNotContain(log, l => l.Message.Contains("synthetic-consumer", StringComparison.Ordinal));
        Assert.Equal(0, await M22.Inbox(databases.TenantA));
    }

    // Review fix: a refusal from Safaricom is logged as failed with its reason, not "0 new of 0".
    [InternalSqlFact]
    public async Task SafaricomRefusalIsLoggedWithItsReason()
    {
        await using var s = await Start();
        s.Gateway.ResponseCode = "1";
        Assert.Equal(0, await s.Run(databases.TenantAId));
        var line = Assert.Single(await PullLog());
        Assert.Equal("failed", line.Status);
        Assert.Contains("Shortcode not enabled", line.Message);
    }

    // Review fix: pull switched on without an API key or secret says so in the log.
    [InternalSqlFact]
    public async Task PullWithoutKeyIsLogged()
    {
        await using var s = await Start();
        await using (var c = new SqlConnection(databases.TenantA)) await c.ExecuteAsync("UPDATE dbo.tblMpesaApiAuth SET [Key] = NULL");
        Assert.Equal(0, await s.Run(databases.TenantAId));
        Assert.Empty(s.Gateway.Calls);
        var line = Assert.Single(await PullLog());
        Assert.Equal(("failed", "Enter the M-Pesa API key and secret first."), (line.Status, line.Message));
    }

}
