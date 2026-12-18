using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;
using Dapper;
using Microsoft.Data.SqlClient;

internal static class MasterMigrationCommand
{
    public static async Task<int> Run(string[] args)
    {
        var nameIndex = Array.IndexOf(args, "--master-database");
        if (args.Length != 4 || nameIndex != 2 || !Directory.Exists(args[1]))
        {
            Console.Error.WriteLine("Usage: migrate-master <scripts-directory> --master-database <existing-dedicated-database>. Set CRISTORE_MASTER_DEPLOY_CONNECTION. This command applies migrations only when explicitly invoked; it never creates a database.");
            return 2;
        }
        var expected = args[nameIndex + 1];
        if (!TenantConnectionSettings.IsBusinessDatabaseName(expected) || new[] { "universal", "CristoreServicesManagement_Test" }.Contains(expected, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a dedicated control-plane database.");
        var settings = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CRISTORE_MASTER_DEPLOY_CONNECTION") ?? throw new InvalidOperationException("Set CRISTORE_MASTER_DEPLOY_CONNECTION."));
        if (!settings.InitialCatalog.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The deployment connection must match --master-database.");
        if (!string.IsNullOrWhiteSpace(settings.AttachDBFilename) || string.IsNullOrWhiteSpace(settings.DataSource))
            throw new InvalidOperationException("Use an explicit existing SQL Server database; file attachment is not allowed.");
        var scripts = Directory.GetFiles(args[1], "*.sql").OrderBy(Path.GetFileName, StringComparer.Ordinal).ToArray();
        if (scripts.Length == 0 || scripts.Any(p => !Regex.IsMatch(Path.GetFileName(p), @"^\d{4}_[a-z0-9_]+\.sql$")))
            throw new InvalidOperationException("Use the numbered SQL Server master migrations directory.");
        await using var db = new SqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        var locked = await db.QuerySingleAsync<int>("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'CristoreMasterMigrations',@LockMode=N'Exclusive',@LockOwner=N'Session',@LockTimeout=10000; SELECT @r;");
        if (locked < 0) throw new InvalidOperationException("Cannot acquire the master deployment lock.");
        try
        {
            var unmanaged = await db.QuerySingleAsync<int>("SELECT CASE WHEN OBJECT_ID(N'platform.SchemaJournal',N'U') IS NULL AND EXISTS(SELECT 1 FROM sys.tables WHERE is_ms_shipped=0) THEN 1 ELSE 0 END");
            if (unmanaged != 0) throw new InvalidOperationException("Refusing a populated unmanaged control-plane database.");
            await using (var journalTransaction = await db.BeginTransactionAsync())
            {
                await db.ExecuteAsync("IF SCHEMA_ID(N'platform') IS NULL EXEC(N'CREATE SCHEMA platform AUTHORIZATION dbo'); IF OBJECT_ID(N'platform.SchemaJournal',N'U') IS NULL CREATE TABLE platform.SchemaJournal(Name nvarchar(255) NOT NULL PRIMARY KEY,Checksum char(64) NOT NULL,AppliedUtc datetime2 NOT NULL);", transaction: journalTransaction);
                await journalTransaction.CommitAsync();
            }
            foreach (var file in scripts)
            {
                var name = Path.GetFileName(file);
                var bytes = await File.ReadAllBytesAsync(file);
                var checksum = Convert.ToHexString(SHA256.HashData(bytes));
                var previous = await db.QuerySingleOrDefaultAsync<string>("SELECT Checksum FROM platform.SchemaJournal WHERE Name=@name", new { name });
                if (previous is not null)
                {
                    if (previous != checksum) throw new InvalidOperationException($"Applied migration {name} has changed.");
                    Console.WriteLine($"Verified {name}"); continue;
                }
                await using var tx = await db.BeginTransactionAsync();
                foreach (var batch in Regex.Split(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'), @"^\s*GO\s*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                    if (!string.IsNullOrWhiteSpace(batch)) await db.ExecuteAsync(batch, transaction: tx, commandTimeout: 120);
                await db.ExecuteAsync("INSERT platform.SchemaJournal(Name,Checksum,AppliedUtc) VALUES(@name,@checksum,SYSUTCDATETIME())", new { name, checksum }, tx);
                await tx.CommitAsync();
                Console.WriteLine($"Applied {name}");
            }
            return 0;
        }
        finally { await db.ExecuteAsync("EXEC sys.sp_releaseapplock @Resource=N'CristoreMasterMigrations',@LockOwner=N'Session'"); }
    }
}
