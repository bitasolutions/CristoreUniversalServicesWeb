using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;

namespace CristoreServicesManagement.Tests;

public sealed class SqlFactAttribute : FactAttribute
{
    public SqlFactAttribute() { if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SQL_ADMIN"))) Skip = "Set CRISTORE_INTERNAL_SQL_ADMIN to create fresh isolated internal databases."; }
}

public class SqlFlowTests
{
    [SqlFact]
    public async Task UnsafeLoginWithoutCsrfAndAnonymousReadsAreRejected()
    {
        await using var host = new TestHost(); using var client = host.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/estates")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("unknown", "bad"))).StatusCode);
    }
    [SqlFact]
    public async Task PermissionChangesAndDisabledUsersInvalidateAccess()
    {
        await using var host = new TestHost(); await host.Seed(); using var client = host.Client(); await host.Login(client);
        await using var db = host.Database();
        await db.ExecuteAsync("DELETE app.UserPermissions WHERE UserId=@id AND Permission=N'estates.write'", new { id = host.UserId });
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/estates", new EstateInput("DENY", "DENIED", 1, 10))).StatusCode);
        await db.ExecuteAsync("UPDATE app.Users SET Enabled=0 WHERE Id=@id", new { id = host.UserId });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }
    [SqlFact]
    public async Task FiveBadPasswordsLockTheAccount()
    {
        await using var host = new TestHost(); await host.Seed(); using var client = host.Client(); await TestHost.Csrf(client);
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(host.Username, "bad", "tenant-a"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(host.Username, host.Password, "tenant-a"))).StatusCode);
        await using var db = host.Database();
        Assert.Equal(5, await db.QuerySingleAsync<int>("SELECT FailedAttempts FROM app.Users WHERE Id=@id", new { id = host.UserId }));
    }
}

internal sealed class TestHost : WebApplicationFactory<Program>
{
    private static readonly Lazy<Task<IsolatedTenantDatabases>> Fixtures = new(async () =>
    {
        var databases = new IsolatedTenantDatabases(); await databases.InitializeAsync();
        // Shared for the whole test run: drop when the test process exits.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => databases.DisposeAsync().GetAwaiter().GetResult();
        return databases;
    });
    private readonly IsolatedTenantDatabases databases = Fixtures.Value.GetAwaiter().GetResult();
    public string Connection => databases.TenantA;
    public string Username { get; } = "test-" + Guid.NewGuid().ToString("N");
    public string Password { get; } = Guid.NewGuid() + "!synthetic";
    public long UserId { get; private set; }
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Testing")
        .UseSetting("ConnectionStrings:Master", databases.Master)
        .UseSetting("ConnectionStrings:TenantOne", databases.TenantA)
        .UseSetting("ConnectionStrings:TenantTwo", databases.TenantB)
        .UseSetting("ConnectionStrings:Application", "");
    public SqlConnection Database()
    {
        if (!new SqlConnectionStringBuilder(Connection).InitialCatalog.StartsWith("CristoreServicesManagement_Internal_", StringComparison.Ordinal)) throw new InvalidOperationException("Fresh isolated internal database required.");
        return new(Connection);
    }
    public async Task<SqlApplicationStore> Store()
    {
        var settings = new TenantConnectionSettings(name => name switch { "Master" => databases.Master, "TenantOne" => databases.TenantA, "TenantTwo" => databases.TenantB, _ => null });
        var registry = new SqlTenantRegistry(settings); var accessor = new TenantContextAccessor();
        await new TenantContextResolver(registry, accessor).ResolveByCodeAsync("tenant-a", default);
        return new(new SqlTenantConnectionFactory(registry, accessor, settings), TimeProvider.System);
    }
    public HttpClient Client() => CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
    public async Task Seed()
    {
        await using var db = Database();
        var user = new UserRecord(0, Username, "", true, 0, null, Guid.NewGuid().ToString());
        var hash = new PasswordHasher<UserRecord>().HashPassword(user, Password);
        // Permissions come only from the individual grants below (the built-in User role now carries defaults).
        UserId = await db.QuerySingleAsync<long>("INSERT app.Users(Username,PasswordHash,SecurityStamp,RoleName) OUTPUT INSERTED.Id VALUES(@Username,@hash,@SecurityStamp,@role)", new { Username, hash, user.SecurityStamp, role = IsolatedTenantDatabases.NoPermissionRole });
        foreach (var p in Permissions.All) await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@id,@p)", new { id = UserId, p });
    }
    public async Task Login(HttpClient client)
    {
        await Csrf(client);
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(Username, Password, "tenant-a"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Csrf(client);
    }
    public static async Task Csrf(HttpClient client)
    {
        var result = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/auth/csrf");
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", result.GetProperty("token").GetString());
    }
}
