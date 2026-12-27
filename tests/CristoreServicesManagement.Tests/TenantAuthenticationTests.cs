using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace CristoreServicesManagement.Tests;

[Collection("Internal tenant SQL")]
public sealed class TenantAuthenticationTests(IsolatedTenantDatabases databases)
{
    [InternalSqlFact]
    public async Task MissingUnknownAndConflictingTenantsCannotFallBack()
    {
        await using var host = new TenantApiHost(databases);
        using var client = host.Client(); await TestHost.Csrf(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("unknown", "bad"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("unknown", "bad", "missing"))).StatusCode);
        client.DefaultRequestHeaders.Add("X-Tenant-Code", "tenant-b");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("unknown", "bad", "tenant-a"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    // Owner, 27 Dec 2026: the top bar shows the company's own name (Company settings), not the platform registry label.
    [InternalSqlFact]
    public async Task SessionShowsTheCompanyNameFromCompanySettings()
    {
        await using var db = new SqlConnection(databases.TenantA);
        var before = await db.ExecuteScalarAsync<string?>("SELECT TOP (1) name FROM dbo.company_details ORDER BY idcompany");
        try
        {
            await using var host = new TenantApiHost(databases);
            var user = await host.Seed("admin");
            await db.ExecuteAsync("UPDATE dbo.company_details SET name=N'Demo Waste Services'");
            using (var client = host.Client())
            {
                Assert.Equal("Demo Waste Services", (await host.Login(client, user)).Tenant!.Name);
                Assert.Equal("Demo Waste Services", (await client.GetFromJsonAsync<SessionView>("/api/auth/me"))!.Tenant!.Name);
                // A rename in Company settings shows without signing in again.
                await db.ExecuteAsync("UPDATE dbo.company_details SET name=N'Sample Refuse Co'");
                Assert.Equal("Sample Refuse Co", (await client.GetFromJsonAsync<SessionView>("/api/auth/me"))!.Tenant!.Name);
            }
            await db.ExecuteAsync("UPDATE dbo.company_details SET name=N'  '");
            using (var client = host.Client())
                Assert.Equal("tenant-a", (await host.Login(client, user)).Tenant!.Name);
        }
        finally { await db.ExecuteAsync("UPDATE dbo.company_details SET name=@before", new { before }); }
    }

    [InternalSqlFact]
    public async Task MatchingUserIdsPasswordsAndStampsAcrossDatabasesRemainTenantBound()
    {
        await using var host = new TenantApiHost(databases);
        var user = await host.Seed("admin", mirror: true);
        using var a = host.Client(); using var b = host.Client();
        var aLogin = await host.Login(a, user, "tenant-a");
        var bLogin = await host.Login(b, user, "tenant-b");
        Assert.Equal(aLogin.Id, bLogin.Id); Assert.NotEqual(aLogin.Tenant!.Id, bLogin.Tenant!.Id);
        await TestHost.Csrf(a); await TestHost.Csrf(b);
        var tokenA = a.DefaultRequestHeaders.GetValues("X-CSRF-TOKEN").Single();
        var tokenB = b.DefaultRequestHeaders.GetValues("X-CSRF-TOKEN").Single();
        b.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); b.DefaultRequestHeaders.Add("X-CSRF-TOKEN", tokenA);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/estates", new EstateInput("CSRFX", "DENIED", 1, 1))).StatusCode);
        b.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); b.DefaultRequestHeaders.Add("X-CSRF-TOKEN", tokenB);
        var code = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        Assert.Equal(HttpStatusCode.Created, (await a.PostAsJsonAsync("/api/estates", new EstateInput(code, "ISOLATED A " + code, 1, 1))).StatusCode);
        Assert.DoesNotContain((await b.GetFromJsonAsync<EstateView[]>("/api/estates"))!, e => e.Code == code);
        a.DefaultRequestHeaders.Add("X-Tenant-Code", "tenant-b");
        Assert.Equal(HttpStatusCode.Forbidden, (await a.GetAsync("/api/estates")).StatusCode);
        a.DefaultRequestHeaders.Remove("X-Tenant-Code");
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Username, user.Password, "tenant-b"))).StatusCode);
        Assert.Equal("tenant-a", (await a.GetFromJsonAsync<SessionView>("/api/auth/me"))!.Tenant!.Code);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync("/api/auth/me")).StatusCode);
    }

    [InternalSqlFact]
    public async Task AdminWithZeroGrantsWorksAndRoleRevocationIsImmediateAndAudited()
    {
        await using var host = new TenantApiHost(databases);
        var user = await host.Seed("admin");
        using var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.UserPermissions WHERE UserId=@Id", user));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/customers")).StatusCode);
        // Admin still needs CSRF for writes.
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/estates", new EstateInput("CSRF", "DENIED", 1, 1))).StatusCode);
        await db.ExecuteAsync("UPDATE app.Users SET RoleName=@role WHERE Id=@Id", new { user.Id, role = IsolatedTenantDatabases.NoPermissionRole });
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/customers")).StatusCode);
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityId=@Id AND Action=N'RoleChanged'", user));
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'customers.read')", user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/customers")).StatusCode);
        await db.ExecuteAsync("UPDATE app.Users SET Enabled=0 WHERE Id=@Id", user);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [InternalSqlFact]
    public async Task TenantDisablementAndBindingChangesInvalidateExistingCookies()
    {
        await using var host = new TenantApiHost(databases);
        var user = await host.Seed("admin");
        using var client = host.Client(); await host.Login(client, user);
        await using var master = new SqlConnection(databases.Master);
        await master.ExecuteAsync("UPDATE platform.Tenants SET Enabled=0 WHERE Id=@id", new { id = databases.TenantAId });
        try { Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode); }
        finally { await master.ExecuteAsync("UPDATE platform.Tenants SET Enabled=1 WHERE Id=@id", new { id = databases.TenantAId }); }
        await host.Login(client, user);
        await master.ExecuteAsync("UPDATE platform.Tenants SET Name=Name WHERE Id=@id", new { id = databases.TenantAId });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [InternalSqlFact]
    public async Task BadPasswordsLockOnlyTheChosenTenantAndStampRevokesSession()
    {
        await using var host = new TenantApiHost(databases);
        var user = await host.Seed("user", mirror: true);
        using var a = host.Client(); using var b = host.Client();
        await TestHost.Csrf(a);
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await a.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Username, "wrong", "tenant-a"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Username, user.Password, "tenant-a"))).StatusCode);
        await host.Login(b, user, "tenant-b");
        await using var db = new SqlConnection(databases.TenantB);
        await db.ExecuteAsync("UPDATE app.Users SET SecurityStamp=CONVERT(nvarchar(36),NEWID()) WHERE Id=@Id", user);
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.GetAsync("/api/auth/me")).StatusCode);
    }
}

