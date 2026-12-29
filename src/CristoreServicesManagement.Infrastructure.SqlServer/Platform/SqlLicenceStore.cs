using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Platform;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer.Platform;

/// <summary>
/// Owner 29 Dec 2026: company licences live in the master registry (platform.Tenants, migration 0003), which company admins
/// cannot reach. Reads use the app's master login; changes use the Provisioning login (the app login may be read-only).
/// </summary>
public sealed class SqlLicenceStore(TenantConnectionSettings settings, TimeProvider clock) : ILicenceStore
{
    internal const string ViewColumns = """
        t.Id,t.Code,t.Name,t.DatabaseName,t.Enabled AS Ready,t.CreatedUtc,CONVERT(datetime2,l.EndsOn) LicenceEndsOn,l.Charge LicenceCharge,l.PeriodMonths LicencePeriodMonths
        """;
    internal const string ViewFrom = "platform.Tenants t LEFT JOIN platform.TenantLicences l ON l.TenantId=t.Id";

    public async Task<DateTime?> EndsOn(Guid tenantId, CancellationToken ct)
    {
        await using var db = new SqlConnection(settings.Master().ConnectionString);
        try
        {
            return await db.ExecuteScalarAsync<DateTime?>(new CommandDefinition(
                "SELECT CONVERT(datetime2,EndsOn) FROM platform.TenantLicences WHERE TenantId=@tenantId", new { tenantId }, cancellationToken: ct));
        }
        // Before 0003 is applied to a registry there is no licence table: no licence is set, so nothing is locked.
        catch (SqlException ex) when (ex.Number == 208) { return null; }
    }

    public async Task<IReadOnlyList<LicenceHistoryView>> History(Guid tenantId, CancellationToken ct)
    {
        await using var db = new SqlConnection(settings.Master().ConnectionString);
        return (await db.QueryAsync<LicenceHistoryView>(new CommandDefinition("""
            SELECT CONVERT(datetime2,OldEndsOn) OldEndsOn,CONVERT(datetime2,NewEndsOn) NewEndsOn,Charge,PeriodMonths,Note,RecordedBy,RecordedUtc
            FROM platform.TenantLicenceHistory WHERE TenantId=@tenantId ORDER BY Id DESC
            """, new { tenantId }, cancellationToken: ct))).AsList();
    }

    public async Task<PlatformTenantView?> Renew(Guid tenantId, LicenceInput input, string recordedBy, CancellationToken ct)
    {
        Validate(input, clock);
        var server = settings.Provisioning() ?? throw new ProvisioningUnavailableException();
        await using var db = new SqlConnection(new SqlConnectionStringBuilder(server.ConnectionString) { InitialCatalog = settings.Master().InitialCatalog }.ConnectionString);
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        if (!await Set(db, tx, tenantId, input, recordedBy, ct)) return null;
        var view = await db.QuerySingleAsync<PlatformTenantView>(new CommandDefinition(
            $"SELECT {ViewColumns} FROM {ViewFrom} WHERE t.Id=@tenantId", new { tenantId }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return view;
    }

    internal static void Validate(LicenceInput input, TimeProvider clock) =>
        LicenceRules.Validate(input.EndsOn, input.Charge, input.PeriodMonths, BusinessTime.Today(clock.GetUtcNow()));

    /// <summary>Sets the licence on a locked registry row and records the change. False when the company is unknown.</summary>
    internal static async Task<bool> Set(SqlConnection db, System.Data.Common.DbTransaction? tx, Guid tenantId, LicenceInput input, string recordedBy, CancellationToken ct)
    {
        var old = await db.QuerySingleOrDefaultAsync<(Guid Id, DateTime? EndsOn)?>(new CommandDefinition(
            "SELECT t.Id, CONVERT(datetime2,l.EndsOn) EndsOn FROM platform.Tenants t LEFT JOIN platform.TenantLicences l WITH (UPDLOCK, HOLDLOCK) ON l.TenantId=t.Id WHERE t.Id=@tenantId", new { tenantId }, tx, cancellationToken: ct));
        if (old is null) return false;
        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        if (note?.Length > 200) throw new ArgumentException("Note: up to 200 characters.");
        await db.ExecuteAsync(new CommandDefinition("""
            UPDATE platform.TenantLicences SET EndsOn=@endsOn,Charge=@charge,PeriodMonths=@months,UpdatedUtc=SYSUTCDATETIME() WHERE TenantId=@tenantId;
            IF @@ROWCOUNT=0 INSERT platform.TenantLicences(TenantId,EndsOn,Charge,PeriodMonths) VALUES(@tenantId,@endsOn,@charge,@months);
            INSERT platform.TenantLicenceHistory(TenantId,OldEndsOn,NewEndsOn,Charge,PeriodMonths,Note,RecordedBy)
            VALUES(@tenantId,@oldEndsOn,@endsOn,@charge,@months,@note,@recordedBy);
            """, new { tenantId, endsOn = input.EndsOn.Date, charge = input.Charge, months = input.PeriodMonths, oldEndsOn = old.Value.EndsOn, note, recordedBy },
            tx, cancellationToken: ct));
        return true;
    }
}
