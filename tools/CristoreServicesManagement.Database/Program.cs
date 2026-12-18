using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

if (args.Length > 0 && args[0] == "sanitize") return await SanitizeEvidence.Run(args);
if (args.Length > 0 && args[0] == "tenant-route") return await TenantRouteCommand.Run(args);
if (args.Length > 0 && args[0] == "migrate-master") return await MasterMigrationCommand.Run(args);

var legacyFlag = Array.IndexOf(args, "--existing-database");
var universalMode = legacyFlag >= 0 && legacyFlag + 1 < args.Length && args[legacyFlag + 1].Equals("universal", StringComparison.OrdinalIgnoreCase);
var isolatedMode = args.Contains("--isolated-test");
if (args.Length == 0 || args[0] is not ("migrate" or "migrate-file" or "bootstrap") || universalMode == isolatedMode)
{
    Console.Error.WriteLine("Usage: migrate <scripts-directory> | migrate-file <upgrade.sql> | bootstrap <username>, followed by --isolated-test or --existing-database universal. Set CRISTORE_DEPLOY_CONNECTION; bootstrap also requires CRISTORE_ADMIN_PASSWORD.");
    return 2;
}
var connection = Environment.GetEnvironmentVariable("CRISTORE_DEPLOY_CONNECTION") ?? throw new InvalidOperationException("Set CRISTORE_DEPLOY_CONNECTION.");
var settings = new SqlConnectionStringBuilder(connection);
var expectedDatabase = universalMode ? "universal" : "CristoreServicesManagement_Test";
if (!settings.InitialCatalog.Equals(expectedDatabase, StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("The database must match the explicit deployment mode. This tool never creates a database.");
var journal = universalMode ? "app.SchemaJournal" : "dbo.SchemaJournal";
await using var db = new SqlConnection(connection);
await db.OpenAsync();
var lockResult = await db.QuerySingleAsync<int>("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'CristoreDeployment',@LockMode=N'Exclusive',@LockOwner=N'Session',@LockTimeout=10000; SELECT @r;");
if (lockResult < 0) throw new InvalidOperationException("Cannot acquire deployment lock.");
try
{
    if (args[0] is "migrate" or "migrate-file")
    {
        var single = args[0] == "migrate-file";
        if (args.Length < 3 || (single ? !File.Exists(args[1]) : !Directory.Exists(args[1]))) throw new ArgumentException("Supply an existing migration path.");
        if (single && (!Regex.IsMatch(Path.GetFileName(args[1]), @"^\d{3}_[a-z0-9_]+\.sql$") ||
            await db.QuerySingleAsync<int>($"SELECT CASE WHEN OBJECT_ID(N'{journal}',N'U') IS NOT NULL AND OBJECT_ID(N'app.Users',N'U') IS NOT NULL THEN 1 ELSE 0 END") != 1))
            throw new InvalidOperationException("Single-file upgrades require an existing managed web foundation and a numbered SQL migration.");
        // Universal allows additive app-schema deployment only. Never reuse or alter its legacy dbo tables.
        var unknownSql = universalMode
            ? "SELECT CASE WHEN OBJECT_ID(N'app.SchemaJournal',N'U') IS NULL AND EXISTS(SELECT 1 FROM sys.tables WHERE schema_id=SCHEMA_ID(N'app')) THEN 1 ELSE 0 END"
            : "SELECT CASE WHEN OBJECT_ID(N'dbo.SchemaJournal',N'U') IS NULL AND EXISTS(SELECT 1 FROM sys.tables WHERE is_ms_shipped=0) THEN 1 ELSE 0 END";
        if (await db.QuerySingleAsync<int>(unknownSql) == 1) throw new InvalidOperationException("Refusing an unmanaged application schema.");
        if (universalMode)
        {
            if (!single && !File.Exists(Path.Combine(args[1], "001_web_foundation.sql"))) throw new InvalidOperationException("Use database/universal for the explicitly approved additive deployment.");
            await db.ExecuteAsync("IF SCHEMA_ID(N'app') IS NULL EXEC(N'CREATE SCHEMA app AUTHORIZATION dbo');");
        }
        await db.ExecuteAsync($"IF OBJECT_ID(N'{journal}',N'U') IS NULL CREATE TABLE {journal}(Name nvarchar(255) NOT NULL PRIMARY KEY,Checksum char(64) NOT NULL,AppliedUtc datetime2 NOT NULL);");
        foreach (var file in (single ? new[] { args[1] } : Directory.GetFiles(args[1], "*.sql")).OrderBy(Path.GetFileName, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            var bytes = await File.ReadAllBytesAsync(file);
            var checksum = Convert.ToHexString(SHA256.HashData(bytes));
            var applied = await db.QuerySingleOrDefaultAsync<string>($"SELECT Checksum FROM {journal} WHERE Name=@name", new { name });
            if (applied is not null)
            {
                if (applied != checksum) throw new InvalidOperationException($"Applied migration {name} has changed.");
                Console.WriteLine($"Verified {name}"); continue;
            }
            await using var tx = await db.BeginTransactionAsync();
            var sql = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
            foreach (var batch in Regex.Split(sql, @"^\s*GO\s*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                if (!string.IsNullOrWhiteSpace(batch)) await db.ExecuteAsync(batch, transaction: tx, commandTimeout: 120);
            await db.ExecuteAsync($"INSERT {journal}(Name,Checksum,AppliedUtc) VALUES(@name,@checksum,SYSUTCDATETIME())", new { name, checksum }, tx);
            await tx.CommitAsync();
            Console.WriteLine($"Applied {name}");
        }
    }
    else
    {
        if (args.Length < 3) throw new ArgumentException("Supply administrator username.");
        var username = args[1].Trim(); Rules.Text(username, "Username", 100);
        var password = Environment.GetEnvironmentVariable("CRISTORE_ADMIN_PASSWORD") ?? "";
        if (password.Length < 14 || password.Length > 1024) throw new ArgumentException("Use an administrator password of 14–1024 characters in CRISTORE_ADMIN_PASSWORD.");
        await using var tx = await db.BeginTransactionAsync();
        if (await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.Users WITH (UPDLOCK,HOLDLOCK)", transaction: tx) != 0)
            throw new InvalidOperationException("Bootstrap is only allowed when no users exist.");
        if (await db.QuerySingleAsync<int>("SELECT CASE WHEN COL_LENGTH(N'app.Users',N'RoleName') IS NULL THEN 0 ELSE 1 END", transaction: tx) != 1)
            throw new InvalidOperationException("Apply 002_web_roles.sql before bootstrapping a trusted tenant Admin.");
        var user = new UserRecord(0, username, "", true, 0, null, Guid.NewGuid().ToString());
        var hash = new PasswordHasher<UserRecord>().HashPassword(user, password);
        var id = await db.QuerySingleAsync<long>("INSERT app.Users(Username,PasswordHash,SecurityStamp,RoleName) OUTPUT INSERTED.Id VALUES(@username,@hash,@SecurityStamp,N'admin')", new { username, hash, user.SecurityStamp }, tx);
        await db.ExecuteAsync("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@id,N'AdministratorBootstrapped',N'User',@id,N'Explicit one-time web administrator bootstrap',SYSUTCDATETIME(),@correlation)", new { id, correlation = Guid.NewGuid().ToString() }, tx);
        await tx.CommitAsync();
        Console.WriteLine("Administrator created. No password was logged.");
    }
}
finally { await db.ExecuteAsync("EXEC sys.sp_releaseapplock @Resource=N'CristoreDeployment',@LockOwner=N'Session'"); }
return 0;
