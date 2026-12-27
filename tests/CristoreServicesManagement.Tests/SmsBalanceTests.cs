using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Tests;

// Desktop MainApplication "SMS Balance" port: GET {api host}/api/services/getbalance?apikey=&partnerID= through a stub gateway
// (no live call). Shown only when the provider answers response-code 200, as on the desktop.
[Collection("Internal tenant SQL")]
public sealed class SmsBalanceTests(IsolatedTenantDatabases databases)
{
    private sealed class StubGateway : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Body { get; set; } = """{"response-code":200,"credit":"1234.50","partner-id":"1234"}""";
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body) });
        }
    }

    [InternalSqlFact]
    public async Task BalanceAsksTheProviderLikeTheDesktopAndHidesWhenItCannot()
    {
        var gateway = new StubGateway();
        await using var host = new TenantApiHost(databases) { SmsGateway = gateway };
        var admin = await host.Seed("admin");
        using var client = host.Client(); await host.Login(client, admin); await TestHost.Csrf(client);
        await using (var db = new Microsoft.Data.SqlClient.SqlConnection(databases.TenantA))
            await Dapper.SqlMapper.ExecuteAsync(db, "DELETE dbo.tblsmssettings");

        var none = (await client.GetFromJsonAsync<SmsBalanceView>("/api/sms/balance"))!;
        Assert.Null(none.Credit); // nothing saved: no call, nothing shown
        Assert.Empty(gateway.Requests);

        await client.PutAsJsonAsync("/api/settings/sms", new SmsSettingsUpdate(null,
            new SmsSettingsInput("", null, null, "https://SMS.Example.test/Api/Send", "synthetic-sms-api-key", "SENDER", "1234", 0, 0, "")));

        var response = await client.GetAsync("/api/sms/balance");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1234.50m, (await response.Content.ReadFromJsonAsync<SmsBalanceView>())!.Credit);
        Assert.DoesNotContain("synthetic-sms-api-key", await response.Content.ReadAsStringAsync());
        var url = Assert.Single(gateway.Requests);
        Assert.Equal("https://sms.example.test/api/services/getbalance?apikey=synthetic-sms-api-key&partnerID=1234", url.ToString());

        gateway.Body = """{"response-code":200,"credit":87,"partner-id":"1234"}""";
        Assert.Equal(87m, (await client.GetFromJsonAsync<SmsBalanceView>("/api/sms/balance"))!.Credit); // numeric credit too

        gateway.Body = """{"response-code":1006,"response-description":"Invalid credentials"}""";
        Assert.Null((await client.GetFromJsonAsync<SmsBalanceView>("/api/sms/balance"))!.Credit);
        gateway.Status = HttpStatusCode.BadGateway; gateway.Body = "<html>down</html>";
        Assert.Null((await client.GetFromJsonAsync<SmsBalanceView>("/api/sms/balance"))!.Credit);
    }

    [InternalSqlFact]
    public async Task BalanceNeedsTheMessagesGrant()
    {
        await using var host = new TenantApiHost(databases) { SmsGateway = new StubGateway() };
        var user = await host.Seed(IsolatedTenantDatabases.NoPermissionRole);
        using var client = host.Client(); await host.Login(client, user);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/sms/balance")).StatusCode);
    }
}
