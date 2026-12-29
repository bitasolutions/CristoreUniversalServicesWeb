using System.Text.RegularExpressions;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Platform;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using CristoreServicesManagement.Infrastructure.SqlServer.Migrations;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer.Platform;

/// <summary>
/// Creates a company (owner, 27 Dec 2026): registry row (disabled) → CREATE DATABASE → desktop baseline → tenant migrations →
/// starting rows → enabled. All database work uses the Provisioning identity. A failed step leaves the row disabled and is
/// reported; Retry setup reruns the remaining steps, each of which is safe to repeat. Nothing is ever dropped.
/// </summary>
public sealed partial class SqlTenantProvisioner(TenantConnectionSettings settings, SqlDatabaseMigrator migrator, TimeProvider clock) : ITenantProvisioner
{
    public const string CreatingDatabase = "Creating database…";
    public const string BuildingTables = "Building tables…";
    public const string ApplyingUpdates = "Applying updates…";
    public const string Finishing = "Finishing…";
    private const string LockResource = "cristore-tenant-provisioning";
    private const int Timeout = 300;

    public bool Available => settings.Provisioning() is not null;

    public static string DefaultDatabaseName(string code) => "Cristore_" + code.Replace('-', '_');

    public async Task<IReadOnlyList<PlatformTenantView>> ListAsync(CancellationToken ct)
    {
        await using var db = new SqlConnection(settings.Master().ConnectionString);
        return (await db.QueryAsync<PlatformTenantView>(new CommandDefinition(
            $"SELECT {SqlLicenceStore.ViewColumns} FROM {SqlLicenceStore.ViewFrom} ORDER BY t.Code", cancellationToken: ct))).AsList();
    }

