using System.Net;
using System.Net.Http.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer.Migrations;
using CristoreServicesManagement.Infrastructure.SqlServer.Platform;

namespace CristoreServicesManagement.Tests;

[Collection("Internal tenant SQL")]
public class TenantProvisioningTests(IsolatedTenantDatabases databases)
{
    private static readonly string[] AllSteps = ["Creating database…", "Building tables…", "Applying updates…", "Finishing…"];
    private static readonly InternalUser InitialPeter = new(1, "peter", "superadmin01");
    // Peter's password in the shared fixture's tenant-a once a test here has changed it (no other test in the collection signs in as peter).
    private static readonly string PeterPassword = "provisioning-" + Guid.NewGuid().ToString("N");
    private static bool peterChanged;

    private TenantApiHost Host(bool provisioning = true)
    {
        var admin = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SQL_ADMIN"));
        var settings = new Dictionary<string, string>();
        if (provisioning)
        {
            settings["ConnectionStrings:Provisioning"] = new SqlConnectionStringBuilder(admin.ConnectionString) { InitialCatalog = "master" }.ConnectionString;
            settings["ConnectionStrings:TenantTemplate"] = new SqlConnectionStringBuilder(admin.ConnectionString) { InitialCatalog = "" }.ConnectionString;
        }
        return new TenantApiHost(databases) { Settings = settings };
    }

