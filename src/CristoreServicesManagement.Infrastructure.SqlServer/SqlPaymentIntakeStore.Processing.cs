using System.Globalization;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

public sealed partial class SqlPaymentIntakeStore
{
    public const int MaxAttempts = 5;

    private sealed record InboxItem(int Id, string Source, string TransactionId, string Payload, int Attempts);

    /// <summary>
    /// Each pending row is claimed (UPDLOCK, READPAST) and handled in its own transaction, so two processors never take the same
    /// row. The unique index on mpesa_details.transaction_number is the duplicate guard across callback, pull and SMS copies.
    /// </summary>
    public async Task<int> ProcessPending(int max, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var ids = (await c.QueryAsync<int>(new CommandDefinition(
            "SELECT TOP (@max) id FROM dbo.payment_inbox WITH (READPAST) WHERE status = 'pending' ORDER BY id", new { max }, cancellationToken: ct))).ToList();
        var handled = 0;
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            if (await ProcessOne(c, id, ct)) handled++;
        }
        return handled;
    }

    private async Task<bool> ProcessOne(SqlConnection c, int id, CancellationToken ct)
    {
        string? failure;
        InboxItem? item;
        await using (var tx = await c.BeginTransactionAsync(ct))
        {
            item = await c.QuerySingleOrDefaultAsync<InboxItem>(new CommandDefinition("""
                SELECT id, source, transactionid AS TransactionId, payload, CONVERT(int, attempts) AS Attempts
                FROM dbo.payment_inbox WITH (UPDLOCK, ROWLOCK, READPAST) WHERE id = @id AND status = 'pending'
                """, new { id }, tx, cancellationToken: ct));
            if (item is null) return false;
            try
            {
                var now = clock.GetUtcNow();
                var payment = Parse(item, BusinessTime.Now(now));
                var stored = await InsertPayment(c, tx, payment, BusinessTime.Today(now), ct);
                await Finish(c, tx, id, stored ? "done" : "duplicate", null, item.Attempts, ct);
                await AutomationLogSql.Write(c, tx, stored
                    ? new AutomationLogEntry(AutomationKinds.Intake, "done", null, payment.BillRef, payment.Phone, payment.TransactionId,
                        $"{Label(payment.Source)}: KSh {payment.Amount.ToString("N2", CultureInfo.InvariantCulture)} from {payment.Name ?? payment.Phone ?? "unknown"}", null)
                    : new AutomationLogEntry(AutomationKinds.Intake, "skipped", null, payment.BillRef, payment.Phone, payment.TransactionId, "Already recorded", null),
                    clock, ct);
                await tx.CommitAsync(ct);
                return true;
            }
            catch (Exception e) when (e is ArgumentException or SqlException or FormatException)
            {
                await tx.RollbackAsync(ct);
                failure = e is ArgumentException ? e.Message : "Could not record the payment: " + e.Message;
            }
        }
        await RecordFailure(c, item, failure, ct);
        return true;
    }

    private static IncomingPayment Parse(InboxItem item, DateTime nowEat) => item.Source == PaymentSources.Equity
        ? PaymentIntakeRules.FromEquity(item.Payload, nowEat)
        : PaymentIntakeRules.FromC2b(item.Payload, item.Source, nowEat);

    /// <summary>False when the M-Pesa code is already in mpesa_details (from SMS, another source or an earlier run).</summary>
    private static async Task<bool> InsertPayment(SqlConnection c, System.Data.Common.DbTransaction tx, IncomingPayment p, DateTime today, CancellationToken ct)
    {
        try
        {
            await c.ExecuteAsync(new CommandDefinition("""
                INSERT dbo.mpesa_details(transaction_number, customer_name, entry_date, amount, transaction_date, transaction_time, full_message, status,
                    username, tel, usedat, Ho, FromApi, ProcessingDate, BillRefNumber)
                VALUES(@id, @name, @today, @Amount, @date, @time, '', 0, 'api', @tel, '', @ho, 1, @today, @BillRef)
                """, new
            {
                id = Ansi(p.TransactionId, 225), name = Ansi(p.Name, 200), today, p.Amount,
                date = Ansi(p.PaidAtEat.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 15),
                time = Ansi(p.PaidAtEat.ToString("HH:mm:ss", CultureInfo.InvariantCulture), 15),
                tel = Ansi(p.Phone, 15), ho = Ansi(p.ShortCode, 50), p.BillRef
            }, tx, cancellationToken: ct));
            return true;
        }
        catch (SqlException e) when (e.Number is 2601 or 2627) { return false; }
    }

    private Task Finish(SqlConnection c, System.Data.Common.DbTransaction? tx, int id, string status, string? error, int attempts, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.payment_inbox SET status = @status, attempts = @attempts, error = @error, processedutc = @now WHERE id = @id",
            new { id, status = Ansi(status, 10), attempts, error = Cut(error, 400), now = clock.GetUtcNow().UtcDateTime }, tx, cancellationToken: ct));

    private async Task RecordFailure(SqlConnection c, InboxItem item, string error, CancellationToken ct)
    {
        var attempts = item.Attempts + 1;
        await using var tx = await c.BeginTransactionAsync(ct);
        if (attempts < MaxAttempts)
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.payment_inbox SET attempts = @attempts, error = @error WHERE id = @Id AND status = 'pending'",
                new { item.Id, attempts, error = Cut(error, 400) }, tx, cancellationToken: ct));
        else
        {
            await Finish(c, tx, item.Id, "failed", error, attempts, ct);
            await AutomationLogSql.Write(c, tx, new AutomationLogEntry(AutomationKinds.Intake, "failed", null, null, null, item.TransactionId,
                $"{Label(item.Source)}: not recorded after {MaxAttempts} attempts. {error}", null), clock, ct);
        }
        await tx.CommitAsync(ct);
    }

    private static string Label(string source) => source switch
    {
        PaymentSources.C2b => "M-Pesa", PaymentSources.Pull => "M-Pesa pull", PaymentSources.Family => "Family Bank", PaymentSources.Equity => "Equity Bank",
        _ => source
    };

    private static string? Cut(string? value, int max) => value is null || value.Length <= max ? value : value[..max];
}
