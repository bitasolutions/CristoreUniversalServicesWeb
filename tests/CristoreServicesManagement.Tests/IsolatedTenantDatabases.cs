using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

public sealed class InternalSqlFactAttribute : FactAttribute
{
    public InternalSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SQL_ADMIN")))
            Skip = "Set CRISTORE_INTERNAL_SQL_ADMIN to explicitly authorize creation of fresh isolated internal databases.";
    }
}

[CollectionDefinition("Internal tenant SQL", DisableParallelization = true)]
public sealed class InternalTenantCollection : ICollectionFixture<IsolatedTenantDatabases>;

public sealed class IsolatedTenantDatabases : IAsyncLifetime
{
    private readonly string prefix = "CristoreServicesManagement_Internal_" + Guid.NewGuid().ToString("N")[..12];
    public string Master { get; private set; } = "";
    public string TenantA { get; private set; } = "";
    public string TenantB { get; private set; } = "";
    public string ServerName { get; private set; } = "";
    public Guid TenantAId { get; } = Guid.NewGuid();
    public Guid TenantBId { get; } = Guid.NewGuid();
    public static string Root
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
            return directory?.FullName ?? Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SOURCE_ROOT") ?? throw new InvalidOperationException("Set CRISTORE_INTERNAL_SOURCE_ROOT to the workspace.");
        }
    }

    public async Task InitializeAsync()
    {
        var admin = Environment.GetEnvironmentVariable("CRISTORE_INTERNAL_SQL_ADMIN");
        if (string.IsNullOrWhiteSpace(admin)) return;
        var settings = new SqlConnectionStringBuilder(admin);
        if (!settings.IntegratedSecurity || settings.DataSource is not ("localhost" or "." or "(local)"))
            throw new InvalidOperationException("Internal fixtures require explicitly configured local Windows authentication.");
        settings.InitialCatalog = "master";
        await using var db = new SqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        ServerName = await db.QuerySingleAsync<string>("SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName'))");
        var connections = new List<string>();
        foreach (var suffix in new[] { "Master", "A", "B" })
        {
            var name = prefix + "_" + suffix;
            if (!Regex.IsMatch(name, "^CristoreServicesManagement_Internal_[a-f0-9]{12}_(Master|A|B)$")) throw new InvalidOperationException("Unsafe test database name.");
            await db.ExecuteAsync($"CREATE DATABASE [{name}]");
            settings.InitialCatalog = name;
            connections.Add(settings.ConnectionString);
        }
        (Master, TenantA, TenantB) = (connections[0], connections[1], connections[2]);
        await Script(Master, "database/migrations/sqlserver/master/0001_tenant_registry.sql");
        // Reproduce the owner's failure on the original migration before applying the correction.
        await using var master = new SqlConnection(Master);
        var error = await Assert.ThrowsAsync<SqlException>(() => Register(master, TenantAId, "tenant-a", "TenantOne", TenantA));
        Assert.Equal(547, error.Number);
        await Script(Master, "database/migrations/sqlserver/master/0002_fix_tenant_code_validation.sql");
        await Script(Master, "database/migrations/sqlserver/master/0002_fix_tenant_code_validation.sql");
        await Register(master, TenantAId, "tenant-a", "TenantOne", TenantA);
        await Register(master, TenantBId, "tenant-b", "TenantTwo", TenantB);
        foreach (var connection in new[] { TenantA, TenantB })
        {
            await Script(connection, "database/universal/001_web_foundation.sql");
            await Script(connection, "database/universal/002_web_roles.sql");
            await Script(connection, "database/universal/003_protected_administrator.sql");
            await using (var tenant = new SqlConnection(connection)) await tenant.ExecuteAsync(DesktopEstateTable);
            await Script(connection, "database/universal/004_estate_runtime_access.sql");
        }
    }

    // Synthetic copy of the canonical desktop dbo.estate definition, as inspected read-only in the
    // universal tenant (column types, default, PK and both unique indexes). No production rows are copied.
    public const string DesktopEstateTable = """
        CREATE TABLE dbo.estate (
         id int IDENTITY(1,1) NOT NULL CONSTRAINT primary9 PRIMARY KEY,
         estate_no varchar(5) NOT NULL, estate varchar(255) NOT NULL,
         start_no int NOT NULL DEFAULT ((1)), charges decimal(15,2) NOT NULL);
        CREATE UNIQUE INDEX estate_no_unique ON dbo.estate(estate_no);
        CREATE UNIQUE INDEX estate_unique ON dbo.estate(estate);
        """;

    private Task<int> Register(SqlConnection db, Guid id, string code, string key, string connection) => db.ExecuteAsync(
        "INSERT platform.Tenants(Id,Code,Name,ConnectionName,DatabaseServerName,DatabaseName,Enabled) VALUES(@id,@code,@code,@key,@ServerName,@database,1)",
        new { id, code, key, ServerName, database = new SqlConnectionStringBuilder(connection).InitialCatalog });

    public static async Task Script(string connection, string relativePath)
    {
        var name = new SqlConnectionStringBuilder(connection).InitialCatalog;
        if (!name.StartsWith("CristoreServicesManagement_Internal_", StringComparison.Ordinal)) throw new InvalidOperationException("Internal database required.");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(Root, relativePath));
        foreach (var batch in Regex.Split(sql, @"^\s*GO\s*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch)) await db.ExecuteAsync(batch);
    }

    // Retain isolated fixtures for inspection. Never drop a database/table or erase evidence automatically.
    public Task DisposeAsync() => Task.CompletedTask;
}