    private static async Task<HttpClient> Peter(TenantApiHost host)
    {
        var client = host.Client();
        if (!peterChanged)
        {
            Assert.True((await host.Login(client, InitialPeter)).MustChangePassword);
            await TestHost.Csrf(client);
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest(InitialPeter.Password, PeterPassword))).StatusCode);
            peterChanged = true;
        }
        var session = await host.Login(client, InitialPeter with { Password = PeterPassword });
        Assert.True(session.Superadmin);
        await TestHost.Csrf(client);
        return client;
    }

    private string Database(string suffix) => databases.Prefix + "_" + suffix;

    private static async Task<int> DatabaseExists(string connection, string name)
    {
        await using var db = new SqlConnection(connection);
        return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.databases WHERE name=@name", new { name });
    }

    private SqlConnection Master() => new(databases.Master);

    private string In(string database) =>
        new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SQL_ADMIN")) { InitialCatalog = database }.ConnectionString;

    [InternalSqlFact]
    public async Task CreatingACompanyBuildsAReadyTenant()
    {
        await using var host = Host();
        using var peter = await Peter(host);
        var response = await peter.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput("sample-co", "Sample Refuse Co", Database("P4")));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<ProvisionResult>())!;
        Assert.Null(result.FailedStep); Assert.Null(result.Error);
        Assert.Equal(AllSteps, result.Steps);
        Assert.True(result.Tenant.Ready);
        Assert.Equal("sample-co", result.Tenant.Code);
        // No licence entered: the default one-day licence at KES 1,500 (owner 29 Dec 2026).
        Assert.Equal((CristoreServicesManagement.Domain.BusinessTime.Today(DateTimeOffset.UtcNow).AddDays(1), 1500m, 1),
            (result.Tenant.LicenceEndsOn, result.Tenant.LicenceCharge, result.Tenant.LicencePeriodMonths));

        await using var master = Master();
        var row = await master.QuerySingleAsync<(string ConnectionName, bool Enabled)>("SELECT ConnectionName, Enabled FROM platform.Tenants WHERE Code=N'sample-co'");
        Assert.Equal(("TenantTemplate:sample-co", true), row);
        await using var db = new SqlConnection(In(Database("P4")));
        Assert.Equal(SqlMigration.Embedded("Tenant").Count + 1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.SchemaJournal"));
        Assert.Equal("Sample Refuse Co", await db.ExecuteScalarAsync<string>("SELECT name FROM dbo.company_details"));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.system_code"));
        Assert.Contains((await peter.GetFromJsonAsync<PlatformTenantView[]>("/api/platform/tenants"))!, t => t.Code == "sample-co" && t.Ready);

        // The new company resolves at once (no restart, no config edit): a wrong password is 401, an unknown company 400.
        using var visitor = host.Client(); await TestHost.Csrf(visitor);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PostAsJsonAsync("/api/auth/login", new LoginRequest("peter", "wrong-password", "sample-co"))).StatusCode);
    }

    [InternalSqlFact]
    public async Task TakenNamesAreRefused()
    {
        await using var host = Host();
        using var peter = await Peter(host);
        var existingDatabase = new SqlConnectionStringBuilder(databases.TenantA).InitialCatalog;
        await using var master = Master();
        var before = await master.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM platform.Tenants");

        var database = await peter.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput("other-co", "Other Co", existingDatabase));
        Assert.Equal(HttpStatusCode.Conflict, database.StatusCode);
        Assert.Contains(existingDatabase, (await database.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);
        Assert.Equal(HttpStatusCode.Conflict, (await peter.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput("tenant-a", "Again", Database("P9")))).StatusCode);
        Assert.Equal(before, await master.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM platform.Tenants"));
        Assert.Equal(0, await DatabaseExists(databases.Master, Database("P9")));
    }

    [InternalSqlFact]
    public async Task InputIsCleanedOrRefused()
    {
        await using var host = Host();
        using var peter = await Peter(host);
        var spaced = await peter.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput("clean-co", "Clean Co", "new co"));
        Assert.Equal(HttpStatusCode.BadRequest, spaced.StatusCode);
        Assert.Contains("Database name", (await spaced.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Equal(HttpStatusCode.BadRequest, (await peter.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput("bad code!", "Bad", Database("P9")))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await peter.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput("blank-co", "  ", Database("P9")))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await peter.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput("sys-co", "System", "msdb"))).StatusCode);

        var result = (await (await peter.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput(" Clean-Co ", " Clean Co ", Database("P5")))).Content.ReadFromJsonAsync<ProvisionResult>())!;
        Assert.Equal("clean-co", result.Tenant.Code);
        Assert.Equal("Clean Co", result.Tenant.Name);
        Assert.True(result.Tenant.Ready);
    }

    [Fact]
    public void DatabaseNameDefaultsFromTheCode()
    {
        // Only the naming rule is checked: a real default-named database would fall outside the droppable test names.
        Assert.Equal("Cristore_sample_co", SqlTenantProvisioner.DefaultDatabaseName("sample-co"));
        Assert.Equal("Cristore_k2", SqlTenantProvisioner.DefaultDatabaseName("k2"));
    }

    [InternalSqlFact]
    public async Task RetryFinishesAPartlyBuiltCompany()
    {
        await using var host = Host();
        using var peter = await Peter(host);
        var name = Database("P7");
        var id = Guid.NewGuid();
        await using (var db = new SqlConnection(await databases.CreateExtraDatabaseAsync("P7")))
        {
            await db.OpenAsync();
            await new SqlDatabaseMigrator().ApplyBaselineAsync(db);
        }
        await using var master = Master();
        await master.ExecuteAsync("INSERT platform.Tenants(Id,Code,Name,ConnectionName,DatabaseServerName,DatabaseName,Enabled) VALUES(@id,N'half-co',N'Half Co',N'TenantTemplate:half-co',CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')),@name,0)", new { id, name });

        Assert.Contains((await peter.GetFromJsonAsync<PlatformTenantView[]>("/api/platform/tenants"))!, t => t.Code == "half-co" && !t.Ready);
        var response = await peter.PostAsync($"/api/platform/tenants/{id}/retry", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<ProvisionResult>())!;
        Assert.Null(result.Error);
        Assert.True(result.Tenant.Ready);
        await using var tenant = new SqlConnection(In(name));
        Assert.Equal(SqlMigration.Embedded("Tenant").Count + 1, await tenant.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.SchemaJournal"));
        Assert.Equal(0, await tenant.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM (SELECT Name FROM app.SchemaJournal GROUP BY Name HAVING COUNT(*)>1) d"));
        Assert.Equal(HttpStatusCode.NotFound, (await peter.PostAsync($"/api/platform/tenants/{Guid.NewGuid()}/retry", null)).StatusCode);
    }

    [InternalSqlFact]
    public async Task TwoCreatesForOneCodeMakeOneCompany()
    {
        await using var host = Host();
        using var one = await Peter(host);
        using var two = await Peter(host);
        var responses = await Task.WhenAll(
            one.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput("twin-co", "Twin Co", Database("P8"))),
            two.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput("twin-co", "Twin Co", Database("P8"))));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        await using var master = Master();
        Assert.Equal(1, await master.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM platform.Tenants WHERE Code=N'twin-co'"));
    }

    [InternalSqlFact]
    public async Task UnconfiguredServerRefusesCreation()
    {
        await using var host = Host(provisioning: false);
        using var peter = await Peter(host);
        var response = await peter.PostAsJsonAsync("/api/platform/tenants", new CreateTenantInput("off-co", "Off Co", Database("P9")));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Creating companies is not available on this server.", (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);
        var list = await peter.GetAsync("/api/platform/tenants");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal("off", list.Headers.GetValues("X-Provisioning").Single());
    }

    // Owner 29 Dec 2026: each company has its own licence (end date, charge, period); peter reactivates it from Companies.
    [InternalSqlFact]
    public async Task PeterRenewsACompanyLicenceWithHistory()
    {
        await using var host = Host();
        using var peter = await Peter(host);
        var tenantB = databases.TenantBId;
        var endsOn = DateTime.Today.AddMonths(3);
        try
        {
            var response = await peter.PostAsJsonAsync($"/api/platform/tenants/{tenantB}/licence", new LicenceInput(endsOn, 2500, 3, " Paid Jan to Mar "));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var view = (await response.Content.ReadFromJsonAsync<PlatformTenantView>())!;
            Assert.Equal((endsOn, 2500m, 3), (view.LicenceEndsOn, view.LicenceCharge, view.LicencePeriodMonths));
            Assert.Contains((await peter.GetFromJsonAsync<PlatformTenantView[]>("/api/platform/tenants"))!, t => t.Id == tenantB && t.LicenceEndsOn == endsOn);

            var second = endsOn.AddMonths(3);
            Assert.Equal(HttpStatusCode.OK, (await peter.PostAsJsonAsync($"/api/platform/tenants/{tenantB}/licence", new LicenceInput(second, 2600, 3, null))).StatusCode);
            var history = (await peter.GetFromJsonAsync<LicenceHistoryView[]>($"/api/platform/tenants/{tenantB}/licence-history"))!;
            Assert.Equal(2, history.Length);
            // Newest first.
            Assert.Equal((endsOn, second, 2600m, "peter"), (history[0].OldEndsOn, history[0].NewEndsOn, history[0].Charge, history[0].RecordedBy));
            Assert.Equal(((DateTime?)null, endsOn, "Paid Jan to Mar"), (history[1].OldEndsOn, history[1].NewEndsOn, history[1].Note));

            Assert.Equal(HttpStatusCode.BadRequest, (await peter.PostAsJsonAsync($"/api/platform/tenants/{tenantB}/licence", new LicenceInput(second, 0, 3, null))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await peter.PostAsJsonAsync($"/api/platform/tenants/{tenantB}/licence", new LicenceInput(second, 100, 0, null))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await peter.PostAsJsonAsync($"/api/platform/tenants/{Guid.NewGuid()}/licence", new LicenceInput(second, 100, 1, null))).StatusCode);
        }
        finally
        {
            await TestLicence.Set(databases.Master, tenantB, null);
        }
    }

    [InternalSqlFact]
    public async Task PeterReactivatesEvenWhenHisOwnCompanyHasExpired()
    {
        await using var host = Host();
        using var peter = await Peter(host);
        var tenantA = databases.TenantAId;
        await TestLicence.Set(databases.Master, tenantA, DateTime.Today.AddDays(-2));
        try
        {
            var response = await peter.PostAsJsonAsync($"/api/platform/tenants/{tenantA}/licence", new LicenceInput(DateTime.Today.AddMonths(1), 1500, 1, "Reactivated"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Active", (await peter.GetFromJsonAsync<LicenceView>("/api/licence"))!.State);
        }
        finally { await TestLicence.Set(databases.Master, tenantA, null); }
    }

    [InternalSqlFact]
    public async Task OthersCannotRenewLicences()
    {
        var (host, client) = await M12.SignIn(databases);
        await using var _ = host;
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/api/platform/tenants/{databases.TenantAId}/licence",
            new LicenceInput(DateTime.Today.AddYears(1), 100, 12, null))).StatusCode);
    }

    [InternalSqlFact]
    public async Task ANewCompanyCanStartWithItsLicence()
    {
        await using var host = Host();
        using var peter = await Peter(host);
        var endsOn = DateTime.Today.AddMonths(1);
        var result = (await (await peter.PostAsJsonAsync("/api/platform/tenants",
            new CreateTenantInput("lic-co", "Licensed Co", Database("P6"), endsOn, 1800, 1))).Content.ReadFromJsonAsync<ProvisionResult>())!;
        Assert.True(result.Tenant.Ready);
        Assert.Equal((endsOn, 1800m, 1), (result.Tenant.LicenceEndsOn, result.Tenant.LicenceCharge, result.Tenant.LicencePeriodMonths));
        Assert.Single((await peter.GetFromJsonAsync<LicenceHistoryView[]>($"/api/platform/tenants/{result.Tenant.Id}/licence-history"))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await peter.PostAsJsonAsync("/api/platform/tenants",
            new CreateTenantInput("lic-bad", "Bad Licence", Database("P9"), endsOn, -5, 1))).StatusCode);
    }
}
