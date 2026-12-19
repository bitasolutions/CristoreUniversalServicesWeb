using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M03 estates: canonical dbo.estate port of desktop frmEstate/EstatesList/EstateService.
[Collection("Internal tenant SQL")]
public sealed class EstateTests(IsolatedTenantDatabases databases)
{
    private static string Code() => Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();

    private async Task<(TenantApiHost Host, HttpClient Client, InternalUser User)> Admin()
    {
        var host = new TenantApiHost(databases);
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client, user);
    }

    private static async Task<string> Detail(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("detail", out var d) ? d.GetString() ?? "" : "";

    [InternalSqlFact]
    public async Task AdminCreatesUpperCasedEstateAndCanEditItWithItsUnchangedCode()
    {
        var (host, client, user) = await Admin(); await using var _ = host; using var __ = client;
        var code = Code();
        var created = await client.PostAsJsonAsync("/api/estates", new EstateInput(" " + code.ToLowerInvariant() + " ", "  estate " + code.ToLowerInvariant(), 18, 300));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var estate = (await created.Content.ReadFromJsonAsync<EstateView>())!;
        Assert.Equal(code, estate.Code); Assert.Equal("ESTATE " + code, estate.Name); Assert.Equal(18, estate.StartNo); Assert.Equal(300m, estate.Charges);
        Assert.Contains((await client.GetFromJsonAsync<EstateView[]>("/api/estates"))!, e => e.Id == estate.Id);
        Assert.Equal(estate, await client.GetFromJsonAsync<EstateView>($"/api/estates/{estate.Id}"));

        // Desktop defect: saving an existing estate with its own code always failed "not unique".
        var original = new EstateInput(estate.Code, estate.Name, estate.StartNo, estate.Charges);
        var updated = await client.PutAsJsonAsync($"/api/estates/{estate.Id}", new EstateUpdate(original, original with { Charges = 350.50m, StartNo = 25 }));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(estate with { Charges = 350.50m, StartNo = 25 }, await updated.Content.ReadFromJsonAsync<EstateView>());

        await using var db = new SqlConnection(databases.TenantA);
        var audits = (await db.QueryAsync<(string Action, string Details)>("SELECT Action,Details FROM app.AuditEvents WHERE EntityType=N'Estate' AND EntityId=@Id AND ActorId=@actor ORDER BY Id", new { estate.Id, actor = user.Id })).ToList();
        Assert.Equal(new[] { "EstateCreated", "EstateUpdated" }, audits.Select(a => a.Action));
        Assert.Contains("\"before\"", audits[1].Details); Assert.Contains("350.5", audits[1].Details);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/estates/2147483000")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/estates/2147483000", new EstateUpdate(original, original))).StatusCode);
    }

    [InternalSqlFact]
    public async Task ValidationFollowsDesktopOrderAndCanonicalColumnLimits()
    {
        var (host, client, _) = await Admin(); await using var _h = host; using var _c = client;
        var code = Code();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/estates", new EstateInput(code, "UNIQUE " + code, 1, 300))).StatusCode);
        var cases = new (EstateInput Input, string Message)[]
        {
            (new("", "", 1, 0), "Name is required."),
            (new("", "X " + code, 1, 300), "Estate code is required."),
            (new("ABCDEF", "X " + code, 1, 300), "at most 5"),
            (new(code.ToLowerInvariant(), "OTHER " + code, 1, 300), "Estate code is not unique."),
            (new(Code(), "unique " + code.ToLowerInvariant(), 1, 300), "Estate name is not unique."),
            (new(Code(), "X " + code, 1, 0), "greater than zero"),
            (new(Code(), "X " + code, 1, 1.234m), "two decimal places"),
            (new(Code(), "X " + code, 0, 300), "Start number"),
            (new(Code(), "Mÿ ESTATE " + code, 1, 300), "common punctuation"),
            (new(Code(), new string('N', 256), 1, 300), "at most 255"),
        };
        foreach (var (input, message) in cases)
        {
            var response = await client.PostAsJsonAsync("/api/estates", input);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(message, await Detail(response));
        }
    }

    [InternalSqlFact]
    public async Task StaleEditCannotRewindCustomerNumbering()
    {
        var (host, client, _) = await Admin(); await using var _h = host; using var _c = client;
        var code = Code();
        var estate = (await (await client.PostAsJsonAsync("/api/estates", new EstateInput(code, "NUMBERING " + code, 18, 300))).Content.ReadFromJsonAsync<EstateView>())!;
        // Desktop customer registration (CustomerService.FlagEstateCode) advances start_no meanwhile.
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("UPDATE dbo.estate SET start_no=start_no+1 WHERE id=@Id", estate);
        var stale = new EstateInput(estate.Code, estate.Name, 18, 300);
        var response = await client.PutAsJsonAsync($"/api/estates/{estate.Id}", new EstateUpdate(stale, stale with { Charges = 400 }));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal((19, 300m), await db.QuerySingleAsync<(int, decimal)>("SELECT start_no,charges FROM dbo.estate WHERE id=@Id", estate));
        // Start No stays fully editable (owner decision), including lowering it, from fresh values.
        var fresh = stale with { StartNo = 19 };
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/estates/{estate.Id}", new EstateUpdate(fresh, fresh with { StartNo = 5 }))).StatusCode);
    }

    [InternalSqlFact]
    public async Task OrdinaryUsersNeedEachGrantAndRuntimeRoleCannotDelete()
    {
        await using var host = new TenantApiHost(databases);
        var user = await host.Seed(IsolatedTenantDatabases.NoPermissionRole);
        using var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        var input = new EstateInput(Code(), "GRANTS " + Code(), 1, 300);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/estates")).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'estates.read')", user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/estates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/estates", input)).StatusCode);
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'estates.write')", user);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/estates", input)).StatusCode);

        // Migration 004: least-privilege runtime role reads/inserts/updates estates but cannot delete (no desktop delete).
        await db.OpenAsync();
        await db.ExecuteAsync("IF DATABASE_PRINCIPAL_ID(N'CristoreEstateProbe') IS NULL BEGIN CREATE USER CristoreEstateProbe WITHOUT LOGIN; ALTER ROLE app_runtime ADD MEMBER CristoreEstateProbe; END");
        await db.ExecuteAsync("EXECUTE AS USER=N'CristoreEstateProbe'");
        try
        {
            Assert.True(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.estate") > 0);
            await db.ExecuteAsync("UPDATE dbo.estate SET charges=charges WHERE estate_no=@Code", new { input.Code });
            Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("DELETE dbo.estate WHERE estate_no=@Code", new { input.Code }))).Number);
        }
        finally { await db.ExecuteAsync("REVERT"); }
    }
}
