using Dapper;
using Microsoft.Data.SqlClient;
using CristoreServicesManagement.Infrastructure.SqlServer.Migrations;

namespace CristoreServicesManagement.Tests;

/// <summary>Reads the dbo schema signature (catalog only) used to compare a built database with the desktop snapshot.</summary>
internal static class SchemaSignature
{
    public static async Task<string> ReadAsync(SqlConnection db)
    {
        var sql = await File.ReadAllTextAsync(Path.Combine(IsolatedTenantDatabases.Root, "tests/CristoreServicesManagement.Tests/SchemaSignature.sql"));
        return string.Join("\n", await db.QueryAsync<string>(sql));
    }

    public static string Expected() =>
        File.ReadAllText(Path.Combine(IsolatedTenantDatabases.Root, "database/baseline/expected-dbo-schema.txt")).ReplaceLineEndings("\n").Trim();
}

[Collection("Internal tenant SQL")]
public class BaselineSchemaTests(IsolatedTenantDatabases databases)
{
    private readonly SqlDatabaseMigrator migrator = new();

    private static async Task<SqlConnection> Open(string connection)
    {
        var db = new SqlConnection(connection);
        await db.OpenAsync();
        return db;
    }

    [InternalSqlFact]
    public async Task BaselineThenMigrationsMatchTheDesktopSchema()
    {
        await using var db = await Open(await databases.CreateExtraDatabaseAsync("P1"));
        await migrator.ApplyBaselineAsync(db);
        await migrator.ApplyTenantAsync(db);
        Assert.Equal(SchemaSignature.Expected(), (await SchemaSignature.ReadAsync(db)).Trim());
    }

    [InternalSqlFact]
    public async Task BaselineThenMigrationsGiveAWorkingTenant()
    {
        await using var db = await Open(await databases.CreateExtraDatabaseAsync("P2"));
        await migrator.ApplyBaselineAsync(db);
        await migrator.ApplyTenantAsync(db);
        var scripts = SqlMigration.Embedded("Tenant").Count;
        Assert.Equal(scripts + 1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.SchemaJournal"));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.SchemaJournal WHERE Name=N'000_desktop_schema.sql'"));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.Users WHERE IsProtectedAdministrator=1"));
    }

    [InternalSqlFact]
    public async Task BaselineRunsOnceAndRefusesExistingBusinessDatabases()
    {
        await using var db = await Open(await databases.CreateExtraDatabaseAsync("P3"));
        var messages = new List<string>();
        await migrator.ApplyBaselineAsync(db, messages.Add);
        await migrator.ApplyBaselineAsync(db, messages.Add);
        Assert.Equal(["Applied 000_desktop_schema.sql", "Verified 000_desktop_schema.sql"], messages);

        await using var tenant = await Open(databases.TenantA);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => migrator.ApplyBaselineAsync(tenant));
        Assert.Equal("Refusing to build tables in a database that already has business tables.", error.Message);
    }
}
