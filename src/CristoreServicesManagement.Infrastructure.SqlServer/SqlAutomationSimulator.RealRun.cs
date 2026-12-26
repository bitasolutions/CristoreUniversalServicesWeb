using System.Text.RegularExpressions;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>M26 addition: follow real simulated payments (status per SIM code) and find what "Undo simulated payments" must do.</summary>
public sealed partial class SqlAutomationSimulator
{
    private static readonly Regex SimCode = new("^SIM[A-Z0-9]{7}$", RegexOptions.CultureInvariant);

    private sealed record StatusRow(string TransactionId, string? InboxStatus, int? MpesaStatus, string? Account, int? Year, int? Month,
        string? ReceiptStatus, string? ReceiptPhone, string? ReceiptError, string? LastLog, DateTime? UndoneUtc);

    public async Task<IReadOnlyList<SimulatedPaymentStatus>> Status(IReadOnlyList<string> transactionIds, CancellationToken ct)
    {
        var ids = (transactionIds ?? []).Select(i => (i ?? "").Trim().ToUpperInvariant()).Where(i => SimCode.IsMatch(i)).Distinct().Take(20).ToArray();
        if (ids.Length == 0) return [];
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        var rows = (await c.QueryAsync<StatusRow>(new CommandDefinition("""
            SELECT s.transactionid AS TransactionId,
              (SELECT TOP (1) i.status FROM dbo.payment_inbox i WHERE i.transactionid = s.transactionid ORDER BY i.id DESC) AS InboxStatus,
              m.status AS MpesaStatus, p.account AS Account, p.[year] AS [Year], CAST(p.paidmonth AS int) AS [Month],
              q.status AS ReceiptStatus, q.phone AS ReceiptPhone, q.error AS ReceiptError,
              (SELECT TOP (1) l.message FROM dbo.automation_log l WHERE l.reference = s.transactionid ORDER BY l.id DESC) AS LastLog,
              s.undoneutc AS UndoneUtc
            FROM dbo.simulated_payment s
            OUTER APPLY (SELECT TOP (1) idvouchermpesa, status FROM dbo.mpesa_details d WHERE RTRIM(d.transaction_number) = s.transactionid ORDER BY idvouchermpesa DESC) m
            OUTER APPLY (SELECT TOP (1) r.account, r.[year], r.paidmonth FROM dbo.mpesa_billing_payment b JOIN dbo.regular_payment r ON r.id = b.paymentid
                         WHERE b.mpesaid = m.idvouchermpesa ORDER BY b.paymentid DESC) p
            OUTER APPLY (SELECT TOP (1) status, phone, error FROM dbo.payment_receipt_queue rq WHERE rq.transactionid = s.transactionid ORDER BY rq.id DESC) q
            WHERE s.transactionid IN @ids
            """, new { ids }, cancellationToken: ct))).ToDictionary(r => r.TransactionId.Trim(), StringComparer.Ordinal);
        return ids.Where(rows.ContainsKey).Select(id =>
        {
            var r = rows[id];
            var stage = r.UndoneUtc is not null ? "undone" : r.MpesaStatus == 1 ? "matched" : r.MpesaStatus is not null ? "unmatched"
                : r.InboxStatus == "failed" ? "failed" : "waiting";
            var matched = stage == "matched";
            return new SimulatedPaymentStatus(id, stage, matched ? r.Account?.Trim() : null, matched ? r.Year : null, matched ? r.Month : null,
                r.ReceiptStatus, r.ReceiptPhone, r.ReceiptError, r.LastLog);
        }).ToList();
    }

    private sealed record OpenRow(string TransactionId, string? InboxStatus, int? MpesaId, int? MpesaStatus, int? PaymentId);

    public async Task<IReadOnlyList<SimulatedToUndo>> OpenSimulated(CancellationToken ct)
    {
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        var rows = await c.QueryAsync<OpenRow>(new CommandDefinition("""
            SELECT s.transactionid AS TransactionId,
              (SELECT TOP (1) i.status FROM dbo.payment_inbox i WHERE i.transactionid = s.transactionid ORDER BY i.id DESC) AS InboxStatus,
              m.idvouchermpesa AS MpesaId, m.status AS MpesaStatus,
              (SELECT TOP (1) b.paymentid FROM dbo.mpesa_billing_payment b
               WHERE b.mpesaid = m.idvouchermpesa AND NOT EXISTS (SELECT 1 FROM dbo.regular_payment_reversal v WHERE v.paymentid = b.paymentid)
               ORDER BY b.paymentid DESC) AS PaymentId
            FROM dbo.simulated_payment s
            OUTER APPLY (SELECT TOP (1) idvouchermpesa, status FROM dbo.mpesa_details d WHERE RTRIM(d.transaction_number) = s.transactionid ORDER BY idvouchermpesa DESC) m
            WHERE s.undoneutc IS NULL ORDER BY s.createdutc, s.transactionid
            """, cancellationToken: ct));
        return rows.Select(r => r.MpesaId is null
                ? new SimulatedToUndo(r.TransactionId.Trim(), r.InboxStatus == "pending" ? "pending" : "none", null, null)
                : new SimulatedToUndo(r.TransactionId.Trim(), r.MpesaStatus == 1 ? "matched" : "unmatched", r.MpesaId, r.MpesaStatus == 1 ? r.PaymentId : null))
            .ToList();
    }

    public async Task MarkUndone(string transactionId, string note, CancellationToken ct)
    {
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.simulated_payment SET undoneutc = @now, undonenote = @note WHERE transactionid = @id AND undoneutc IS NULL",
            new { id = StoreSql.Ansi(transactionId, 30), note, now = clock.GetUtcNow().UtcDateTime }, cancellationToken: ct));
    }
}
