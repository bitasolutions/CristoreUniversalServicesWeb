using CristoreServicesManagement.Domain;
using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M09 port of desktop Frm/mpesa/ProcessedMpesa and MpesaFullMessages with MpesaService (identical in -lic), on canonical
/// dbo.mpesa_details, mpesa_details_deleted and mpesa_message. The desktop loaded whole tables into memory and filtered there; here
/// filtering and paging are server-side. Delete (desktop SoftDeleteMessage) copies the row to mpesa_details_deleted and removes it,
/// in one transaction. Owner decision (19 Dec 2026): unmatched payments only, because a matched one is already posted to the
/// statement and paidtoday, which the desktop delete does not reverse. A reason is required and audited.
/// </summary>
public sealed class SqlMpesaStore(ITenantConnectionFactory connections, TimeProvider clock) : IMpesaStore
{
    public const int ExportMax = 50_000;
    private const string Columns = """
        idvouchermpesa AS Id, transaction_number AS TransactionNumber, customer_name AS CustomerName, entry_date AS EntryDate,
        transaction_date AS TransactionDate, transaction_time AS TransactionTime, tel AS Tel, amount AS Amount, CONVERT(bit, CASE WHEN status=1 THEN 1 ELSE 0 END) AS Matched,
        (SELECT ISNULL(MAX(m.paymentid),0) FROM dbo.mpesa_billing_payment m WHERE m.mpesaid=mpesa_details.idvouchermpesa) AS MatchRevision,
        ISNULL(FromApi,0) AS FromApi, BillRefNumber AS BillRef
        """;
    private const string Where = """
        WHERE (@from IS NULL OR entry_date>=@from) AND (@to IS NULL OR entry_date<=@to) AND (@unmatched=0 OR ISNULL(status,0)<>1)
          AND (@pattern IS NULL OR customer_name LIKE @pattern OR transaction_number LIKE @pattern OR tel LIKE @pattern)
        """;

    private static DbString Ansi(string? value, int length) => new() { Value = value, IsAnsi = true, Length = length };
    private static string Like(string value) => value.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    private static object Args(MpesaPaymentQuery q, int skip = 0, int take = 0)
    {
        if (q.From is { } f && q.To is { } t && f.Date > t.Date) throw new ArgumentException("The from date must be on or before the to date.");
        var term = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim();
        if (term is { Length: > 100 }) throw new ArgumentException("Search must be at most 100 characters.");
        return new { from = q.From?.Date, to = q.To?.Date, unmatched = q.UnmatchedOnly, pattern = Ansi(term is null ? null : "%" + Like(term) + "%", 255), skip, take };
    }

    public async Task<MpesaPaymentPage> Payments(MpesaPaymentQuery query, int skip, int take, CancellationToken ct)
    {
        var args = Args(query, Math.Max(0, skip), Math.Clamp(take, 1, 100));
        await using var c = await Open(ct);
        var totals = await c.QuerySingleAsync<(int Total, decimal? Amount)>(new CommandDefinition(
            $"SELECT COUNT(*), SUM(amount) FROM dbo.mpesa_details {Where}", args, cancellationToken: ct));
        var items = (await c.QueryAsync<MpesaPaymentView>(new CommandDefinition(
            $"SELECT {Columns} FROM dbo.mpesa_details {Where} ORDER BY entry_date DESC, idvouchermpesa DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY",
            args, cancellationToken: ct))).AsList();
        return new(items, totals.Total, totals.Amount ?? 0m);
    }

    public async Task<IReadOnlyList<MpesaPaymentView>> PaymentsForExport(MpesaPaymentQuery query, CancellationToken ct)
    {
        var args = Args(query, 0, ExportMax + 1);
        await using var c = await Open(ct);
        var rows = (await c.QueryAsync<MpesaPaymentView>(new CommandDefinition(
            $"SELECT {Columns} FROM dbo.mpesa_details {Where} ORDER BY entry_date DESC, idvouchermpesa DESC OFFSET 0 ROWS FETCH NEXT @take ROWS ONLY",
            args, cancellationToken: ct))).AsList();
        if (rows.Count > ExportMax) throw new ArgumentException($"More than {ExportMax:N0} payments match. Narrow the dates or search, then export again.");
        return rows;
    }

