namespace CristoreServicesManagement.Tests;

// IIS hosting: the browser app may be served from another host (as the salon is). Only the configured origins may call the API,
// with the sign-in cookie, the CSRF header and the tenant header.
[Collection("Internal tenant SQL")]
public sealed class CorsTests(IsolatedTenantDatabases databases)
{
    private const string Allowed = "https://services.cristoreapps.com";

    private static HttpRequestMessage Preflight(string origin) => new(HttpMethod.Options, "/api/auth/login")
    {
        Headers =
        {
            { "Origin", origin },
            { "Access-Control-Request-Method", "POST" },
            { "Access-Control-Request-Headers", "content-type,x-csrf-token,x-tenant-code" }
        }
    };

    [InternalSqlFact]
    public async Task OnlyConfiguredOriginsMayCallTheApiWithCredentials()
    {
        await using var host = new TenantApiHost(databases) { Settings = new Dictionary<string, string> { ["Cors:AllowedOrigins:0"] = Allowed } };
        using var client = host.Client();

        var ok = await client.SendAsync(Preflight(Allowed));
        Assert.Equal(Allowed, Assert.Single(ok.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Equal("true", Assert.Single(ok.Headers.GetValues("Access-Control-Allow-Credentials")));
        var headers = string.Join(",", ok.Headers.GetValues("Access-Control-Allow-Headers")).ToLowerInvariant();
        Assert.Contains("x-csrf-token", headers);
        Assert.Contains("x-tenant-code", headers);

        var other = await client.SendAsync(Preflight("https://evil.example.com"));
        Assert.False(other.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [InternalSqlFact]
    public async Task WithoutConfiguredOriginsNoCrossOriginCallIsAllowed()
    {
        await using var host = new TenantApiHost(databases);
        using var client = host.Client();
        Assert.False((await client.SendAsync(Preflight(Allowed))).Headers.Contains("Access-Control-Allow-Origin"));
    }
}
