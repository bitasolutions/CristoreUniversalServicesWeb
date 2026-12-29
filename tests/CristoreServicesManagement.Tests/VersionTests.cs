using System.Net.Http.Json;
using System.Text.Json;

namespace CristoreServicesManagement.Tests;

// v3 (the WinForms app was v2): one version number in version.json, reported by the API without signing in.
[Collection("Internal tenant SQL")]
public sealed class VersionTests(IsolatedTenantDatabases databases)
{
    private sealed record VersionView(string Version);

    [InternalSqlFact]
    public async Task ApiReportsTheVersionFromVersionJson()
    {
        var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(IsolatedTenantDatabases.Root, "version.json"))).RootElement.GetProperty("version").GetString();
        await using var host = new TenantApiHost(databases);
        using var client = host.Client();
        var view = await client.GetFromJsonAsync<VersionView>("/api/version");
        Assert.Equal(expected, view!.Version);
        Assert.StartsWith("3.", view.Version);
    }
}