    public async Task<bool> DeletePayment(int id, MpesaDeleteRequest request, Actor actor, CancellationToken ct)
    {
        var reason = (request?.Reason ?? "").Trim();
        if (reason.Length == 0) throw new ArgumentException("Enter the reason for deleting this payment.");
        if (reason.Length > 500) throw new ArgumentException("Reason must be at most 500 characters.");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var row = await c.QuerySingleOrDefaultAsync<Row>(new CommandDefinition("""
            SELECT idvouchermpesa AS Id, transaction_number AS TransactionNumber, customer_name AS CustomerName, entry_date AS EntryDate, amount AS Amount,
              transaction_date AS TransactionDate, transaction_time AS TransactionTime, full_message AS FullMessage, status AS Status, username AS Username,
              tel AS Tel, usedat AS UsedAt, fullmessageid AS FullMessageId
            FROM dbo.mpesa_details WITH (UPDLOCK, HOLDLOCK) WHERE idvouchermpesa=@id
            """, new { id }, tx, cancellationToken: ct));
        if (row is null) return false;
        if (row.Status == 1) throw new ArgumentException("This payment is matched and already posted to the customer's statement, so it cannot be deleted.");
        if (await c.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT TOP (1) 1 FROM dbo.mpesa_details_deleted WITH (UPDLOCK, HOLDLOCK) WHERE transaction_number=@TransactionNumber",
                new { TransactionNumber = Ansi(row.TransactionNumber, 225) }, tx, cancellationToken: ct)) is not null)
            throw new ConcurrencyConflictException($"Transaction {row.TransactionNumber.Trim()} is already recorded as deleted. Ask an administrator to check it.");
        var deletedBy = await c.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT Username FROM app.Users WHERE Id=@Id", actor, tx, cancellationToken: ct)) ?? $"web:{actor.Id}";
        // Desktop SoftDeleteMessage copy (it stored an empty full_message; the web keeps the message text so nothing is lost).
        await c.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.mpesa_details_deleted(transaction_number,customer_name,entry_date,amount,transaction_date,transaction_time,full_message,status,username,
              tel,usedat,fullmessageid,DeletedBy,DeleteDate,DeletedIdvoucherMpesa)
            VALUES(@TransactionNumber,@CustomerName,@EntryDate,@Amount,@TransactionDate,@TransactionTime,@FullMessage,@Status,@Username,@Tel,@UsedAt,@FullMessageId,
              @DeletedBy,@DeleteDate,@Id)
            """, new
        {
            TransactionNumber = Ansi(row.TransactionNumber, 225), CustomerName = Ansi(row.CustomerName, 200), row.EntryDate, row.Amount,
            TransactionDate = Ansi(row.TransactionDate, 15), TransactionTime = Ansi(row.TransactionTime, 15), FullMessage = Ansi(row.FullMessage ?? "", -1),
            row.Status, Username = Ansi(row.Username, 45), Tel = Ansi(row.Tel, 15), UsedAt = Ansi(row.UsedAt, 50), row.FullMessageId,
            DeletedBy = Ansi(deletedBy.Length > 225 ? deletedBy[..225] : deletedBy, 225), DeleteDate = BusinessTime.Now(clock.GetUtcNow()), row.Id
        }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition("DELETE dbo.mpesa_details WHERE idvouchermpesa=@id", new { id }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,N'MpesaPaymentDeleted',N'MpesaPayment',@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, entityId = id, details = JsonSerializer.Serialize(new { reason, before = row with { FullMessage = null } }), now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId },
            tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<MpesaMessagePage> Messages(DateTime? day, string? search, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (term is { Length: > 100 }) throw new ArgumentException("Search must be at most 100 characters.");
        // Some desktop databases store Unicode messages; never narrow the search term through an ANSI parameter.
        var args = new { from = day?.Date, to = day?.Date.AddDays(1), pattern = new DbString { Value = term is null ? null : "%" + Like(term) + "%", IsAnsi = false, Length = -1 }, skip, take };
        const string where = "WHERE (@from IS NULL OR ([date]>=@from AND [date]<@to)) AND (@pattern IS NULL OR message LIKE @pattern)";
        await using var c = await Open(ct);
        var total = await c.QuerySingleAsync<int>(new CommandDefinition($"SELECT COUNT(*) FROM dbo.mpesa_message {where}", args, cancellationToken: ct));
        var items = (await c.QueryAsync<MpesaMessageView>(new CommandDefinition(
            $"SELECT idmpesa_message AS Id, [date] AS Date, message AS Message, CONVERT(bigint,used) AS Used FROM dbo.mpesa_message {where} ORDER BY [date] DESC, idmpesa_message DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY",
            args, cancellationToken: ct))).AsList();
        return new(items, total);
    }

    private sealed record Row(int Id, string TransactionNumber, string? CustomerName, DateTime? EntryDate, decimal? Amount, string? TransactionDate,
        string? TransactionTime, string? FullMessage, int? Status, string? Username, string? Tel, string? UsedAt, int? FullMessageId);
}
