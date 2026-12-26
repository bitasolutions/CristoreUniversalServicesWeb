using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

/// <summary>M28: the "Phone numbers to fix" list and the admin "Convert to 07 form" action.</summary>
[Collection("Internal tenant SQL")]
public sealed class PhoneIssueTests(IsolatedTenantDatabases databases)
{
    private static string Nine() => "7" + Random.Shared.Next(0, 100_000_000).ToString("D8");

    private async Task<(int Id, string Account)> Seed(string contact1, string contact2 = "")
    {
        await using var db = new SqlConnection(databases.TenantA);
        var code = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        var estate = await db.QuerySingleAsync<int>("INSERT dbo.estate(estate_no,estate,start_no,charges) VALUES(@code,@name,18,300); SELECT CONVERT(int,SCOPE_IDENTITY());",
            new { code, name = "PHONE ESTATE " + code });
        var account = "PI" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var id = await db.QuerySingleAsync<int>("""
            INSERT dbo.customer(account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no,paymentperiod,charges,mpesaname,estateid)
            VALUES(@account,'PHONE ISSUE',@contact1,@contact2,'Active','2022-03-01','Cash',@code,'',1,300,'PHONE ISSUE',@estate); SELECT CONVERT(int,SCOPE_IDENTITY());
            """, new { account, contact1, contact2, code, estate });
        return (id, account);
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

    private async Task<string> Contact1(int id)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return await db.ExecuteScalarAsync<string>("SELECT contact1 FROM dbo.customer WHERE idcustomer=@id", new { id }) ?? "";
    }

    [InternalSqlFact]
    public async Task ListsSharedSameTwiceAndFormatIssues()
    {
        var shared = Nine();
        var a = await Seed("0" + shared);
        var b = await Seed(Nine(), shared); // the same number without its leading 0, as a second tel
        var twice = "0" + Nine();
        var c = await Seed(twice, twice);
        var odd = await Seed("12345");
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        var issues = (await client.GetFromJsonAsync<List<PhoneIssue>>("/api/customers/phone-issues"))!;

        var s = Assert.Single(issues, i => i.Kind == "shared" && i.Number == "0" + shared);
        Assert.Equal(new[] { a.Account, b.Account }.Order(), s.Customers.Select(x => x.Account).Order());
        Assert.Contains(issues, i => i.Kind == "same-twice" && i.Number == twice && i.Customers.Single().Account == c.Account);
        Assert.Contains(issues, i => i.Kind == "format" && i.Number == "12345" && i.Customers.Single().Account == odd.Account);
        Assert.Contains(issues, i => i.Kind == "format" && i.Number == shared && i.Customers.Single().Account == b.Account);
    }

    [InternalSqlFact]
    public async Task ConvertChangesNumbersWithoutTheLeading0To07Form()
    {
        var n = Nine();
        var x = await Seed(n);
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        var response = await client.PostAsync("/api/customers/phone-issues/convert", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<PhoneConvertResult>())!;
        Assert.True(result.Converted >= 1);
        Assert.Equal("0" + n, await Contact1(x.Id));
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE Action='CustomerPhoneConverted' AND EntityId=@Id", new { x.Id }));
    }

    [InternalSqlFact]
    public async Task ConvertSkipsNumbersWhose07FormIsTaken()
    {
        var n = Nine();
        var a = await Seed("0" + n);
        var b = await Seed(n);
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        var response = await client.PostAsync("/api/customers/phone-issues/convert", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<PhoneConvertResult>())!;
        var skip = Assert.Single(result.Skipped, s => s.Id == b.Id);
        Assert.Equal($"0{n} is used by customer {a.Account} (PHONE ISSUE)", skip.Reason);
        Assert.Equal(n, await Contact1(b.Id));
        Assert.Equal("0" + n, await Contact1(a.Id));
    }

    [InternalSqlFact]
    public async Task ConvertNeedsAdminButTheListNeedsOnlyCustomerEdit()
    {
        var (host, client) = await SignIn(IsolatedTenantDatabases.NoPermissionRole, "customers.write"); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/customers/phone-issues")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/customers/phone-issues/convert", null)).StatusCode);
    }
}
