using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;

namespace CristoreServicesManagement.Infrastructure.SqlServer.Migrations;

// Adapts the salon master-then-tenant runner to SQL Server 2014, existing journals,
// raw-byte checksums and explicit per-database transactions. No account/data seeds.
public sealed class SqlDatabaseMigrator
{
    public Task ApplyMasterAsync(SqlConnection connection, Action<string>? report = null, CancellationToken ct = default) =>
        ApplyAsync(connection, true, SqlMigration.Embedded("Master"), report, ct);

    public async Task ApplyTenantAsync(SqlConnection connection, Action<string>? report = null, CancellationToken ct = default)
    {
        await ApplyAsync(connection, false, SqlMigration.Embedded("Tenant"), report, ct);
    }

    /// <summary>
    /// Builds the desktop business tables in a NEW company database (tenant provisioning only). Journaled like any
    /// tenant script; a database that already has business tables without this journal entry is refused.
    /// </summary>
    public async Task ApplyBaselineAsync(SqlConnection connection, Action<string>? report = null, CancellationToken ct = default)
    {
        if (connection.State != System.Data.ConnectionState.Open) throw new InvalidOperationException("Open and validate the migration target first.");
        var baseline = SqlMigration.Embedded("Baseline");
        if (baseline.Count != 1) throw new InvalidOperationException("Migration resources are missing.");
        var existing = await connection.QuerySingleAsync<int>(new CommandDefinition("""
            DECLARE @journaled bit = 0;
            IF OBJECT_ID(N'app.SchemaJournal', N'U') IS NOT NULL
                EXEC sys.sp_executesql N'IF EXISTS (SELECT 1 FROM app.SchemaJournal WHERE Name=@n) SET @j = 1;', N'@n nvarchar(255), @j bit OUTPUT', @n=@name, @j=@journaled OUTPUT;
            SELECT CASE WHEN @journaled=0 AND EXISTS (SELECT 1 FROM sys.tables WHERE schema_id=SCHEMA_ID(N'dbo') AND is_ms_shipped=0 AND name<>N'SchemaJournal') THEN 1 ELSE 0 END;
            """, new { name = baseline[0].Name }, cancellationToken: ct));
        if (existing != 0) throw new InvalidOperationException("Refusing to build tables in a database that already has business tables.");
        await ApplyAsync(connection, false, baseline, report, ct);
    }