internal sealed record InternalUser(long Id, string Username, string Password);

internal sealed class TenantApiHost(IsolatedTenantDatabases databases) : WebApplicationFactory<Program>
{
    /// <summary>Stands in for the tenant's SMS API in test sends (no live external call from tests).</summary>
    public HttpMessageHandler? SmsGateway { get; init; }
    public TimeProvider? Clock { get; init; }
    /// <summary>Stands in for Safaricom in M-Pesa pull tests (M22).</summary>
    public HttpMessageHandler? MpesaGateway { get; init; }
    /// <summary>Extra configuration for one test (M22 fix pass: public base URL, intake rate).</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Configure(builder);
        // The automation simulator exists only in Development; tests run as "Testing" and switch it on (a test can set it back to false).
        builder.UseSetting("Simulator:Enabled", "true");
        foreach (var (key, value) in Settings) builder.UseSetting(key, value);
    }

    private void Configure(IWebHostBuilder builder) => builder.UseEnvironment("Testing")
        .ConfigureTestServices(services => {
            if (SmsGateway is { } gateway) services.AddHttpClient<ISmsApiSender, SmsApiSender>().ConfigurePrimaryHttpMessageHandler(() => gateway);
            if (Clock is { } clock) services.AddSingleton<TimeProvider>(clock);
            if (MpesaGateway is { } mpesa) services.AddHttpClient<ISafaricomPullClient, SafaricomPullClient>().ConfigurePrimaryHttpMessageHandler(() => mpesa);
        })
        .UseSetting("ConnectionStrings:Master", databases.Master)
        .UseSetting("ConnectionStrings:TenantOne", databases.TenantA)
        .UseSetting("ConnectionStrings:TenantTwo", databases.TenantB)
        .UseSetting("ConnectionStrings:Application", "")
        .UseSetting("PaymentIntake:SafaricomBaseUrl", "https://safaricom.example.test")
        // Synthetic test-only cipher values (the real desktop values live only in server secrets).
        .UseSetting("DesktopCompatibility:SmsCipherKey", SyntheticCipherKey)
        .UseSetting("DesktopCompatibility:SmsCipherIv", SyntheticCipherIv);

    public const string SyntheticCipherKey = "synthetic-test-key-0123456789abc";
    public const string SyntheticCipherIv = "synthetic-iv-012";

    public HttpClient Client() => CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
    public async Task<InternalUser> Seed(string role, bool mirror = false)
    {
        var username = "internal-" + Guid.NewGuid().ToString("N");
        var password = Guid.NewGuid() + "!synthetic";
        var id = Random.Shared.NextInt64(1000000000, 9000000000);
        var user = new UserRecord(id, username, "", true, 0, null, Guid.NewGuid().ToString(), role);
        var hash = new PasswordHasher<UserRecord>().HashPassword(user, password);
        foreach (var connection in mirror ? new[] { databases.TenantA, databases.TenantB } : new[] { databases.TenantA })
        {
            await using var db = new SqlConnection(connection); await db.OpenAsync();
            await db.ExecuteAsync("SET IDENTITY_INSERT app.Users ON; INSERT app.Users(Id,Username,PasswordHash,SecurityStamp,RoleName) VALUES(@id,@username,@hash,@SecurityStamp,@role); SET IDENTITY_INSERT app.Users OFF;", new { id, username, hash, user.SecurityStamp, role });
        }
        return new(id, username, password);
    }

    public async Task<SessionView> Login(HttpClient client, InternalUser user, string code = "tenant-a")
    {
        await TestHost.Csrf(client);
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Username, user.Password, code));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SessionView>())!;
    }
}
