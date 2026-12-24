using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M22: Admin sets Paybill/Buy Goods, till, pull and the Equity login, and generates the company's links (shown once).
[Collection("Internal tenant SQL")]
public sealed class PaymentLinkSettingsTests(IsolatedTenantDatabases databases)
{
    private async Task Reset()
    {
        await M22.Clear(databases.TenantA);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("""
            DELETE dbo.equity_api_auth; DELETE dbo.tblMpesaApiAuth;
            INSERT dbo.tblMpesaApiAuth(Shortcode, HoCode) VALUES('600100', '500100');
            """);
    }

    private static PaymentLinkSettingsUpdate Update(string version, bool paybill = false, string? till = "123456", bool pull = true,
        string? user = "eqbank", string? password = "Long-enough-1", string? biller = "777001") => new(version, paybill, till, pull, user, password, biller);

    [InternalSqlFact]
    public async Task NewLinksWorkOnceAndReplaceTheOldOnes()
    {
        await Reset();
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            Assert.False((await M12.Read<PaymentLinkSettingsView>(await client.GetAsync("/api/settings/payment-links"))).LinkSet);
            var links = await M12.Read<PaymentLinksCreated>(await client.PostAsJsonAsync("/api/settings/payment-links/new", new { }));
            Assert.StartsWith("https://localhost/api/pay/tenant-a/", links.C2bConfirm);
            Assert.EndsWith("/c2b/confirm", links.C2bConfirm);
            Assert.EndsWith("/c2b/validate", links.C2bValidate);
            Assert.EndsWith("/family/notify", links.FamilyNotify);
            var secret = links.C2bConfirm.Split('/')[6];
            Assert.Equal(43, secret.Length);
            Assert.Equal($"https://localhost/api/pay/tenant-a/{secret}/equity", links.EquityBase);
            Assert.True((await M12.Read<PaymentLinkSettingsView>(await client.GetAsync("/api/settings/payment-links"))).LinkSet);

            using var anonymous = host.Client();
            Assert.Equal(HttpStatusCode.OK, (await M22.Post(anonymous, new Uri(links.C2bConfirm).AbsolutePath, M22.C2b("TST300001"))).StatusCode);
            var newer = await M12.Read<PaymentLinksCreated>(await client.PostAsJsonAsync("/api/settings/payment-links/new", new { }));
            Assert.NotEqual(links.C2bConfirm, newer.C2bConfirm);
            Assert.Equal(HttpStatusCode.NotFound, (await M22.Post(anonymous, new Uri(links.C2bConfirm).AbsolutePath, M22.C2b("TST300002"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await M22.Post(anonymous, new Uri(newer.C2bConfirm).AbsolutePath, M22.C2b("TST300002"))).StatusCode);
        }
    }

    [InternalSqlFact]
    public async Task SettingsSaveModeTillPullAndHashedEquityLogin()
    {
        await Reset();
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            var before = await M12.Read<PaymentLinkSettingsView>(await client.GetAsync("/api/settings/payment-links"));
            Assert.True(before.IsPaybill);
            var saved = await M12.Read<PaymentLinkSettingsView>(await client.PutAsJsonAsync("/api/settings/payment-links", Update(before.Version)));
            Assert.Equal((false, "123456", true, "eqbank", true, "777001"),
                (saved.IsPaybill, saved.TillNumber, saved.PullEnabled, saved.EquityUsername, saved.EquityPasswordSet, saved.EquityBillerCode));
            var json = await (await client.GetAsync("/api/settings/payment-links")).Content.ReadAsStringAsync();
            Assert.DoesNotContain("Long-enough-1", json);
            Assert.DoesNotContain("hash", json, StringComparison.OrdinalIgnoreCase);
            await using (var db = new SqlConnection(databases.TenantA))
                Assert.NotEqual("Long-enough-1", await db.ExecuteScalarAsync<string>("SELECT passwordhash FROM dbo.equity_api_auth"));

            // Blank password keeps the stored one; a stale version is refused.
            var kept = await M12.Read<PaymentLinkSettingsView>(await client.PutAsJsonAsync("/api/settings/payment-links", Update(saved.Version, till: "654321", password: null)));
            Assert.True(kept.EquityPasswordSet);
            Assert.Equal("654321", kept.TillNumber);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync("/api/settings/payment-links", Update(saved.Version, pull: false))).StatusCode);

            // Removing the username removes the Equity login.
            var removed = await M12.Read<PaymentLinkSettingsView>(await client.PutAsJsonAsync("/api/settings/payment-links", Update(kept.Version, user: "", password: null)));
            Assert.False(removed.EquityPasswordSet);
            Assert.Null(removed.EquityUsername);
        }
    }

    [InternalSqlFact]
    public async Task InvalidSettingsAreRefused()
    {
        await Reset();
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            var v = (await M12.Read<PaymentLinkSettingsView>(await client.GetAsync("/api/settings/payment-links"))).Version;
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/settings/payment-links", Update(v, till: "12a45"))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/settings/payment-links", Update(v, password: null))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/settings/payment-links", Update(v, password: "short"))).StatusCode);
            await using (var db = new SqlConnection(databases.TenantA)) await db.ExecuteAsync("DELETE dbo.tblMpesaApiAuth");
            var noApi = await client.PutAsJsonAsync("/api/settings/payment-links", Update(v));
            Assert.Equal(HttpStatusCode.BadRequest, noApi.StatusCode);
            Assert.Contains("Save the M-Pesa API settings first.", await noApi.Content.ReadAsStringAsync());
        }
    }

    [InternalSqlFact]
    public async Task ChangingLinksNeedsSettingsWrite()
    {
        await Reset();
        var (host, client) = await M12.SignIn(databases, "settings.read");
        await using (host) using (client)
        {
            var v = (await M12.Read<PaymentLinkSettingsView>(await client.GetAsync("/api/settings/payment-links"))).Version;
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/settings/payment-links", Update(v))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/settings/payment-links/new", new { })).StatusCode);
        }
    }

    // Review fix I5 (spec section 1: an Admin generates or regenerates the link).
    [InternalSqlFact]
    public async Task OnlyAnAdminGeneratesLinks()
    {
        await Reset();
        var (host, client) = await M12.SignIn(databases, "settings.read", "settings.write");
        await using (host) using (client)
        {
            var v = (await M12.Read<PaymentLinkSettingsView>(await client.GetAsync("/api/settings/payment-links"))).Version;
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/settings/payment-links", Update(v))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/settings/payment-links/new", new { })).StatusCode);
        }
    }

    // Review fix I4: behind a proxy or tunnel the links use the configured public address.
    [InternalSqlFact]
    public async Task LinksUseTheConfiguredPublicAddress()
    {
        await Reset();
        await using var host = new TenantApiHost(databases) { Settings = new Dictionary<string, string> { ["PaymentIntake:PublicBaseUrl"] = "https://pay.example.test/app/" } };
        var user = await host.Seed("admin");
        using var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        var links = await M12.Read<PaymentLinksCreated>(await client.PostAsJsonAsync("/api/settings/payment-links/new", new { }));
        Assert.StartsWith("https://pay.example.test/app/api/pay/tenant-a/", links.C2bConfirm);
        Assert.EndsWith("/c2b/confirm", links.C2bConfirm);
    }

}
