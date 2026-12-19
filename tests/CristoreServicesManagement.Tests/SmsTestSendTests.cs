using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// Desktop SmsSettings "Test SMS" port: desktop JSON to the tenant's SMS API through a stub gateway (no live call), success only on code 200.
[Collection("Internal tenant SQL")]
public sealed class SmsTestSendTests(IsolatedTenantDatabases databases)
{
    private sealed class StubGateway : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Body { get; set; } = """{"responses":[{"response-code":200,"response-description":"Success","mobile":"254712345678"}]}""";
        public List<(Uri Url, string Json)> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.RequestUri!, await request.Content!.ReadAsStringAsync(ct)));
            return new HttpResponseMessage(Status) { Content = new StringContent(Body) };
        }
    }

    [InternalSqlFact]
    public async Task TestSmsPostsDesktopPayloadAndReportsTheGatewayAnswer()
    {
        var gateway = new StubGateway();
        await using var host = new TenantApiHost(databases) { SmsGateway = gateway };
        var admin = await host.Seed("admin");
        using var client = host.Client(); await host.Login(client, admin); await TestHost.Csrf(client);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("DELETE dbo.tblsmssettings");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/settings/sms/test", new SmsTestRequest("0712345678"))).StatusCode); // nothing saved yet
        var input = new SmsTestRequest(null);
        await client.PutAsJsonAsync("/api/settings/sms", new SmsSettingsUpdate(null,
            new SmsSettingsInput("", null, null, "https://SMS.Example.test/Api/Send", "synthetic-sms-api-key", "SENDER", "1234", 0, 0, "")));

        var response = await client.PostAsJsonAsync("/api/settings/sms/test", new SmsTestRequest("0712 345 678"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<SmsTestResult>())!;
        Assert.Equal((true, "254712345678", "Success"), (result.Sent, result.Mobile, result.Description));
        var (url, json) = Assert.Single(gateway.Requests);
        Assert.Equal("https://sms.example.test/api/send/", url.ToString()); // desktop lower-cases and adds the trailing slash
        var sent = JsonDocument.Parse(json).RootElement;
        Assert.Equal(("synthetic-sms-api-key", "1234", "This is Test Message", "SENDER", "254712345678"),
            (sent.GetProperty("apikey").GetString(), sent.GetProperty("partnerID").GetString(), sent.GetProperty("message").GetString(),
             sent.GetProperty("shortcode").GetString(), sent.GetProperty("mobile").GetString()));
        Assert.DoesNotContain("synthetic-sms-api-key", await response.Content.ReadAsStringAsync());

        gateway.Body = """{"responses":[{"response-code":"1006","response-description":"Invalid credentials"}]}""";
        result = (await (await client.PostAsJsonAsync("/api/settings/sms/test", new SmsTestRequest("254112345678"))).Content.ReadFromJsonAsync<SmsTestResult>())!;
        Assert.Equal((false, "Invalid credentials"), (result.Sent, result.Description));
        gateway.Status = HttpStatusCode.BadGateway; gateway.Body = "<html>down</html>";
        result = (await (await client.PostAsJsonAsync("/api/settings/sms/test", new SmsTestRequest("+254712345678"))).Content.ReadFromJsonAsync<SmsTestResult>())!;
        Assert.False(result.Sent); Assert.Contains("502", result.Description);

        // A second admin (own rate-limit window: 5 test sends a minute per user).
        var other = await host.Seed("admin");
        using var second = host.Client(); await host.Login(second, other); await TestHost.Csrf(second);
        foreach (var bad in new[] { input, new SmsTestRequest("12345"), new SmsTestRequest("0812345678"), new SmsTestRequest("07123456789"), new SmsTestRequest("") })
            Assert.Equal(HttpStatusCode.BadRequest, (await second.PostAsJsonAsync("/api/settings/sms/test", bad)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await second.PostAsJsonAsync("/api/settings/sms/test", new SmsTestRequest("0712345678"))).StatusCode);
        Assert.Equal(3, gateway.Requests.Count); // bad numbers and limited requests never reach the gateway

        var audits = (await db.QueryAsync<(string Action, string Details)>("SELECT Action, Details FROM app.AuditEvents WHERE Action LIKE N'SmsTest%'")).ToList();
        Assert.Equal(1, audits.Count(a => a.Action == "SmsTestSent")); Assert.Equal(2, audits.Count(a => a.Action == "SmsTestFailed"));
        Assert.All(audits, a => Assert.DoesNotContain("synthetic-sms-api-key", a.Details));
    }

    [InternalSqlFact]
    public async Task TestSmsNeedsTheSendGrant()
    {
        await using var host = new TenantApiHost(databases) { SmsGateway = new StubGateway() };
        var user = await host.Seed(IsolatedTenantDatabases.NoPermissionRole);
        using var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/settings/sms/test", new SmsTestRequest("0712345678"))).StatusCode);
    }
}
