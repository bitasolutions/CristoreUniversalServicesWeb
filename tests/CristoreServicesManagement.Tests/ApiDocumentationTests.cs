using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CristoreServicesManagement.Tests;

public class ApiDocumentationTests
{
    [Fact]
    public async Task LivenessWorksWithoutDatabaseAndReadinessFailsSafely()
    {
        await using var host = new DocumentationHost("Production");
        using var client = host.CreateClient(new() { BaseAddress = new("https://localhost") });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal("alive", (await client.GetFromJsonAsync<JsonElement>("/health/live")).GetProperty("status").GetString());
        var readiness = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readiness.StatusCode);
        var body = await readiness.Content.ReadAsStringAsync();
        Assert.Contains("Unhealthy", body); Assert.DoesNotContain("ConnectionStrings", body);
        Assert.DoesNotContain("password", body, StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public async Task DevelopmentSwaggerListsBusinessRoutesAndIncludesCsrfSupport()
    {
        await using var host = new DocumentationHost("Development");
        using var client = host.CreateClient(new() { BaseAddress = new("https://localhost") });
        var schema = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        var paths = schema.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/auth/login", out _));
        Assert.True(paths.TryGetProperty("/api/estates", out _));
        Assert.True(paths.TryGetProperty("/api/customers", out _));
        var html = await client.GetStringAsync("/swagger/index.html");
        Assert.Contains("swagger-ui", html);
        var script = await client.GetStringAsync("/swagger/index.js");
        Assert.Contains("X-CSRF-TOKEN", script); Assert.Contains("/api/auth/csrf", script);
    }
    [Fact]
    public async Task ProductionDoesNotExposeSwagger()
    {
        await using var host = new DocumentationHost("Production");
        using var client = host.CreateClient(new() { BaseAddress = new("https://localhost") });
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/v1/swagger.json")).StatusCode);
    }
    [SqlFact]
    public async Task ReadinessIsHealthyWithMigratedTestDatabase()
    {
        await using var host = new TestHost(); using var client = host.Client();
        var response = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
    }
}

internal sealed class DocumentationHost(string environment) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment(environment).UseSetting("ConnectionStrings:Application", "").UseSetting("DevelopmentMigrations:Enabled", "false");
}
