using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

[Collection("Internal tenant SQL")]
public sealed class TenantRoutingSqlTests(IsolatedTenantDatabases databases)
{
    private TenantConnectionSettings Settings(bool wrongDatabase = false) => new(name => name switch
    {
        "Master" => databases.Master,
        "TenantOne" => wrongDatabase ? databases.TenantB : databases.TenantA,
        "TenantTwo" => databases.TenantB,
        _ => null
    });

    [InternalSqlFact]
    public async Task RealSql2014SeparatesTargetsAndRejectsWrongConfiguredDatabase()
    {
        foreach (var (code, expected) in new[] { ("tenant-a", databases.TenantA), ("tenant-b", databases.TenantB) })
        {
            var settings = Settings();
            var registry = new SqlTenantRegistry(settings);
            var accessor = new TenantContextAccessor();
            await new TenantContextResolver(registry, accessor).ResolveByCodeAsync(code, default);
            await using var connection = await new SqlTenantConnectionFactory(registry, accessor, settings).OpenAsync(default);
            Assert.Equal(new SqlConnectionStringBuilder(expected).InitialCatalog, connection.Database);
        }
        var invalid = Settings(true);
        var invalidRegistry = new SqlTenantRegistry(invalid);
        var invalidAccessor = new TenantContextAccessor();
        await new TenantContextResolver(invalidRegistry, invalidAccessor).ResolveByCodeAsync("tenant-a", default);
        Assert.Equal(TenantRoutingFailure.DatabaseBindingMismatch, (await Assert.ThrowsAsync<TenantRoutingException>(() => new SqlTenantConnectionFactory(invalidRegistry, invalidAccessor, invalid).OpenAsync(default))).Failure);
    }

    [InternalSqlFact]
    public async Task RegistryConstraintAndAuditAreTrustedAndReaderCannotWrite()
    {
        await using var db = new SqlConnection(databases.Master);
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.check_constraints WHERE name=N'CK_PlatformTenants_Code_v2' AND is_disabled=0 AND is_not_trusted=0"));
        Assert.Equal(2, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM platform.TenantRegistryAudit WHERE Action=N'Insert'"));
        // Exercise the installed CHECK using rolled-back updates, including padding and Unicode.
        foreach (var code in new[] { "tenant-a", "tenant_b", "a", "a0_-" }) Assert.True(await Allowed(db, code));
        foreach (var code in new[] { "", "A", "_a", "a ", "a@b", "é", "a\n" }) Assert.False(await Allowed(db, code));
        await db.ExecuteAsync("CREATE USER internal_registry_reader WITHOUT LOGIN; ALTER ROLE tenant_registry_reader ADD MEMBER internal_registry_reader;");
        await db.OpenAsync();
        await db.ExecuteAsync("EXECUTE AS USER=N'internal_registry_reader'");
        try
        {
            Assert.Equal(2, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM platform.Tenants"));
            Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("UPDATE platform.Tenants SET Enabled=0"))).Number);
        }
        finally { await db.ExecuteAsync("REVERT"); }
    }

    private static async Task<bool> Allowed(SqlConnection database, string code)
    {
        await using var db = new SqlConnection(database.ConnectionString); await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        try
        {
            await db.ExecuteAsync("UPDATE platform.Tenants SET Code=@code WHERE Code=N'tenant-a'", new { code }, tx);
            return true;
        }
        catch (SqlException ex) when (ex.Number == 547) { return false; }
        finally { await tx.RollbackAsync(); }
    }
}
