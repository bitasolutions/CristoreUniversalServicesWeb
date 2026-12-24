using System.Net;
using System.Text;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

/// <summary>M22 test helpers: link secrets, posting payloads, reading the inbox.</summary>
internal static class M22
{
    public static async Task<string> SetLink(string tenant)
    {
        var secret = PaymentIntakeRules.NewSecret();
        await using var db = new SqlConnection(tenant);
        await db.ExecuteAsync("UPDATE dbo.company_details SET PaymentLinkHash = @hash", new { hash = PaymentIntakeRules.Hash(secret) });
        return secret;
    }

    public static async Task Clear(string tenant)
    {
        await using var db = new SqlConnection(tenant);
        await db.ExecuteAsync("""
            DELETE dbo.payment_inbox; DELETE dbo.mpesa_details WHERE transaction_number LIKE 'TST%'; DELETE dbo.mpesa_details_deleted WHERE transaction_number LIKE 'TST%'; UPDATE dbo.customer SET SystemAccountNo = NULL WHERE SystemAccountNo LIKE 'TSTQ%';
            DELETE dbo.automation_log WHERE kind IN ('intake','pull'); UPDATE dbo.company_details SET PaymentLinkHash = NULL;
            """);
    }

    public static string C2b(string id, string amount = "1500.00", string msisdn = "254712345678", string bill = "K12", string shortCode = "600100") => $$"""
        {"TransactionType":"Pay Bill","TransID":"{{id}}","TransTime":"20261224093015","TransAmount":"{{amount}}","BusinessShortCode":"{{shortCode}}",
         "BillRefNumber":"{{bill}}","MSISDN":"{{msisdn}}","FirstName":"JANE","MiddleName":"","LastName":"DOE"}
        """;

    public static Task<HttpResponseMessage> Post(HttpClient client, string path, string body) =>
        client.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json"));

    public static async Task<int> Inbox(string tenant, string? source = null)
    {
        await using var db = new SqlConnection(tenant);
        return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.payment_inbox WHERE @source IS NULL OR source = @source", new { source });
    }
}

// M22: per-company public links store payments in that company's inbox only.
[Collection("Internal tenant SQL")]
public sealed class PaymentIntakeEndpointTests(IsolatedTenantDatabases databases)
{
    private async Task<(TenantApiHost Host, HttpClient Client, string SecretA, string SecretB)> Start()
    {
        await M22.Clear(databases.TenantA); await M22.Clear(databases.TenantB);
        var a = await M22.SetLink(databases.TenantA); var b = await M22.SetLink(databases.TenantB);
        var host = new TenantApiHost(databases);
        return (host, host.Client(), a, b);
    }

    [InternalSqlFact]
    public async Task ConfirmStoresOnceInTheLinkedCompanyOnly()
    {
        var (host, client, a, _) = await Start();
        await using (host) using (client)
        {
            var path = $"/api/pay/tenant-a/{a}/c2b/confirm";
            var first = await M22.Post(client, path, M22.C2b("TST100001"));
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Contains("\"ResultCode\":0", await first.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, (await M22.Post(client, path, M22.C2b("TST100001"))).StatusCode);
            Assert.Equal(1, await M22.Inbox(databases.TenantA, "c2b"));
            Assert.Equal(0, await M22.Inbox(databases.TenantB));

            Assert.Equal(HttpStatusCode.OK, (await M22.Post(client, $"/api/pay/tenant-a/{a}/family/notify", M22.C2b("TST100002"))).StatusCode);
            Assert.Equal(1, await M22.Inbox(databases.TenantA, "family"));
        }
    }

    [InternalSqlFact]
    public async Task WrongCompanySecretOrUnknownCodeStoresNothing()
    {
        var (host, client, a, b) = await Start();
        await using (host) using (client)
        {
            foreach (var path in new[] { $"/api/pay/tenant-a/{b}/c2b/confirm", $"/api/pay/tenant-b/{a}/c2b/confirm", $"/api/pay/no-such/{a}/c2b/confirm",
                         $"/api/pay/tenant-a/{a}x/c2b/confirm", $"/api/pay/Bad Code!/{a}/c2b/confirm" })
            {
                var response = await M22.Post(client, path, M22.C2b("TST100003"));
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal("", await response.Content.ReadAsStringAsync());
            }
            await using (var db = new SqlConnection(databases.TenantB)) await db.ExecuteAsync("UPDATE dbo.company_details SET PaymentLinkHash = NULL");
            Assert.Equal(HttpStatusCode.NotFound, (await M22.Post(client, $"/api/pay/tenant-b/{b}/c2b/confirm", M22.C2b("TST100003"))).StatusCode);
            Assert.Equal(0, await M22.Inbox(databases.TenantA));
            Assert.Equal(0, await M22.Inbox(databases.TenantB));
        }
    }

    [InternalSqlFact]
    public async Task MalformedPaymentsAreRejectedAndValidateStoresNothing()
    {
        var (host, client, a, _) = await Start();
        await using (host) using (client)
        {
            var path = $"/api/pay/tenant-a/{a}/c2b/confirm";
            foreach (var body in new[] { "not json", """{"TransAmount":"10"}""", M22.C2b("TST100004", amount: "abc"), M22.C2b("TST100004", amount: "0") })
            {
                var response = await M22.Post(client, path, body);
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                Assert.Contains("\"ResultCode\":1", await response.Content.ReadAsStringAsync());
            }
            var validate = await M22.Post(client, $"/api/pay/tenant-a/{a}/c2b/validate", M22.C2b("TST100005"));
            Assert.Equal(HttpStatusCode.OK, validate.StatusCode);
            Assert.Contains("\"ResultCode\":0", await validate.Content.ReadAsStringAsync());
            Assert.Equal(0, await M22.Inbox(databases.TenantA));
        }
    }

    // Review fix I4: one company's junk traffic cannot use up another company's callback allowance.
    [InternalSqlFact]
    public async Task RateLimitIsPerCompany()
    {
        await M22.Clear(databases.TenantA); await M22.Clear(databases.TenantB);
        var b = await M22.SetLink(databases.TenantB);
        await using var host = new TenantApiHost(databases) { Settings = new Dictionary<string, string> { ["PaymentIntake:RatePerMinute"] = "3" } };
        using var client = host.Client();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++) statuses.Add((await M22.Post(client, "/api/pay/tenant-a/wrong-secret/c2b/confirm", M22.C2b("TST300001"))).StatusCode);
        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound, (HttpStatusCode)429], statuses);
        Assert.Equal(HttpStatusCode.OK, (await M22.Post(client, $"/api/pay/tenant-b/{b}/c2b/confirm", M22.C2b("TST300002"))).StatusCode);
    }

}
