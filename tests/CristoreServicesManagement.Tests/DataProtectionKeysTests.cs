namespace CristoreServicesManagement.Tests;

// IIS: the sign-in cookie and CSRF tokens are encrypted with ASP.NET data-protection keys. With DataProtection:KeysPath set,
// the keys are kept in that folder, so an app-pool recycle or restart does not sign everyone out.
[Collection("Internal tenant SQL")]
public sealed class DataProtectionKeysTests(IsolatedTenantDatabases databases)
{
    [InternalSqlFact]
    public async Task KeysAreKeptInTheConfiguredFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cristore-keys-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using (var host = new TenantApiHost(databases) { Settings = new Dictionary<string, string> { ["DataProtection:KeysPath"] = folder } })
            {
                using var client = host.Client();
                (await client.GetAsync("/api/auth/csrf")).EnsureSuccessStatusCode();
            }
            Assert.NotEmpty(Directory.GetFiles(folder, "key-*.xml"));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