    public async Task<ProvisionResult> CreateAsync(CreateTenantInput input, CancellationToken ct)
    {
        var server = settings.Provisioning() ?? throw new ProvisioningUnavailableException();
        var code = (input.Code ?? "").Trim().ToLowerInvariant();
        var name = (input.Name ?? "").Trim();
        if (!CodePattern().IsMatch(code)) throw new ArgumentException("Company code: start with a letter or digit; use lowercase letters, digits, - or _ (up to 50).");
        if (name.Length is < 1 or > 150) throw new ArgumentException("Company name: enter 1 to 150 characters.");
        var database = string.IsNullOrWhiteSpace(input.DatabaseName) ? DefaultDatabaseName(code) : input.DatabaseName.Trim();
        if (!DatabasePattern().IsMatch(database)) throw new ArgumentException("Database name: start with a letter; use letters, digits or _ (up to 100).");
        var registry = settings.Master().InitialCatalog;
        if (!TenantConnectionSettings.IsBusinessDatabaseName(database) || database.Equals(registry, StringComparison.OrdinalIgnoreCase) ||
            database.Equals("universal", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Database name: this name is reserved; choose another.");
        var licence = FirstLicence(input);

        await using var master = await OpenRegistry(server, ct);
        await Lock(master, ct);
        try
        {
            if (await master.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM platform.Tenants WHERE Code=@code", new { code }, cancellationToken: ct)) > 0)
                throw new ConcurrencyConflictException($"Company code {code} is already used.");
            if (await master.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT CASE WHEN DB_ID(@database) IS NOT NULL OR EXISTS (SELECT 1 FROM platform.Tenants WHERE DatabaseName=@database) THEN 1 ELSE 0 END",
                    new { database }, cancellationToken: ct)) > 0)
                throw new ConcurrencyConflictException($"A database named {database} already exists on this server.");
            var id = Guid.NewGuid();
            await master.ExecuteAsync(new CommandDefinition("""
                INSERT platform.Tenants(Id,Code,Name,ConnectionName,DatabaseServerName,DatabaseName,Enabled)
                VALUES(@id,@code,@name,@connection,CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')),@database,0)
                """, new { id, code, name, connection = TenantConnectionSettings.TemplateConnectionFor(code), database }, cancellationToken: ct));
            await SqlLicenceStore.Set(master, null, id, licence, "peter", ct);
            return await Build(server, master, id, ct);
        }
        finally { await Unlock(master); }
    }

    public async Task<ProvisionResult?> RetryAsync(Guid id, CancellationToken ct)
    {
        var server = settings.Provisioning() ?? throw new ProvisioningUnavailableException();
        await using var master = await OpenRegistry(server, ct);
        await Lock(master, ct);
        try
        {
            if (await Find(master, id, ct) is not { } tenant) return null;
            return tenant.Ready ? new(tenant, [], null, null) : await Build(server, master, id, ct);
        }
        finally { await Unlock(master); }
    }

    private async Task<ProvisionResult> Build(SqlConnectionStringBuilder server, SqlConnection master, Guid id, CancellationToken ct)
    {
        var tenant = (await Find(master, id, ct))!;
        var done = new List<string>();
        var step = CreatingDatabase;
        try
        {
            var quoted = "[" + tenant.DatabaseName.Replace("]", "]]") + "]";
            await master.ExecuteAsync(new CommandDefinition(
                $"IF DB_ID(@database) IS NULL BEGIN CREATE DATABASE {quoted} COLLATE SQL_Latin1_General_CP1_CI_AS; ALTER DATABASE {quoted} SET COMPATIBILITY_LEVEL = 120; END",
                new { database = tenant.DatabaseName }, commandTimeout: Timeout, cancellationToken: ct));
            done.Add(step);

            var target = new SqlConnectionStringBuilder(server.ConnectionString) { InitialCatalog = tenant.DatabaseName };
            await using var db = new SqlConnection(target.ConnectionString);
            await db.OpenAsync(ct);
            step = BuildingTables;
            await migrator.ApplyBaselineAsync(db, ct: ct);
            done.Add(step);
            step = ApplyingUpdates;
            await migrator.ApplyTenantAsync(db, ct: ct);
            done.Add(step);

            step = Finishing;
            await db.ExecuteAsync(new CommandDefinition("""
                IF NOT EXISTS (SELECT 1 FROM dbo.company_details) INSERT dbo.company_details(idcompany,name,email,image) VALUES(1,@name,'',0x);
                IF NOT EXISTS (SELECT 1 FROM dbo.system_code) INSERT dbo.system_code(idsystem_code) VALUES(1);
                """, new { name = tenant.Name }, commandTimeout: Timeout, cancellationToken: ct));
            await master.ExecuteAsync(new CommandDefinition("UPDATE platform.Tenants SET Enabled=1 WHERE Id=@id AND Enabled=0", new { id }, cancellationToken: ct));
            done.Add(step);
            return new((await Find(master, id, ct))!, done, null, null);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            var error = ex is SqlException sql ? $"SQL Server error {sql.Number}: {sql.Message}" : ex.Message;
            return new(tenant, done, step, error);
        }
    }

    /// <summary>
    /// Owner 29 Dec 2026: the first licence's three values come together and are checked before anything is built.
    /// Left out, the company gets the default licence: one day at KES 1,500 (LicenceRules).
    /// </summary>
    private LicenceInput FirstLicence(CreateTenantInput input)
    {
        if (input.LicenceEndsOn is null && input.LicenceCharge is null && input.LicencePeriodMonths is null)
            return new LicenceInput(LicenceRules.DefaultEndsOn(BusinessTime.Today(clock.GetUtcNow())), LicenceRules.DefaultCharge,
                LicenceRules.DefaultPeriodMonths, "Default 1-day licence");
        if (input.LicenceEndsOn is not { } endsOn || input.LicenceCharge is not { } charge || input.LicencePeriodMonths is not { } months)
            throw new ArgumentException("Licence: enter the end date, charge and period together.");
        var licence = new LicenceInput(endsOn, charge, months, "First licence");
        SqlLicenceStore.Validate(licence, clock);
        return licence;
    }

    private static async Task<SqlConnection> OpenRegistry(SqlConnectionStringBuilder server, string registry, CancellationToken ct)
    {
        var db = new SqlConnection(new SqlConnectionStringBuilder(server.ConnectionString) { InitialCatalog = registry }.ConnectionString);
        await db.OpenAsync(ct);
        return db;
    }

    private Task<SqlConnection> OpenRegistry(SqlConnectionStringBuilder server, CancellationToken ct) => OpenRegistry(server, settings.Master().InitialCatalog, ct);

    private static Task<PlatformTenantView?> Find(SqlConnection master, Guid id, CancellationToken ct) =>
        master.QuerySingleOrDefaultAsync<PlatformTenantView>(new CommandDefinition(
            $"SELECT {SqlLicenceStore.ViewColumns} FROM {SqlLicenceStore.ViewFrom} WHERE t.Id=@id", new { id }, cancellationToken: ct));

    private static async Task Lock(SqlConnection master, CancellationToken ct)
    {
        var result = await master.ExecuteScalarAsync<int>(new CommandDefinition(
            "DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=@resource,@LockMode=N'Exclusive',@LockOwner=N'Session',@LockTimeout=30000; SELECT @r;",
            new { resource = LockResource }, commandTimeout: 60, cancellationToken: ct));
        if (result < 0) throw new ConcurrencyConflictException("Another company is being created; try again.");
    }

    private static Task Unlock(SqlConnection master) =>
        master.ExecuteAsync(new CommandDefinition("EXEC sys.sp_releaseapplock @Resource=@resource,@LockOwner=N'Session'", new { resource = LockResource }, cancellationToken: CancellationToken.None));

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,49}$")]
    private static partial Regex CodePattern();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,99}$")]
    private static partial Regex DatabasePattern();
}