    private static async Task ApplyAsync(SqlConnection db, bool master, IReadOnlyList<SqlMigration> scripts,
        Action<string>? report, CancellationToken ct)
    {
        if (db.State != System.Data.ConnectionState.Open) throw new InvalidOperationException("Open and validate the migration target first.");
        if (!TenantConnectionSettings.IsBusinessDatabaseName(db.Database) ||
            (master && new[] { "universal", "CristoreServicesManagement_Test" }.Contains(db.Database, StringComparer.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Refusing this migration target.");
        if (scripts.Count == 0) throw new InvalidOperationException("Migration resources are missing.");
        var resource = master ? "CristoreMasterMigrations" : "CristoreDeployment";
        var locked = await db.QuerySingleAsync<int>(new CommandDefinition(
            "DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=@resource,@LockMode=N'Exclusive',@LockOwner=N'Session',@LockTimeout=10000; SELECT @r;",
            new { resource }, cancellationToken: ct));
        if (locked < 0) throw new InvalidOperationException("Cannot acquire the database migration lock.");
        try
        {
            var journal = await SelectJournal(db, master, ct);
            var schema = master ? "platform" : journal.StartsWith("app.", StringComparison.Ordinal) ? "app" : "dbo";
            // Only fixed internal schema/journal identifiers are interpolated.
            await db.ExecuteAsync(new CommandDefinition(
                $"IF SCHEMA_ID(N'{schema}') IS NULL EXEC(N'CREATE SCHEMA {schema} AUTHORIZATION dbo'); IF OBJECT_ID(N'{journal}',N'U') IS NULL CREATE TABLE {journal}(Name nvarchar(255) NOT NULL PRIMARY KEY,Checksum char(64) NOT NULL,AppliedUtc datetime2 NOT NULL);", cancellationToken: ct));
            var ordered = scripts.ToArray();
            if (!master && journal == "dbo.SchemaJournal")
                ordered = SqlMigration.Embedded("Legacy").Concat(scripts.Where(s => s.Name != "001_web_foundation.sql")).ToArray();

            // Validate all deployed checksums before applying any pending upgrade.
            var applied = (await db.QueryAsync<JournalEntry>(new CommandDefinition($"SELECT Name,Checksum FROM {journal}", cancellationToken: ct)))
                .ToDictionary(row => row.Name, row => row.Checksum, StringComparer.Ordinal);
            foreach (var migration in ordered)
                if (applied.TryGetValue(migration.Name, out var checksum) && checksum != migration.Checksum)
                    throw new InvalidOperationException($"Applied migration {migration.Name} has changed. Restore the original file; add a new migration for corrections.");

            foreach (var migration in ordered)
            {
                if (applied.ContainsKey(migration.Name)) { report?.Invoke($"Verified {migration.Name}"); continue; }
                await using var tx = await db.BeginTransactionAsync(ct);
                try
                {
                    foreach (var batch in Regex.Split(migration.Sql, @"^\s*GO\s*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                        if (!string.IsNullOrWhiteSpace(batch)) await db.ExecuteAsync(new CommandDefinition(batch, transaction: tx, commandTimeout: 120, cancellationToken: ct));
                    await db.ExecuteAsync(new CommandDefinition($"INSERT {journal}(Name,Checksum,AppliedUtc) VALUES(@Name,@Checksum,SYSUTCDATETIME())",
                        new { migration.Name, migration.Checksum }, tx, cancellationToken: ct));
                    await tx.CommitAsync(ct);
                    report?.Invoke($"Applied {migration.Name}");
                }
                catch (SqlException ex)
                {
                    try { await tx.RollbackAsync(CancellationToken.None); }
                    catch (Exception rollbackError) when (rollbackError is SqlException or InvalidOperationException) { /* SQL may have already aborted the transaction. */ }
                    throw new InvalidOperationException($"Migration {migration.Name} failed with SQL error {ex.Number}. Its changes and journal entry were rolled back.");
                }
            }
        }
        finally
        {
            await db.ExecuteAsync(new CommandDefinition("EXEC sys.sp_releaseapplock @Resource=@resource,@LockOwner=N'Session'", new { resource }, cancellationToken: CancellationToken.None));
        }
    }

    private static async Task<string> SelectJournal(SqlConnection db, bool master, CancellationToken ct)
    {
        if (master)
        {
            var unmanaged = await db.QuerySingleAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(N'platform.SchemaJournal',N'U') IS NULL AND EXISTS(SELECT 1 FROM sys.tables WHERE is_ms_shipped=0) THEN 1 ELSE 0 END", cancellationToken: ct));
            if (unmanaged != 0) throw new InvalidOperationException("Refusing an unmanaged populated master database.");
            return "platform.SchemaJournal";
        }
        var journals = (await db.QueryAsync<string>(new CommandDefinition("SELECT s.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.name=N'SchemaJournal' AND s.name IN (N'app',N'dbo')", cancellationToken: ct))).ToArray();
        if (journals.Length > 1) throw new InvalidOperationException("Ambiguous tenant migration journals require explicit review.");
        if (journals.Length == 1) return journals[0] + ".SchemaJournal";
        var unmanagedApp = await db.QuerySingleAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM sys.tables WHERE schema_id=SCHEMA_ID(N'app')", cancellationToken: ct));
        if (unmanagedApp != 0) throw new InvalidOperationException("Refusing an unmanaged web schema. Review its migration history before startup.");
        return "app.SchemaJournal";
    }

    private sealed record JournalEntry(string Name, string Checksum);
}
