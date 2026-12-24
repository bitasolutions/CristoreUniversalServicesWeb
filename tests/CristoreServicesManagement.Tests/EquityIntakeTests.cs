using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CristoreServicesManagement.Api.Payments;
using CristoreServicesManagement.Application;
using Dapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace CristoreServicesManagement.Tests;

// M22: Equity Bank logs in through the company link, then validates account numbers and posts payments with a Bearer token.
[Collection("Internal tenant SQL")]
public sealed class EquityIntakeTests(IsolatedTenantDatabases databases)
{
    private const string User = "equser";
    private const string Password = "S3cret-pass";

    private static string Notification(string reference, string bill = "K12") => $$"""
        {"billNumber":"{{bill}}","billAmount":"2500","CustomerRefNumber":"","bankreference":"{{reference}}","paymentMode":"EAZZYPAY",
         "transactionDate":"2026-12-24 10:15:00","phonenumber":"254712345678","debitaccount":"","debitcustname":"JOHN DOE","tranParticular":"","billerCode":"777001"}
        """;

    private static async Task SetEquity(string tenant)
    {
        await using var db = new SqlConnection(tenant);
        await db.ExecuteAsync("DELETE dbo.equity_api_auth; INSERT dbo.equity_api_auth(username, passwordhash, billercode) VALUES(@User, @hash, '777001')",
            new { User, hash = new PasswordHasher<EquityCredential>().HashPassword(new(User), Password) });
    }

    private sealed record Setup(TenantApiHost Host, HttpClient Client, string Base, string BaseB) : IAsyncDisposable
    {
        public async Task<HttpResponseMessage> Login(string password = Password, string? path = null) =>
            await M22.Post(Client, (path ?? Base) + "/equity/auth/login/v1", JsonSerializer.Serialize(new { username = User, password }));
        public async Task<string> Token(string? path = null) =>
            JsonDocument.Parse(await (await Login(path: path)).Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString()!;
        public Task<HttpResponseMessage> Call(string action, string body, string? token)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Base + "/equity/" + action) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return Client.SendAsync(request);
        }
        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }

    private async Task<Setup> Start()
    {
        await M22.Clear(databases.TenantA); await M22.Clear(databases.TenantB);
        var a = await M22.SetLink(databases.TenantA); var b = await M22.SetLink(databases.TenantB);
        await SetEquity(databases.TenantA); await SetEquity(databases.TenantB);
        var host = new TenantApiHost(databases);
        return new(host, host.Client(), $"/api/pay/tenant-a/{a}", $"/api/pay/tenant-b/{b}");
    }

    [InternalSqlFact]
    public async Task LoginNeedsTheRightPassword()
    {
        await using var s = await Start();
        Assert.Equal(HttpStatusCode.Unauthorized, (await s.Login("wrong")).StatusCode);
        var ok = await s.Login();
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = JsonDocument.Parse(await ok.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(43, body.GetProperty("token").GetString()!.Length);
        Assert.Equal("Bearer", body.GetProperty("tokenType").GetString());
        await using var db = new SqlConnection(databases.TenantA);
        Assert.NotEqual(Password, await db.ExecuteScalarAsync<string>("SELECT passwordhash FROM dbo.equity_api_auth"));
    }

    [InternalSqlFact]
    public async Task ValidationNamesTheCustomerButAcceptsUnknownNumbers()
    {
        await using var s = await Start();
        var account = await M13.Customer(databases.TenantA, await M13.Estate(databases.TenantA), 100);
        var number = "TSTQ" + Random.Shared.Next(100000, 999999);
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("UPDATE dbo.customer SET SystemAccountNo = @number, name = 'EQUITY PAYER' WHERE account = @account", new { number, account });
        var token = await s.Token();

        var known = await s.Call("validation", JsonSerializer.Serialize(new { billNumber = " " + number.ToLowerInvariant(), amount = "100" }), token);
        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        var k = JsonDocument.Parse(await known.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("EQUITY PAYER", k.GetProperty("customerName").GetString());
        Assert.Equal("OK", k.GetProperty("description").GetString());

        var unknown = JsonDocument.Parse(await (await s.Call("validation", """{"billNumber":"ZZZ9","amount":"100"}""", token)).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("", unknown.GetProperty("customerName").GetString());
        Assert.Equal("OK", unknown.GetProperty("description").GetString());
    }

    [InternalSqlFact]
    public async Task NotificationNeedsAValidTokenFromTheSameCompany()
    {
        await using var s = await Start();
        Assert.Equal(HttpStatusCode.Unauthorized, (await s.Call("notification", Notification("TSTEQ0001"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await s.Call("notification", Notification("TSTEQ0001"), "made-up-token")).StatusCode);
        var tokenB = await s.Token(s.BaseB);
        Assert.Equal(HttpStatusCode.Unauthorized, (await s.Call("notification", Notification("TSTEQ0001"), tokenB)).StatusCode);
        var token = await s.Token();
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("UPDATE dbo.equity_api_auth SET tokenexpiresutc = DATEADD(minute, -1, SYSUTCDATETIME())");
        Assert.Equal(HttpStatusCode.Unauthorized, (await s.Call("notification", Notification("TSTEQ0001"), token)).StatusCode);
        Assert.Equal(0, await M22.Inbox(databases.TenantA));
    }

    [InternalSqlFact]
    public async Task NotificationIsStoredOnceAndRecordedWithTheBillerCode()
    {
        await using var s = await Start();
        var token = await s.Token();
        var first = await s.Call("notification", Notification("TSTEQ0002"), token);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("\"ResponseMessage\":\"SUCCESS\"", await first.Content.ReadAsStringAsync());
        var again = await s.Call("notification", Notification("TSTEQ0002"), token);
        Assert.Contains("\"ResponseMessage\":\"DUPLICATE TRANSACTION\"", await again.Content.ReadAsStringAsync());
        var bad = await s.Call("notification", """{"billNumber":"K1","billAmount":"abc","bankreference":"TSTEQ0003"}""", token);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("\"ResponseMessage\":\"FAILED\"", await bad.Content.ReadAsStringAsync());
        Assert.Equal(1, await M22.Inbox(databases.TenantA, "equity"));

        await s.Host.Services.GetRequiredService<PaymentInboxQueue>().DrainTenant(databases.TenantAId, CancellationToken.None);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(("777001", "K12", 2500m), await db.QuerySingleAsync<(string, string, decimal)>(
            "SELECT Ho, BillRefNumber, amount FROM dbo.mpesa_details WHERE transaction_number = 'TSTEQ0002'"));
    }
}
