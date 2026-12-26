using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Api.Tenancy;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer.Migrations;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace CristoreServicesManagement.Tests;

public class DevelopmentMigrationTests
{
    [Theory]
    [InlineData("Development", true, true)]
    [InlineData("Development", false, false)]
    [InlineData("Production", true, false)]
    [InlineData("Staging", true, false)]
    [InlineData("Testing", true, false)]
    public void StartupDdlRequiresDevelopmentAndEnabledFlag(string environment, bool enabled, bool expected)
    {
        var host = new HostApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = environment, DisableDefaults = true });
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DevelopmentMigrations:Enabled"] = enabled.ToString() }).Build();
        Assert.Equal(expected, DevelopmentMigrationExtensions.ShouldRun(host.Environment, configuration));
    }

    [InternalSqlFact]
    public async Task StartupUpgradesBothTenantsBeforeLoginAndConcurrentReplaysDoNotChangeJournals()
    {
        await using var targets = await Targets.Create();
        // Resources must preserve the bytes already tracked by the operator runner.
        foreach (var script in SqlMigration.Embedded("Tenant"))
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(IsolatedTenantDatabases.Root, "database/universal", script.Name)), script.Bytes);

        await using (var host = new MigrationHost(targets))
        {
            using var client = host.Client();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
            foreach (var connection in new[] { targets.A, targets.B })
            {
                await using var db = new SqlConnection(connection);
                Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.Users WHERE Username=N'peter' AND MustChangePassword=1 AND IsProtectedAdministrator=1"));
                Assert.Equal(SqlMigration.Embedded("Tenant").Count(), await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.SchemaJournal"));
                Assert.Equal(100, await db.QuerySingleAsync<int>("SELECT COL_LENGTH(N'app.Users',N'RoleName')"));
            }
            var user = new UserRecord(0, "internal-login", "", true, 0, null, Guid.NewGuid().ToString());
            var password = Guid.NewGuid().ToString();
            var hash = new PasswordHasher<UserRecord>().HashPassword(user, password);
            await using var a = new SqlConnection(targets.A);
            await a.ExecuteAsync("INSERT app.Users(Username,PasswordHash,SecurityStamp) VALUES(@Username,@hash,@SecurityStamp)", new { user.Username, hash, user.SecurityStamp });
            await TestHost.Csrf(client);
            var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Username, password, "tenant-a"));
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            Assert.Equal("user", (await login.Content.ReadFromJsonAsync<SessionView>())!.Role);
        }
        var before = await Snapshot(targets.A);
        await Task.WhenAll(Task.Run(async () => { await using var host = new MigrationHost(targets); using var client = host.Client(); Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode); }),
            Task.Run(async () => { await using var host = new MigrationHost(targets); using var client = host.Client(); Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode); }));
        Assert.Equal(before, await Snapshot(targets.A));

        // A changed applied hash must stop startup rather than quietly accepting drift.
        await using var dbA = new SqlConnection(targets.A);
        await dbA.ExecuteAsync("UPDATE app.SchemaJournal SET Checksum=REPLICATE('0',64) WHERE Name=N'002_web_roles.sql'");
        await using var badHost = new MigrationHost(targets);
        var failure = Assert.ThrowsAny<Exception>(() => badHost.Client());
        Assert.Contains("has changed", failure.ToString());
    }

    [InternalSqlFact]
    public async Task FailedRoleUpgradeRollsBackAndDoesNotRecordSuccess()
    {
        await using var targets = await Targets.Create();
        await IsolatedTenantDatabases.Script(targets.A, "database/universal/001_web_foundation.sql");
        var baseline = SqlMigration.Embedded("Tenant").Single(s => s.Name == "001_web_foundation.sql");
        await using var db = new SqlConnection(targets.A); await db.OpenAsync();
        await db.ExecuteAsync("CREATE TABLE app.SchemaJournal(Name nvarchar(255) PRIMARY KEY,Checksum char(64) NOT NULL,AppliedUtc datetime2 NOT NULL); INSERT app.SchemaJournal VALUES(@Name,@Checksum,SYSUTCDATETIME()); ALTER TABLE app.Users ADD RoleName nvarchar(50) NOT NULL DEFAULT N'bad-role'; INSERT app.Users(Username,PasswordHash,SecurityStamp) VALUES(N'fixture',N'not-a-credential',CONVERT(nvarchar(36),NEWID()));", new { baseline.Name, baseline.Checksum });
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlDatabaseMigrator().ApplyTenantAsync(db));
        Assert.Contains("002_web_roles.sql", exception.Message);
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.SchemaJournal WHERE Name=N'002_web_roles.sql'"));
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.check_constraints WHERE name=N'CK_WebUsers_RoleName'"));
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.Users"));
    }

    // 26 December 2026: 023 was edited after the Development tenants had applied it, so the API refused to start.
    // 023 must stay exactly as applied (this checksum is in their journals); its later changes live in 026.
    [InternalSqlFact]
    public async Task TenantThatAppliedOriginal023UpgradesThrough026()
    {
        const string applied023 = "0C6E0067B8DB3F320696D475635C8B4BF8BD35990F027916CBB4BC94D7F7B3F2";
        Assert.Equal(applied023, SqlMigration.Embedded("Tenant").Single(s => s.Name == "023_payment_intake.sql").Checksum);

        await using var targets = await Targets.Create();
        await IsolatedTenantDatabases.Script(targets.A, "database/migrations/001_foundation.sql");
        var original = SqlMigration.Embedded("Legacy").Single();
        await using var db = new SqlConnection(targets.A); await db.OpenAsync();
        await db.ExecuteAsync("CREATE TABLE dbo.SchemaJournal(Name nvarchar(255) PRIMARY KEY,Checksum char(64) NOT NULL,AppliedUtc datetime2 NOT NULL); INSERT dbo.SchemaJournal VALUES(@Name,@Checksum,'2020-01-01');", new { original.Name, original.Checksum });
        await new SqlDatabaseMigrator().ApplyTenantAsync(db);
        // The Development tenants' state: original 023 applied, nothing after it.
        await db.ExecuteAsync("IF COL_LENGTH(N'dbo.payment_inbox', N'nextattemptutc') IS NOT NULL ALTER TABLE dbo.payment_inbox DROP COLUMN nextattemptutc; DELETE dbo.SchemaJournal WHERE Name > N'023_payment_intake.sql';");

        await new SqlDatabaseMigrator().ApplyTenantAsync(db);
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH(N'dbo.payment_inbox', N'nextattemptutc')"));
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.SchemaJournal WHERE Name=N'026_payment_intake_retry.sql'"));
    }

    private static async Task<string[]> Snapshot(string connection)
    {
        await using var db = new SqlConnection(connection);
        return (await db.QueryAsync<string>("SELECT Name+N'|'+Checksum+N'|'+CONVERT(nvarchar(33),AppliedUtc,126) FROM app.SchemaJournal ORDER BY Name")).ToArray();
    }

    [InternalSqlFact]
    public async Task LegacyJournalIsPreservedAndUnmanagedWebSchemaIsRejected()
    {
        await using var targets = await Targets.Create();
        await IsolatedTenantDatabases.Script(targets.A, "database/migrations/001_foundation.sql");
        var original = SqlMigration.Embedded("Legacy").Single();
        await using var legacy = new SqlConnection(targets.A); await legacy.OpenAsync();
        await legacy.ExecuteAsync("CREATE TABLE dbo.SchemaJournal(Name nvarchar(255) PRIMARY KEY,Checksum char(64) NOT NULL,AppliedUtc datetime2 NOT NULL); INSERT dbo.SchemaJournal VALUES(@Name,@Checksum,'2020-01-01');", new { original.Name, original.Checksum });
        await new SqlDatabaseMigrator().ApplyTenantAsync(legacy);
        Assert.Equal(SqlMigration.Embedded("Tenant").Count(), await legacy.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.SchemaJournal"));
        Assert.Equal(new DateTime(2020, 1, 1), await legacy.QuerySingleAsync<DateTime>("SELECT AppliedUtc FROM dbo.SchemaJournal WHERE Name=N'001_foundation.sql'"));
        Assert.Equal(original.Checksum, await legacy.QuerySingleAsync<string>("SELECT Checksum FROM dbo.SchemaJournal WHERE Name=N'001_foundation.sql'"));
        Assert.Equal(0, await legacy.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE object_id=OBJECT_ID(N'app.SchemaJournal')"));

        await using var unmanaged = new SqlConnection(targets.B); await unmanaged.OpenAsync();
        await unmanaged.ExecuteAsync("CREATE SCHEMA app AUTHORIZATION dbo;");
        await unmanaged.ExecuteAsync("CREATE TABLE app.ExternalObject(Id int NOT NULL);");
        Assert.Contains("unmanaged", (await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlDatabaseMigrator().ApplyTenantAsync(unmanaged))).Message);
        Assert.Equal(0, await unmanaged.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE object_id=OBJECT_ID(N'app.SchemaJournal')"));
    }

    private sealed class MigrationHost(Targets targets) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Development")
            .UseSetting("DevelopmentMigrations:Enabled", "true")
            .UseSetting("ConnectionStrings:Master", targets.Master)
            .UseSetting("ConnectionStrings:TenantOne", targets.A)
            .UseSetting("ConnectionStrings:TenantTwo", targets.B);
        public HttpClient Client() => CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
    }

    private sealed record Targets(string Prefix, string Master, string A, string B) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await InternalDatabases.DropAsync(Prefix);

        public static async Task<Targets> Create()
        {
            var settings = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SQL_ADMIN"));
            if (!settings.IntegratedSecurity || settings.DataSource != "localhost") throw new InvalidOperationException("Local explicit internal fixtures only.");
            settings.InitialCatalog = "master";
            await using var admin = new SqlConnection(settings.ConnectionString); await admin.OpenAsync();
            var prefix = "CristoreServicesManagement_Internal_" + Guid.NewGuid().ToString("N")[..12];
            try
            {
                var connections = new List<string>();
                foreach (var suffix in new[] { "Master", "A", "B" })
                {
                    var name = prefix + "_" + suffix;
                    await admin.ExecuteAsync($"CREATE DATABASE [{name}]");
                    settings.InitialCatalog = name; connections.Add(settings.ConnectionString);
                }
                var targets = new Targets(prefix, connections[0], connections[1], connections[2]);
                await using var master = new SqlConnection(targets.Master); await master.OpenAsync();
                await new SqlDatabaseMigrator().ApplyMasterAsync(master);
                var server = await master.QuerySingleAsync<string>("SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName'))");
                foreach (var (code, key, connection) in new[] { ("tenant-a", "TenantOne", targets.A), ("tenant-b", "TenantTwo", targets.B) })
                    await master.ExecuteAsync("INSERT platform.Tenants(Id,Code,Name,ConnectionName,DatabaseServerName,DatabaseName,Enabled) VALUES(NEWID(),@code,@code,@key,@server,@database,1)", new { code, key, server, database = new SqlConnectionStringBuilder(connection).InitialCatalog });
                return targets;
            }
            catch
            {
                await InternalDatabases.DropAsync(prefix);
                throw;
            }
        }
    }
}
