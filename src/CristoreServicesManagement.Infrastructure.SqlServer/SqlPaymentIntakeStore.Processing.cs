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

    /// <summary>Wait after attempt 1, 2, 3 and 4 fails, so a short outage cannot use up all five attempts (about 80 minutes in all).</summary>
    private static readonly TimeSpan[] RetryWaits = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    private enum Outcome { Stored, Duplicate, Deleted }

    private sealed record InboxItem(int Id, string Source, string TransactionId, string Payload, int Attempts);

    /// <summary>
    /// Each pending row is claimed (UPDLOCK, READPAST) and handled in its own transaction, so two processors never take the same
    /// row. The unique index on mpesa_details.transaction_number is the duplicate guard across callback, pull and SMS copies.
    /// </summary>
    public async Task<int> ProcessPending(int max, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var ids = (await c.QueryAsync<int>(new CommandDefinition(
            "SELECT TOP (@max) id FROM dbo.payment_inbox WITH (READPAST) WHERE status = 'pending' AND (nextattemptutc IS NULL OR nextattemptutc <= @now) ORDER BY id",
            new { max, now = clock.GetUtcNow().UtcDateTime }, cancellationToken: ct))).ToList();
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
            item = await ReadPending(c, tx, id, ct);
            if (item is null) return false;
            try
            {
                await Store(c, tx, item, ct);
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

    private Task<InboxItem?> ReadPending(SqlConnection c, System.Data.Common.DbTransaction tx, int id, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<InboxItem>(new CommandDefinition("""
            SELECT id, source, transactionid AS TransactionId, payload, CONVERT(int, attempts) AS Attempts
            FROM dbo.payment_inbox WITH (UPDLOCK, ROWLOCK, READPAST)
            WHERE id = @id AND status = 'pending' AND (nextattemptutc IS NULL OR nextattemptutc <= @now)
            """, new { id, now = clock.GetUtcNow().UtcDateTime }, tx, cancellationToken: ct));

    /// <summary>
    /// M26: the intake step inside the caller's transaction (the simulator rehearses it and rolls back). False when the row is not
    /// pending; throws what ProcessOne treats as a failure (ArgumentException, SqlException, FormatException).
    /// </summary>
    internal async Task<bool> StoreInTransaction(SqlConnection c, System.Data.Common.DbTransaction tx, int id, CancellationToken ct)
    {
        if (await ReadPending(c, tx, id, ct) is not { } item) return false;
        await Store(c, tx, item, ct);
        return true;
    }

    private async Task Store(SqlConnection c, System.Data.Common.DbTransaction tx, InboxItem item, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var payment = Parse(item, BusinessTime.Now(now));
        var (outcome, mpesaId) = await InsertPayment(c, tx, payment, BusinessTime.Today(now), ct);
        await Finish(c, tx, item.Id, outcome == Outcome.Stored ? "done" : "duplicate", null, item.Attempts, ct);
        if (outcome == Outcome.Stored)
        {
            await MarkForMatching(c, tx, item.Id, mpesaId!.Value, ct);
            // M24: auto matching will not try it, so an unmatched Buy Goods payer is thanked now.
            await ReceiptSql.EnqueueThanks(c, tx, clock, mpesaId.Value, true, ct);
        }
        await AutomationLogSql.Write(c, tx, outcome == Outcome.Stored
            ? new AutomationLogEntry(AutomationKinds.Intake, "done", null, payment.BillRef, payment.Phone, payment.TransactionId,
                $"{Label(payment.Source)}: KSh {payment.Amount.ToString("N2", CultureInfo.InvariantCulture)} from {payment.Name ?? payment.Phone ?? "unknown"}", null)
            : new AutomationLogEntry(AutomationKinds.Intake, "skipped", null, payment.BillRef, payment.Phone, payment.TransactionId,
                outcome == Outcome.Deleted ? "Deleted earlier" : "Already recorded", null),
            clock, ct);
    }

    private static IncomingPayment Parse(InboxItem item, DateTime nowEat) => item.Source == PaymentSources.Equity
        ? PaymentIntakeRules.FromEquity(item.Payload, nowEat)
        : PaymentIntakeRules.FromC2b(item.Payload, item.Source, nowEat);

    /// <summary>
    /// Duplicate when the M-Pesa code is already in mpesa_details (from SMS, another source or an earlier run); Deleted when a user
    /// deleted it (mpesa_details_deleted), so pull or a repeat callback cannot bring it back.
    /// </summary>
    /// <summary>M24: a stored payment is tried by automatic matching once if Enable auto matching is on now; otherwise never.</summary>
    private static Task MarkForMatching(SqlConnection c, System.Data.Common.DbTransaction tx, int id, int mpesaId, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.payment_inbox SET mpesaid = @mpesaId,
                matchstate = CASE WHEN (SELECT TOP (1) AutoMatch FROM dbo.company_details ORDER BY idcompany) = 1 THEN 'pending' ELSE 'off' END
            WHERE id = @id
            """, new { id, mpesaId }, tx, cancellationToken: ct));

    private static async Task<(Outcome Outcome, int? MpesaId)> InsertPayment(SqlConnection c, System.Data.Common.DbTransaction tx, IncomingPayment p, DateTime today, CancellationToken ct)
    {
        var id = Ansi(p.TransactionId, 225);
        if (await c.ExecuteScalarAsync<int>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.mpesa_details_deleted', N'U') IS NOT NULL
                SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.mpesa_details_deleted WHERE transaction_number = @id) THEN 1 ELSE 0 END;
            ELSE SELECT 0;
            """, new { id }, tx, cancellationToken: ct)) == 1)
            return (Outcome.Deleted, null);
        try
        {
            var mpesaId = await c.QuerySingleAsync<int>(new CommandDefinition("""
                INSERT dbo.mpesa_details(transaction_number, customer_name, entry_date, amount, transaction_date, transaction_time, full_message, status,
                    username, tel, usedat, Ho, FromApi, ProcessingDate, BillRefNumber)
                OUTPUT inserted.idvouchermpesa
                VALUES(@id, @name, @today, @Amount, @date, @time, '', 0, 'api', @tel, '', @ho, 1, @today, @BillRef)
                """, new
            {
                id, name = Ansi(p.Name, 200), today, p.Amount,
                date = Ansi(p.PaidAtEat.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 15),
                time = Ansi(p.PaidAtEat.ToString("HH:mm:ss", CultureInfo.InvariantCulture), 15),
                tel = Ansi(p.Phone, 15), ho = Ansi(p.ShortCode, 50), p.BillRef
            }, tx, cancellationToken: ct));
            return (Outcome.Stored, mpesaId);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627) { return (Outcome.Duplicate, null); }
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
            await c.ExecuteAsync(new CommandDefinition(
                "UPDATE dbo.payment_inbox SET attempts = @attempts, error = @error, nextattemptutc = @next WHERE id = @Id AND status = 'pending'",
                new { item.Id, attempts, error = Cut(error, 400), next = clock.GetUtcNow().UtcDateTime + RetryWaits[attempts - 1] }, tx, cancellationToken: ct));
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
