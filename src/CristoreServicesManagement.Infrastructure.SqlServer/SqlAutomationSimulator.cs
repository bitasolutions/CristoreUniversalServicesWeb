using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M26: rehearses the real intake and matching code for a made-up M-Pesa payment inside one transaction, reads back what it wrote
/// and always rolls back, so the preview can never disagree with the real jobs and never leaves anything behind. The receipt sender
/// only sees committed rows, so nothing is sent.
/// </summary>
public sealed partial class SqlAutomationSimulator(ITenantConnectionFactory connections, TimeProvider clock, SqlPaymentIntakeStore intake,
    SqlBillingStore billing, SimulatorOptions options) : IAutomationSimulator
{
    public const string NotTestDatabase = "Run reminders now is only allowed on test databases.";
    public const string SmsNumberRequired = "Enter the number to send the SMS to.";
    public const string RealRunOff = "Real test runs are off on this server.";

    public async Task<RealRunStatus> RealRunStatus(CancellationToken ct)
    {
        if (!options.Enabled) return new(false, RealRunOff);
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        var reminders = options.Databases.Any(d => string.Equals(d?.Trim(), c.Database, StringComparison.OrdinalIgnoreCase));
        return new(true, null, reminders);
    }

    public async Task<TestPaymentQueued> QueueTestPayment(SimulatedPaymentInput input, Actor actor, CancellationToken ct)
    {
        Validate(input with { Mode = null });
        var smsPhone = SmsNumber(input.SmsTo);
        if (!options.Enabled) throw new UnauthorizedAccessException(RealRunOff);
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var id = await QueueOne(c, tx, input, smsPhone, null, actor, ct);
        await tx.CommitAsync(ct);
        return new(id);
    }

    /// <summary>The number every SMS for a real simulated payment goes to, as 2547XXXXXXXX.</summary>
    internal static string SmsNumber(string? smsTo)
    {
        try { return string.IsNullOrWhiteSpace(smsTo) ? throw new ArgumentException(SmsNumberRequired) : SettingsRules.KenyanMobile(smsTo); }
        catch (ArgumentException) { throw new ArgumentException(SmsNumberRequired); }
    }

    /// <summary>Puts one simulated payment in the inbox exactly as the C2B callback does, remembers it (SMS number) and audits it.</summary>
    private async Task<string> QueueOne(SqlConnection c, DbTransaction tx, SimulatedPaymentInput input, string smsPhone, string? scenario, Actor actor, CancellationToken ct)
    {
        var id = NewTransactionId();
        var now = clock.GetUtcNow();
        var shortCode = await StoreSql.Paybill(c, tx, ct);
        var inboxId = await InsertInbox(c, tx, id, shortCode, Payload(input, id, shortCode, BusinessTime.Now(now)), now.UtcDateTime, ct);
        var username = await c.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT Username FROM app.Users WHERE Id=@Id", actor, tx, cancellationToken: ct)) ?? $"web:{actor.Id}";
        await c.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.simulated_payment(transactionid, smsphone, scenario, username, createdutc) VALUES(@id, @smsPhone, @scenario, @username, @now)
            """, new { id = StoreSql.Ansi(id, 30), smsPhone = StoreSql.Ansi(smsPhone, 20), scenario, username, now = now.UtcDateTime }, tx, cancellationToken: ct));
        await StoreSql.Audit(c, tx, clock, actor, "SimulatedPayment", "PaymentInbox", inboxId,
            new { transactionId = id, input.Amount, input.Phone, input.Name, input.Account, smsTo = smsPhone, scenario }, ct);
        return id;
    }

    public async Task AuditReminderRun(string outcome, Actor actor, CancellationToken ct)
    {
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await StoreSql.Audit(c, tx, clock, actor, "SimulatedReminderRun", "MonthlyReminders", 0, new { outcome }, ct);
        await tx.CommitAsync(ct);
    }

    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    internal static string NewTransactionId() =>
        "SIM" + string.Concat(Enumerable.Range(0, 7).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]));

    private static bool? Paybill(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "paybill" => true,
        "buygoods" => false,
        _ => throw new ArgumentException("Mode: paybill or buygoods.")
    };

    internal static void Validate(SimulatedPaymentInput? input)
    {
        if (input is null) throw new ArgumentException("Enter the payment.");
        _ = Paybill(input.Mode);
        if (input.Amount <= 0) throw new ArgumentException("Amount must be more than 0.");
        if (input.Amount > 10_000_000m) throw new ArgumentException("Amount: up to 10,000,000.");
        if (input.Phone?.Trim().Length > 20) throw new ArgumentException("Phone: up to 20 characters.");
        if (input.Name?.Trim().Length > 100) throw new ArgumentException("Payer name: up to 100 characters.");
        if (input.Account?.Trim().Length > 50) throw new ArgumentException("Account: up to 50 characters.");
    }

    /// <summary>The C2B confirmation Safaricom would send for this payment.</summary>
    internal static string Payload(SimulatedPaymentInput input, string transactionId, string? shortCode, DateTime nowEat) =>
        JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["TransactionType"] = "Pay Bill", ["TransID"] = transactionId,
            ["TransTime"] = (input.PaidAtEat ?? nowEat).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
            ["TransAmount"] = input.Amount.ToString("0.00", CultureInfo.InvariantCulture), ["BusinessShortCode"] = shortCode ?? "",
            ["BillRefNumber"] = input.Account?.Trim() ?? "", ["MSISDN"] = input.Phone?.Trim() ?? "",
            ["FirstName"] = Part(input.Name, 0), ["MiddleName"] = Part(input.Name, 1), ["LastName"] = Part(input.Name, 2)
        });

    /// <summary>Safaricom sends the payer name in three parts; anything past the second space goes in the last name.</summary>
    private static string Part(string? name, int index)
    {
        var parts = (name ?? "").Split(' ', 3, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return index < parts.Length ? parts[index] : "";
    }

    internal static Task<int> InsertInbox(SqlConnection c, DbTransaction? tx, string transactionId, string? shortCode, string payload, DateTime nowUtc,
        CancellationToken ct) =>
        c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.payment_inbox(source, transactionid, shortcode, payload, receivedutc) OUTPUT inserted.id
            VALUES(@source, @id, @shortcode, @payload, @now)
            """, new { source = StoreSql.Ansi(PaymentSources.C2b, 10), id = StoreSql.Ansi(transactionId, 40), shortcode = StoreSql.Ansi(shortCode, 50),
            payload, now = nowUtc }, tx, cancellationToken: ct));

    private sealed record Queued(string Kind, string Status, string? Phone, string Message, string? Error);
    private sealed record Logged(string Kind, string Status, string? Account, string Message);

    public async Task<PaymentSimulation> PreviewPayment(SimulatedPaymentInput input, CancellationToken ct)
    {
        Validate(input);
        var mode = Paybill(input.Mode);
        var id = NewTransactionId();
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        var tx = await c.BeginTransactionAsync(ct);
        try
        {
            // The billing lock first, in the same order as the real matcher (lock, then settings rows), so a preview can never
            // deadlock a real payment that is being matched (final review).
            await BillingLock.Take(c, tx, ct);
            if (mode is { } p)
                await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.tblMpesaApiAuth SET IsPaybill = @p", new { p }, tx, cancellationToken: ct));
            if (input.AsIfAutoMatch)
                await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.company_details SET AutoMatch = 1", transaction: tx, cancellationToken: ct));
            if (input.AsIfReceipts)
                await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.company_details SET SendPaymentReceipt = 1", transaction: tx, cancellationToken: ct));
            var (paybill, receiptsOn, logFrom, queueFrom) = await c.QuerySingleAsync<(bool, bool, long, long)>(new CommandDefinition("""
                SELECT ISNULL((SELECT TOP (1) IsPaybill FROM dbo.tblMpesaApiAuth ORDER BY Id), CAST(1 AS bit)),
                       ISNULL((SELECT TOP (1) SendPaymentReceipt FROM dbo.company_details ORDER BY idcompany), CAST(0 AS bit)),
                       CAST(ISNULL((SELECT MAX(id) FROM dbo.automation_log), 0) AS bigint), CAST(ISNULL((SELECT MAX(id) FROM dbo.payment_receipt_queue), 0) AS bigint)
                """, transaction: tx, cancellationToken: ct));

            var steps = new List<SimulationStep>();
            void Add(string key, string state, string message) => steps.Add(new(key, state, message));
            void NotReached(params string[] keys) { foreach (var k in keys) Add(k, "not-reached", ""); }
            SqlBillingStore.MatchResult? match = null;
            SimulatedPosting? posting = null;

            var nowUtc = clock.GetUtcNow();
            var inboxId = await InsertInbox(c, tx, id, await StoreSql.Paybill(c, tx, ct), Payload(input, id, await StoreSql.Paybill(c, tx, ct),
                BusinessTime.Now(nowUtc)), nowUtc.UtcDateTime, ct);
            var stored = false;
            try
            {
                await intake.StoreInTransaction(c, tx, inboxId, ct);
                var (status, mpesaId) = await c.QuerySingleAsync<(string, int?)>(new CommandDefinition(
                    "SELECT status, mpesaid FROM dbo.payment_inbox WHERE id = @inboxId", new { inboxId }, tx, cancellationToken: ct));
                var intakeLine = await c.QueryFirstOrDefaultAsync<string>(new CommandDefinition(
                    "SELECT TOP (1) message FROM dbo.automation_log WHERE id > @logFrom AND kind = @kind AND reference = @id ORDER BY id DESC",
                    new { logFrom, kind = AutomationKinds.Intake, id }, tx, cancellationToken: ct)) ?? "";
                stored = status == "done" && mpesaId is not null;
                Add("received", stored ? "done" : "skipped", intakeLine);
            }
            catch (Exception e) when (e is ArgumentException or SqlException or FormatException)
            {
                Add("received", "failed", e is ArgumentException ? e.Message : "Could not record the payment: " + e.Message);
            }

            if (!stored) NotReached("matched", "posted");
            else
            {
                try
                {
                    // Run once to learn the customer, undo it to read what they owed before, then run again for the real result.
                    await tx.SaveAsync("simmatch", ct);
                    match = await billing.MatchInTransaction(c, tx, inboxId, ct);
                    decimal? before = null;
                    if (match is { State: "done", Account: { } account })
                    {
                        await tx.RollbackAsync("simmatch", ct);
                        before = await Owed(c, tx, account, match.Year, ct);
                        match = await billing.MatchInTransaction(c, tx, inboxId, ct);
                    }
                    if (match is null) Add("matched", "skipped", "Auto matching is off");
                    else Add("matched", match.State == "done" ? "done" : "skipped", match.Entry.Message);
                    if (match is { State: "done", Account: { } a, Month: { } month })
                    {
                        posting = new(a, match.Name ?? "", match.Year, month, input.Amount, before, await Owed(c, tx, a, match.Year, ct));
                        Add("posted", "done", $"KSh {input.Amount.ToString("N2", CultureInfo.InvariantCulture)} for {BillingRules.MonthName(month)} {match.Year}");
                    }
                    else NotReached("posted");
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // The real job gives up the same way (MatchPending → GiveUp) and leaves the payment for manual matching.
                    match = null;
                    Add("matched", "failed", "Could not match; match it by hand. " + e.Message);
                    NotReached("posted");
                }
            }

            var receipts = (await Safe(() => c.QueryAsync<Queued>(new CommandDefinition("""
                SELECT kind AS Kind, status AS Status, phone AS Phone, ISNULL(message,'') AS Message, error AS Error
                FROM dbo.payment_receipt_queue WHERE id > @queueFrom AND transactionid = @id ORDER BY id
                """, new { queueFrom, id }, tx, cancellationToken: ct)))).Select(r => new SimulatedReceipt(r.Kind, r.Status, r.Phone, r.Message, r.Error)).ToList();
            var log = (await Safe(() => c.QueryAsync<Logged>(new CommandDefinition("""
                SELECT kind AS Kind, status AS Status, account AS Account, ISNULL(message,'') AS Message
                FROM dbo.automation_log WHERE id > @logFrom AND reference = @id ORDER BY id
                """, new { logFrom, id }, tx, cancellationToken: ct)))).Select(l => new SimulatedLogLine(l.Kind, l.Status, l.Account, l.Message)).ToList();

            if (receipts.Count > 0)
            {
                var r = receipts[^1];
                Add("acknowledgement", r.Status == "pending" ? "done" : "skipped",
                    r.Status == "pending" ? $"{(r.Kind == "thanks" ? "Thank-you message" : "Receipt")} to {r.Phone}" : r.Error ?? "Not sent");
            }
            else if (steps.Any(s => s.State == "failed")) NotReached("acknowledgement");
            else Add("acknowledgement", "skipped", !receiptsOn ? "Payment receipts are off." : "No receipt: the payment was not matched.");

            return new(id, paybill, steps, match?.Reason, (match?.Candidates ?? []).Count > 1
                    ? match!.Candidates.Select(x => new SimulatedCandidate(x.Account, x.Name)).ToList() : [],
                posting, receipts, log);
        }
        finally
        {
            try { await tx.RollbackAsync(CancellationToken.None); }
            catch (InvalidOperationException) { /* already rolled back by the server after an error */ }
            await tx.DisposeAsync();
        }
    }

    private static async Task<IEnumerable<T>> Safe<T>(Func<Task<IEnumerable<T>>> read)
    {
        try { return await read(); }
        catch (Exception e) when (e is SqlException or InvalidOperationException) { return []; }
    }

    private async Task<decimal?> Owed(SqlConnection c, DbTransaction tx, string account, int year, CancellationToken ct)
    {
        var rowId = await c.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT TOP (1) idbalance FROM dbo.balance WHERE account = @account AND [year] = @year ORDER BY idbalance",
            new { account = StoreSql.Ansi(account, 45), year }, tx, cancellationToken: ct));
        return rowId is { } r ? (await SqlBillingStore.ReminderSources(c, tx, [r], BusinessTime.Today(clock.GetUtcNow()), ct)).FirstOrDefault()?.Balance : null;
    }
}
