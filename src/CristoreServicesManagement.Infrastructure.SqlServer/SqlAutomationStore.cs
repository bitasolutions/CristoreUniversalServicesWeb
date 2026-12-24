using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>Writes an automation log row inside the caller's own transaction.</summary>
internal static class AutomationLogSql
{
    private static string? Cut(string? value, int length) => value is null ? null : value.Length > length ? value[..length] : value;

    public static Task Write(SqlConnection c, DbTransaction? tx, AutomationLogEntry e, TimeProvider clock, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.automation_log(recordedutc,kind,status,customerid,account,phone,reference,message,actorid)
            VALUES(@now,@kind,@status,@CustomerId,@account,@phone,@reference,@message,@ActorId)
            """, new
        {
            now = clock.GetUtcNow().UtcDateTime, kind = Ansi(e.Kind, 20), status = Ansi(e.Status, 10), e.CustomerId,
            account = Ansi(Cut(e.Account, 45), 45), phone = Ansi(Cut(e.Phone, 20), 20), reference = Ansi(Cut(e.Reference, 50), 50),
            message = Cut(e.Message, 400), e.ActorId
        }, tx, cancellationToken: ct));
}

public sealed partial class SqlAutomationStore(ITenantConnectionFactory connections, TimeProvider clock, ISmsApiSender sender) : IAutomationStore, IAutomationLog
{
    private static readonly string[] Kinds = [AutomationKinds.Numbers, AutomationKinds.AccountSms, AutomationKinds.Intake, AutomationKinds.Pull];
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    public async Task Write(AutomationLogEntry entry, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await AutomationLogSql.Write(c, null, entry, clock, ct);
    }

    public async Task<AutomationLogPage> Log(DateTime? from, DateTime? to, string? kind, string? search, int skip, int take, CancellationToken ct)
    {
        var today = BusinessTime.Today(clock.GetUtcNow());
        var first = (from ?? today).Date; var last = (to ?? today).Date;
        if (last < first) throw new ArgumentException("The end date must not be before the start date.");
        kind = string.IsNullOrWhiteSpace(kind) ? null : kind.Trim();
        if (kind is not null && !Kinds.Contains(kind)) throw new ArgumentException("Choose a valid kind.");
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var args = new
        {
            fromUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(first, DateTimeKind.Unspecified), BusinessTime.Zone),
            toUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(last.AddDays(1), DateTimeKind.Unspecified), BusinessTime.Zone),
            kind = Ansi(kind, 20), search = Search(search), skip, take
        };
        const string where = """
            FROM dbo.automation_log l LEFT JOIN dbo.customer c ON c.idcustomer=l.customerid
            WHERE l.recordedutc>=@fromUtc AND l.recordedutc<@toUtc AND (@kind IS NULL OR l.kind=@kind)
              AND (@search IS NULL OR l.account LIKE @search OR c.name LIKE @search OR l.phone LIKE @search OR l.reference LIKE @search OR l.message LIKE @search)
            """;
        await using var c = await Open(ct);
        var total = await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) " + where, args, cancellationToken: ct));
        var items = await c.QueryAsync<AutomationLogView>(new CommandDefinition($"""
            SELECT l.id AS Id,l.recordedutc AS RecordedUtc,l.kind AS Kind,l.status AS Status,l.customerid AS CustomerId,l.account AS Account,
                   c.name AS CustomerName,l.phone AS Phone,l.reference AS Reference,l.message AS Message
            {where}
            ORDER BY l.recordedutc DESC,l.id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, args, cancellationToken: ct));
        return new(items.AsList(), total);
    }
}
