using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M06 tenant settings: desktop CompanyDetail + SmsSettings port; secrets write-only, stale check, audit without secrets.
[Collection("Internal tenant SQL")]
public sealed class SettingsTests(IsolatedTenantDatabases databases)
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private static CompanySettingsInput Input(CompanySettingsView v) => new(v.Name, v.Address, v.Contact, v.Email, v.Footer1, v.Footer2, v.Lnm,
        v.SendPaymentReceipt, v.AutoClear, v.EnableWhatsApp, v.MpesaApi, v.ServerUrl, v.UseWhatApi, v.WhatApiBaseUrl, null, v.InstanceName, v.SenderNo,
        v.CurrentMonthAsStartMonth, v.UseSmsGatewayApp);

    private async Task<(TenantApiHost Host, HttpClient Client)> Admin()
    {
        var host = new TenantApiHost(databases);
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client);
    }

    [InternalSqlFact]
    public async Task CompanyUpdateKeepsSecretWriteOnlyAppliesDesktopRulesAndReplacesLogo()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        var raw = await client.GetStringAsync("/api/settings/company");
        var key = await db.QuerySingleAsync<string>("SELECT WhatApiKey FROM dbo.company_details");
        Assert.DoesNotContain(key, raw); // never sent to the browser
        var view = (await client.GetFromJsonAsync<CompanySettingsView>("/api/settings/company"))!;
        Assert.True(view.WhatApiKeySet); Assert.True(view.HasLogo);

        var changes = Input(view) with
        {
            Name = "  universal synthetic  ", Address = "kiambu road", EnableWhatsApp = true, UseWhatApi = true, UseSmsGatewayApp = true,
            Footer1 = "Thank you\r\nPay via M-Pesa", LogoBase64 = Convert.ToBase64String(Png)
        };
        var response = await client.PutAsJsonAsync("/api/settings/company", new CompanySettingsUpdate(view.Version, changes));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<CompanySettingsView>())!;
        Assert.Equal(("UNIVERSAL SYNTHETIC", "KIAMBU ROAD", false, false, true), (saved.Name, saved.Address, saved.EnableWhatsApp, saved.UseWhatApi, saved.UseSmsGatewayApp));
        Assert.NotEqual(view.Version, saved.Version);
        Assert.Equal(key, await db.QuerySingleAsync<string>("SELECT WhatApiKey FROM dbo.company_details")); // kept when not replaced
        var logo = await client.GetAsync("/api/settings/company/logo");
        Assert.Equal("image/png", logo.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Png, await logo.Content.ReadAsByteArrayAsync());

        // Replace the key; the old version is now stale.
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync("/api/settings/company", new CompanySettingsUpdate(view.Version, changes))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/settings/company",
            new CompanySettingsUpdate(saved.Version, Input(saved) with { NewWhatApiKey = "replaced-synthetic-key" }))).StatusCode);
        Assert.Equal("replaced-synthetic-key", await db.QuerySingleAsync<string>("SELECT WhatApiKey FROM dbo.company_details"));
        var audits = (await db.QueryAsync<string>("SELECT Details FROM app.AuditEvents WHERE EntityType=N'CompanySettings'")).ToList();
        Assert.True(audits.Count >= 2);
        Assert.All(audits, a => { Assert.DoesNotContain(key, a); Assert.DoesNotContain("replaced-synthetic-key", a); });
        Assert.Contains(audits, a => a.Contains("\"whatsAppKeyChanged\":true"));

        var current = (await client.GetFromJsonAsync<CompanySettingsView>("/api/settings/company"))!;
        foreach (var bad in new[]
        {
            Input(current) with { Name = " " }, Input(current) with { Address = "" }, Input(current) with { Contact = "" },
            Input(current) with { Email = "not-an-email" }, Input(current) with { ServerUrl = "ftp://x" },
            Input(current) with { LogoBase64 = Convert.ToBase64String(Encoding.ASCII.GetBytes("not an image")) },
            Input(current) with { LogoBase64 = Convert.ToBase64String(new byte[1024 * 1024 + 1]) }, Input(current) with { Name = "Caf\u00e9" }
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/settings/company", new CompanySettingsUpdate(current.Version, bad))).StatusCode);
        await db.ExecuteAsync("UPDATE dbo.company_details SET UseSmsGatewayApp=0, CurrentMonthAsStartMonth=0");
    }

    [InternalSqlFact]
    public async Task SmsSettingsAreCreatedThenUpdatedWithDesktopCompatibleWriteOnlyKey()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("DELETE dbo.tblsmssettings");
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/api/settings/sms")).StatusCode);
        var input = new SmsSettingsInput("COM3", 115200, 30, "https://sms.example.test/api", "synthetic-sms-api-key", "CRISTORE", "1234", 0, 1, "254700000001");
        var created = (await (await client.PutAsJsonAsync("/api/settings/sms", new SmsSettingsUpdate(null, input))).Content.ReadFromJsonAsync<SmsSettingsView>())!;
        Assert.True(created.ApiKeySet); Assert.True(created.ApiKeyEditable);

        // Desktop AesEncryptionService algorithm: AES-256-CBC, PKCS7, ASCII key/IV, Base64.
        var stored = await db.QuerySingleAsync<string>("SELECT apikey FROM dbo.tblsmssettings");
        using var aes = Aes.Create(); aes.Key = Encoding.ASCII.GetBytes(TenantApiHost.SyntheticCipherKey);
        Assert.Equal("synthetic-sms-api-key", Encoding.ASCII.GetString(aes.DecryptCbc(Convert.FromBase64String(stored), Encoding.ASCII.GetBytes(TenantApiHost.SyntheticCipherIv))));
        Assert.DoesNotContain(stored, await client.GetStringAsync("/api/settings/sms"));

        var updated = (await (await client.PutAsJsonAsync("/api/settings/sms", new SmsSettingsUpdate(created.Version, input with { NewApiKey = null, SenderId = "NEWSENDER" }))).Content.ReadFromJsonAsync<SmsSettingsView>())!;
        Assert.Equal("NEWSENDER", updated.SenderId);
        Assert.Equal(stored, await db.QuerySingleAsync<string>("SELECT apikey FROM dbo.tblsmssettings")); // kept
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync("/api/settings/sms", new SmsSettingsUpdate(created.Version, input))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/settings/sms", new SmsSettingsUpdate(updated.Version, input with { WhatsApp = "0712345678" }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/settings/sms", new SmsSettingsUpdate(updated.Version, input with { Baud = -1 }))).StatusCode);
        Assert.All(await db.QueryAsync<string>("SELECT Details FROM app.AuditEvents WHERE EntityType=N'SmsSettings'"), a => { Assert.DoesNotContain(stored, a); Assert.DoesNotContain("synthetic-sms-api-key", a); });

        // Without the server cipher configured, the key cannot be replaced (other settings still can).
        var settings = new TenantConnectionSettings(name => name switch { "Master" => databases.Master, "TenantOne" => databases.TenantA, "TenantTwo" => databases.TenantB, _ => null });
        var registry = new SqlTenantRegistry(settings); var accessor = new TenantContextAccessor();
        await new TenantContextResolver(registry, accessor).ResolveByCodeAsync("tenant-a", default);
        var store = new SqlSettingsStore(new SqlTenantConnectionFactory(registry, accessor, settings), TimeProvider.System, new DesktopSecretProtector(null, null));
        var actor = new Actor(await db.QuerySingleAsync<long>("SELECT TOP (1) Id FROM app.Users"), "settings-test");
        var view = (await store.Sms(default))!;
        Assert.False(view.ApiKeyEditable);
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveSms(new SmsSettingsUpdate(view.Version, input), actor, default));
        Assert.Equal("OTHER", (await store.SaveSms(new SmsSettingsUpdate(view.Version, input with { NewApiKey = null, SenderId = "OTHER" }), actor, default)).SenderId);
    }

    [InternalSqlFact]
    public async Task OrdinaryUsersNeedSettingsGrantsButLogoIsVisibleToTheTenant()
    {
        await using var host = new TenantApiHost(databases);
        var user = await host.Seed("user");
        using var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/settings/company")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/settings/company/logo")).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'settings.read')", user);
        var view = (await client.GetFromJsonAsync<CompanySettingsView>("/api/settings/company"))!;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/settings/company", new CompanySettingsUpdate(view.Version, Input(view)))).StatusCode);
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'settings.write')", user);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/settings/company", new CompanySettingsUpdate(view.Version, Input(view)))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client().GetAsync("/api/settings/company/logo")).StatusCode);

        await db.OpenAsync();
        await db.ExecuteAsync("IF DATABASE_PRINCIPAL_ID(N'CristoreSettingsProbe') IS NULL BEGIN CREATE USER CristoreSettingsProbe WITHOUT LOGIN; ALTER ROLE app_runtime ADD MEMBER CristoreSettingsProbe; END");
        await db.ExecuteAsync("EXECUTE AS USER=N'CristoreSettingsProbe'");
        try
        {
            foreach (var sql in new[] { "DELETE dbo.company_details WHERE 1=0", "DELETE dbo.tblsmssettings WHERE 1=0" })
                Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(sql))).Number);
        }
        finally { await db.ExecuteAsync("REVERT"); }
    }
}
