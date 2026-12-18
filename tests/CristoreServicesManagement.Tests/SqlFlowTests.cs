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

namespace CristoreServicesManagement.Tests;

public sealed class SqlFactAttribute : FactAttribute
{
    public SqlFactAttribute() { if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CRISTORE_TEST_CONNECTION"))) Skip = "Set CRISTORE_TEST_CONNECTION to the isolated migrated SQL Server database."; }
}

public class SqlFlowTests
{
    [SqlFact]
    public async Task LoginEstateCustomerAndAuditedCreditOpening()
    {
        await using var host = new TestHost(); await host.Seed();
        using var client = host.Client();
        await host.Login(client);
        var estateResponse = await client.PostAsJsonAsync("/api/estates", new EstateInput(Guid.NewGuid().ToString("N")[..20], "Test estate", 150));
        Assert.Equal(HttpStatusCode.Created, estateResponse.StatusCode);
        var estate = (await estateResponse.Content.ReadFromJsonAsync<EstateView>())!;
        var input = new CustomerInput(estate.Id, "Synthetic customer", "test contact", DateTime.Today, -75.25m, DateTime.Today, "KES", "Credit opening test");
        var response = await client.PostAsJsonAsync("/api/customers", input);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var customer = (await response.Content.ReadFromJsonAsync<CustomerView>())!;
        var detail = (await client.GetFromJsonAsync<CustomerDetail>($"/api/customers/{customer.Id}"))!;
        Assert.Equal(-75.25m, detail.Opening.Amount); Assert.Equal(host.Username, detail.Opening.Actor);
        Assert.Equal("Synthetic test fixture", detail.Opening.Provenance);
        Assert.False(string.IsNullOrWhiteSpace(detail.Opening.CorrelationId));
        await using var db = host.Database();
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityType=N'Customer' AND EntityId=@Id AND ActorId=@actor", new { customer.Id, actor = host.UserId }));
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }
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
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/estates", new EstateInput("DENIED", "Denied", 10))).StatusCode);
        await db.ExecuteAsync("UPDATE app.Users SET Enabled=0 WHERE Id=@id", new { id = host.UserId });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }
    [SqlFact]
    public async Task FiveBadPasswordsLockTheAccount()
    {
        await using var host = new TestHost(); await host.Seed(); using var client = host.Client(); await TestHost.Csrf(client);
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(host.Username, "bad"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(host.Username, host.Password))).StatusCode);
        await using var db = host.Database();
        Assert.Equal(5, await db.QuerySingleAsync<int>("SELECT FailedAttempts FROM app.Users WHERE Id=@id", new { id = host.UserId }));
    }
    [SqlFact]
    public async Task CustomerAndOpeningRollBackWhenAuditInsertFails()
    {
        await using var host = new TestHost(); await host.Seed();
        var store = new SqlApplicationStore(host.Connection, TimeProvider.System);
        var estate = await store.CreateEstate(new(Guid.NewGuid().ToString("N")[..20], "Rollback estate", 1), new(host.UserId, "setup"), default);
        var name = Guid.NewGuid().ToString();
        await Assert.ThrowsAsync<SqlException>(() => store.CreateCustomer(new(estate.Id, name, "test", DateTime.Today, 0, DateTime.Today, "KES", "Rollback fixture"), new(host.UserId, new string('x', 101)), default));
        await using var db = host.Database();
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.Customers WHERE Name=@name", new { name }));
    }
    [SqlFact]
    public async Task ConcurrentRegistrationsGetUniqueAccountsAndAllOpeningSignsPersist()
    {
        await using var host = new TestHost(); await host.Seed();
        var store = new SqlApplicationStore(host.Connection, TimeProvider.System);
        var actor = new Actor(host.UserId, "concurrency-test");
        var estate = await store.CreateEstate(new(Guid.NewGuid().ToString("N")[..20], "Concurrency estate", 10), actor, default);
        var customers = await Task.WhenAll(new[] { -10m, 0m, 100m }.Select(amount => store.CreateCustomer(new(estate.Id, "Synthetic fixture", "test", DateTime.Today, amount, DateTime.Today, "KES", "Sign fixture"), actor, default)));
        Assert.Equal(3, customers.Select(c => c.AccountNumber).Distinct().Count());
        var amounts = new List<decimal>();
        foreach (var customer in customers) amounts.Add((await store.Customer(customer.Id, default))!.Opening.Amount);
        Assert.Equal(new[] { -10m, 0m, 100m }, amounts.OrderBy(x => x));
        await Assert.ThrowsAsync<SqlException>(() => store.CreateEstate(new(estate.Code, "Duplicate", 10), actor, default));
    }
}

internal sealed class TestHost : WebApplicationFactory<Program>
{
    public string Connection { get; } = Environment.GetEnvironmentVariable("CRISTORE_TEST_CONNECTION")!;
    public string Username { get; } = "test-" + Guid.NewGuid().ToString("N");
    public string Password { get; } = Guid.NewGuid() + "!synthetic";
    public long UserId { get; private set; }
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("ConnectionStrings:Application", Connection).UseEnvironment("Testing");
    public SqlConnection Database()
    {
        if (!new SqlConnectionStringBuilder(Connection).InitialCatalog.Equals("CristoreServicesManagement_Test", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Isolated test database required.");
        return new(Connection);
    }
    public HttpClient Client() => CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
    public async Task Seed()
    {
        await using var db = Database();
        var user = new UserRecord(0, Username, "", true, 0, null, Guid.NewGuid().ToString());
        var hash = new PasswordHasher<UserRecord>().HashPassword(user, Password);
        UserId = await db.QuerySingleAsync<long>("INSERT app.Users(Username,PasswordHash,SecurityStamp) OUTPUT INSERTED.Id VALUES(@Username,@hash,@SecurityStamp)", new { Username, hash, user.SecurityStamp });
        foreach (var p in Permissions.All) await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@id,@p)", new { id = UserId, p });
    }
    public async Task Login(HttpClient client)
    {
        await Csrf(client);
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(Username, Password));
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
