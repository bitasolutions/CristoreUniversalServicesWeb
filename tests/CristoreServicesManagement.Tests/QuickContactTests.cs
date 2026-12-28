using System.Net;
using System.Net.Http.Json;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

/// <summary>
/// Quick fix of a client's name / tel (and a missing ID number when the company requires one) from the SMS screen.
/// Only the number is validated; the rest of the customer row is neither checked nor changed.
/// </summary>
[Collection("Internal tenant SQL")]
public sealed class QuickContactTests(IsolatedTenantDatabases databases)
{
    private static string Nine() => "7" + Random.Shared.Next(0, 100_000_000).ToString("D8");

    /// <summary>A legacy row: no estate, no house code, no payment period, no M-Pesa name.</summary>
    private async Task<int> SeedLegacy(string contact1, string? idNo = null)
    {
        await using var db = new SqlConnection(databases.TenantA);
        var account = "QC" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return await db.QuerySingleAsync<int>("""
            INSERT dbo.customer(account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no,paymentperiod,charges,mpesaname,estateid,IdNo)
            VALUES(@account,'OLD NAME',@contact1,'','Active','2015-03-01','Cash','','',NULL,0,NULL,NULL,@idNo); SELECT CONVERT(int,SCOPE_IDENTITY());
            """, new { account, contact1, idNo });
    }

    private async Task<(TenantApiHost Host, HttpClient Client)> SignIn(string role = "admin", string? permission = null)
    {
        var host = new TenantApiHost(databases);
        var user = await host.Seed(role);
        if (permission is not null)
        {
            await using var db = new SqlConnection(databases.TenantA);
            await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,@permission)", new { user.Id, permission });
        }
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client);
    }

    private async Task<Row> Load(int id)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return await db.QuerySingleAsync<Row>("SELECT name AS Name,contact1 AS Contact1,estateid AS EstateId,account_date AS AccountDate,paymentperiod AS PaymentPeriod,IdNo FROM dbo.customer WHERE idcustomer=@id", new { id });
    }
    private sealed record Row(string Name, string Contact1, int? EstateId, DateTime AccountDate, int? PaymentPeriod, string? IdNo);

    private static Task<HttpResponseMessage> Put(HttpClient client, int id, object body) => client.PutAsJsonAsync($"/api/customers/{id}/contact", body);

    private async Task RequireIdNo(bool on)
    {
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("UPDATE dbo.company_details SET RequireIdNo=@on", new { on });
    }

    [InternalSqlFact]
    public async Task ChangesOnlyNameAndTelOfARowTheFullFormWouldRefuse()
    {
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        var n = Nine();
        var id = await SeedLegacy(Nine()); // old form: no leading 0
        var before = await Load(id);
        var response = await Put(client, id, new { originalContact1 = before.Contact1, contact1 = "+254 " + n, name = " new name " });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await Load(id);
        Assert.Equal("0" + n, after.Contact1);
        Assert.Equal("new name", after.Name);
        Assert.Null(after.EstateId); Assert.Null(after.PaymentPeriod); Assert.Equal(before.AccountDate, after.AccountDate);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE Action='CustomerContactUpdated' AND EntityId=@id", new { id = id.ToString() }));
    }

    [InternalSqlFact]
    public async Task ABlankNameKeepsTheStoredName()
    {
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        var id = await SeedLegacy("0" + Nine()); var before = await Load(id); var n = Nine();
        Assert.Equal(HttpStatusCode.OK, (await Put(client, id, new { originalContact1 = before.Contact1, contact1 = "0" + n, name = "  " })).StatusCode);
        Assert.Equal("OLD NAME", (await Load(id)).Name);
    }

    [InternalSqlFact]
    public async Task RefusesABadBlankOrTakenNumberAndAStaleCopy()
    {
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        var taken = "0" + Nine();
        await SeedLegacy(taken);
        var id = await SeedLegacy("0" + Nine()); var stored = (await Load(id)).Contact1;
        var bad = await Put(client, id, new { originalContact1 = stored, contact1 = "12345" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("10 digits", await bad.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(client, id, new { originalContact1 = stored, contact1 = " " })).StatusCode);
        var used = await Put(client, id, new { originalContact1 = stored, contact1 = taken });
        Assert.Equal(HttpStatusCode.BadRequest, used.StatusCode);
        Assert.Contains("already used", await used.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await Put(client, id, new { originalContact1 = "0700000000", contact1 = "0" + Nine() })).StatusCode);
        Assert.Equal(stored, (await Load(id)).Contact1);
    }

    [InternalSqlFact]
    public async Task AsksForTheIdNumberOnlyWhenRequiredAndMissing()
    {
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        await RequireIdNo(true);
        try
        {
            var none = await SeedLegacy("0" + Nine()); var noneTel = (await Load(none)).Contact1;
            var refused = await Put(client, none, new { originalContact1 = noneTel, contact1 = "0" + Nine() });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("ID number is required", await refused.Content.ReadAsStringAsync());
            var idNo = Random.Shared.Next(10_000_000, 99_999_999).ToString();
            Assert.Equal(HttpStatusCode.OK, (await Put(client, none, new { originalContact1 = noneTel, contact1 = "0" + Nine(), idNo })).StatusCode);
            Assert.Equal(idNo, (await Load(none)).IdNo);

            // A client who already has an ID number: it is neither asked for nor changed.
            var has = await SeedLegacy("0" + Nine(), "ID" + Random.Shared.Next(1_000_000, 9_999_999));
            var row = await Load(has);
            Assert.Equal(HttpStatusCode.OK, (await Put(client, has, new { originalContact1 = row.Contact1, contact1 = "0" + Nine(), idNo = "999" })).StatusCode);
            Assert.Equal(row.IdNo, (await Load(has)).IdNo);
        }
        finally { await RequireIdNo(false); }
    }

    [InternalSqlFact]
    public async Task NeedsTheCustomerEditGrant()
    {
        var (host, client) = await SignIn(IsolatedTenantDatabases.NoPermissionRole, "customers.read"); await using var _h = host; using var _c = client;
        var id = await SeedLegacy("0" + Nine());
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(client, id, new { originalContact1 = "", contact1 = "0" + Nine() })).StatusCode);
    }
}
