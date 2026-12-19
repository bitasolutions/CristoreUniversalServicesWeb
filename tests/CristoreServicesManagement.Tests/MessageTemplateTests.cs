using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M08 message templates: desktop SmsTemplate port on dbo.TblSms; identifiers derived from the text, unique new titles, stale check, audit.
[Collection("Internal tenant SQL")]
public sealed class MessageTemplateTests(IsolatedTenantDatabases databases)
{
    private static string Title(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..30].ToUpperInvariant();

    private async Task<(TenantApiHost Host, HttpClient Client)> Admin()
    {
        var host = new TenantApiHost(databases);
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client);
    }

    [InternalSqlFact]
    public async Task CreateDerivesPlaceholderColumnsFromTheTextAndUpdateIsStaleChecked()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        var title = Title("balance");
        var response = await client.PostAsJsonAsync("/api/message-templates", new MessageTemplateInput($"  {title.ToLowerInvariant()} ",
            " Dear <Customer Name>,\r\nyour balance is <Bal>. <Name> <Tel> "));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<MessageTemplateView>())!;
        Assert.Equal(title, created.Title);
        Assert.Equal("Dear <Customer Name>, your balance is <Bal>. <Name> <Tel>", created.Template);
        Assert.Equal(["<Customer Name>", "<Bal>", "<Name>", "<Tel>"], created.Placeholders);
        var row = await db.QuerySingleAsync<(string Type, string M, string B, string N, string T, string P, string Mo)>(
            "SELECT templatetype,memberidentifiers,balanceidentifiers,nameidentifiers,telidentifiers,paididentifiers,monthidentifiers FROM dbo.TblSms WHERE id=@Id", created);
        Assert.Equal(("Sms", "<Customer Name>", "<Bal>", "<Name>", "<Tel>", "", ""), row); // desktop RecreateMessage reads these columns

        var changes = new MessageTemplateInput(title, "Paid <Paid> for <Month>. Thank you.");
        var updated = (await (await client.PutAsJsonAsync($"/api/message-templates/{created.Id}", new MessageTemplateUpdate(created.Version, changes))).Content.ReadFromJsonAsync<MessageTemplateView>())!;
        Assert.Equal(["<Paid>", "<Month>"], updated.Placeholders);
        Assert.Equal("", await db.QuerySingleAsync<string>("SELECT memberidentifiers FROM dbo.TblSms WHERE id=@Id", created));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"/api/message-templates/{created.Id}", new MessageTemplateUpdate(created.Version, changes))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/message-templates/999999", new MessageTemplateUpdate(updated.Version, changes))).StatusCode);
        var fetched = (await client.GetFromJsonAsync<MessageTemplateView>($"/api/message-templates/{created.Id}"))!;
        Assert.Equal((updated.Title, updated.Template, updated.Version), (fetched.Title, fetched.Template, fetched.Version));
        Assert.Equal(updated.Placeholders, fetched.Placeholders);

        var page = (await client.GetFromJsonAsync<MessageTemplatePage>($"/api/message-templates?search={Uri.EscapeDataString(title)}"))!;
        Assert.Equal(1, page.Total); Assert.Equal(created.Id, page.Items.Single().Id);
        Assert.Equal(2, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityType=N'MessageTemplate' AND EntityId=@Id", created));

        foreach (var bad in new[]
        {
            new MessageTemplateInput(" ", "Message"), new MessageTemplateInput(Title("x"), "  "), new MessageTemplateInput(Title("x"), new string('a', 161)),
            new MessageTemplateInput(new string('T', 56), "Message"), new MessageTemplateInput(Title("x"), "Caf\u00e9 open")
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/message-templates", bad)).StatusCode);
    }

    [InternalSqlFact]
    public async Task NewAndRenamedTitlesMustBeUniqueButLegacyDuplicatesStayEditable()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        var legacy = Title("legacy");
        var ids = (await db.QueryAsync<int>("""
            INSERT dbo.TblSms(templatetype,messagetitle,template,memberidentifiers,balanceidentifiers,nameidentifiers,telidentifiers) OUTPUT inserted.id
            VALUES('Sms',@legacy,'One','','','',''),('Sms',@legacy,'Two','','','','')
            """, new { legacy })).ToList();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/message-templates", new MessageTemplateInput(legacy.ToLowerInvariant(), "Three"))).StatusCode);

        var first = (await client.GetFromJsonAsync<MessageTemplateView>($"/api/message-templates/{ids[0]}"))!;
        var kept = await client.PutAsJsonAsync($"/api/message-templates/{ids[0]}", new MessageTemplateUpdate(first.Version, new MessageTemplateInput(legacy, "One edited")));
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);

        var other = (await (await client.PostAsJsonAsync("/api/message-templates", new MessageTemplateInput(Title("other"), "Other"))).Content.ReadFromJsonAsync<MessageTemplateView>())!;
        var rename = await client.PutAsJsonAsync($"/api/message-templates/{other.Id}", new MessageTemplateUpdate(other.Version, new MessageTemplateInput(legacy, "Other")));
        Assert.Equal(HttpStatusCode.BadRequest, rename.StatusCode);
        Assert.Contains("already exists", await rename.Content.ReadAsStringAsync());
    }

    [InternalSqlFact]
    public async Task OrdinaryUsersNeedMessageGrantsAndRuntimeCannotDeleteTemplates()
    {
        await using var host = new TenantApiHost(databases);
        var user = await host.Seed(IsolatedTenantDatabases.NoPermissionRole);
        using var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/message-templates")).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'messages.read')", user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/message-templates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/message-templates", new MessageTemplateInput(Title("denied"), "Hi"))).StatusCode);
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'messages.write')", user);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/message-templates", new MessageTemplateInput(Title("allowed"), "Hi"))).StatusCode);

        await db.OpenAsync();
        await db.ExecuteAsync("IF DATABASE_PRINCIPAL_ID(N'CristoreTemplateProbe') IS NULL BEGIN CREATE USER CristoreTemplateProbe WITHOUT LOGIN; ALTER ROLE app_runtime ADD MEMBER CristoreTemplateProbe; END");
        await db.ExecuteAsync("EXECUTE AS USER=N'CristoreTemplateProbe'");
        try { Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("DELETE dbo.TblSms WHERE 1=0"))).Number); }
        finally { await db.ExecuteAsync("REVERT"); }
    }
}
