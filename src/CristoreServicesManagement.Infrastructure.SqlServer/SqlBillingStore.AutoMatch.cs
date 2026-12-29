using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M24 automatic matching of API payments (never SMS rows). Paybill: system account number, then ID number, then phone.
/// Buy Goods: saved M-Pesa name or phone (the M14 suggestion rule). Posts only when exactly one customer matches, to the first
/// unpaid billed month of the current year; anything else is left for manual matching with the reason in the automation log.
/// </summary>
public sealed partial class SqlBillingStore : IAutoMatchStore
{
    internal const string AutoUsername = "auto";

    internal sealed record PendingMatch(int InboxId, int? MpesaId, string TransactionNumber, decimal? Amount, int? Status, string? Name,
        string? Tel, string? BillRef, string? TransactionDate, bool AutoMatch, bool IsPaybill);

    internal sealed record MatchCandidate(int Id, string Account, string Name, string? Contact1, string? Contact2, string? MpesaName);

    internal sealed record Found(MatchCandidate? Customer, string Reason, int Count, IReadOnlyList<MatchCandidate> All);

    public async Task<int> MatchPending(int max, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var ids = (await c.QueryAsync<int>(new CommandDefinition(
            "SELECT TOP (@max) id FROM dbo.payment_inbox WITH (READPAST) WHERE matchstate = 'pending' ORDER BY id", new { max }, cancellationToken: ct))).ToList();
        var tried = 0;
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (await MatchOne(c, id, ct)) tried++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // An unexpected error (database error, bad data) must not block every later payment: this one is left for
                // manual matching and the error is logged. MatchOne's transaction has already rolled back.
                await GiveUp(c, id, e.Message, ct);
                tried++;
            }
        }
        return tried;
    }

    private async Task GiveUp(SqlConnection c, int inboxId, string error, CancellationToken ct)
    {
        await using var tx = await c.BeginTransactionAsync(ct);
        var reference = await c.ExecuteScalarAsync<string?>(new CommandDefinition("""
            UPDATE dbo.payment_inbox SET matchstate = 'skipped', matchedutc = @now OUTPUT inserted.transactionid WHERE id = @inboxId AND matchstate = 'pending'
            """, new { inboxId, now = NowUtc }, tx, cancellationToken: ct));
        if (reference is not null)
            await AutomationLogSql.Write(c, tx, new(AutomationKinds.Match, "failed", null, null, null, reference,
                "Could not match; match it by hand. " + (error.Length > 300 ? error[..300] : error), null), clock, ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>M26: what one matching attempt decided (the simulator shows it; MatchPending only needs the state and entry).</summary>
    internal sealed record MatchResult(string State, AutomationLogEntry Entry, string? Account, string? Name, string? Reason, int Year, int? Month,
        IReadOnlyList<MatchCandidate> Candidates, PendingMatch Row);

    private async Task<bool> MatchOne(SqlConnection c, int inboxId, CancellationToken ct)
    {
        await using var tx = await c.BeginTransactionAsync(ct);
        if (await MatchInTransaction(c, tx, inboxId, ct) is null) return false;
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>M26: one matching attempt inside the caller's transaction (billing lock, decision, thanks, inbox update, log); null when not pending.</summary>
    internal async Task<MatchResult?> MatchInTransaction(SqlConnection c, DbTransaction tx, int inboxId, CancellationToken ct)
    {
        await BillingLock.Take(c, tx, ct);
        var row = await c.QuerySingleOrDefaultAsync<PendingMatch>(new CommandDefinition("""
            SELECT i.id AS InboxId, m.idvouchermpesa AS MpesaId, i.transactionid AS TransactionNumber, m.amount AS Amount, m.status AS Status,
                   NULLIF(LTRIM(RTRIM(m.customer_name)),'') AS Name, NULLIF(LTRIM(RTRIM(m.tel)),'') AS Tel, m.BillRefNumber AS BillRef,
                   m.transaction_date AS TransactionDate,
                   ISNULL((SELECT TOP (1) AutoMatch FROM dbo.company_details ORDER BY idcompany), CAST(0 AS bit)) AS AutoMatch,
                   ISNULL((SELECT TOP (1) IsPaybill FROM dbo.tblMpesaApiAuth ORDER BY Id), CAST(1 AS bit)) AS IsPaybill
            FROM dbo.payment_inbox i WITH (UPDLOCK, ROWLOCK)
            LEFT JOIN dbo.mpesa_details m WITH (UPDLOCK) ON m.idvouchermpesa = i.mpesaid
            WHERE i.id = @inboxId AND i.matchstate = 'pending'
            """, new { inboxId }, tx, cancellationToken: ct));
        if (row is null) return null;

        var result = await Decide(c, tx, row, ct);
        var (state, entry) = (result.State, result.Entry);
        // Left unmatched (and not matched by hand meanwhile): a Buy Goods payer may still be thanked.
        if (state == "skipped" && row.MpesaId is { } mpesaId && row.Status != 1)
            await ReceiptSql.EnqueueThanks(c, tx, clock, mpesaId, false, ct);
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.payment_inbox SET matchstate = @state, matchedutc = @now WHERE id = @inboxId",
            new { state, now = NowUtc, inboxId }, tx, cancellationToken: ct));
        await AutomationLogSql.Write(c, tx, entry, clock, ct);
        return result;
    }

    private async Task<MatchResult> Decide(SqlConnection c, DbTransaction tx, PendingMatch row, CancellationToken ct)
    {
        var year = Today.Year;
        var reason = (string?)null; IReadOnlyList<MatchCandidate> candidates = [];
        MatchResult Skip(string message, MatchCandidate? who = null) =>
            new("skipped", new(AutomationKinds.Match, "skipped", who?.Id, who?.Account ?? row.BillRef, row.Tel, row.TransactionNumber, message, null),
                who?.Account, who?.Name, reason, year, null, candidates, row);

        if (!row.AutoMatch) return Skip("Auto matching is off");
        if (row.MpesaId is null) return Skip("The payment is no longer in the M-Pesa list");
        if (row.Status == 1) return Skip("Already matched");
        if (row.Amount is null) return Skip("The payment has no amount");

        var found = await FindCustomer(c, tx, row, ct);
        reason = found.Reason.Length > 0 ? found.Reason : null; candidates = found.All;
        if (found.Customer is not { } customer)
            return Skip(found.Count == 0 ? "No match" : $"{found.Count} candidates");

        var today = Today;
        year = await PayableYear(c, tx, customer.Account, today, ct); // next year's list, once generated, takes the payments
        var balance = await c.QueryFirstOrDefaultAsync<(int StartingMonth, decimal M1, decimal M2, decimal M3, decimal M4, decimal M5, decimal M6,
            decimal M7, decimal M8, decimal M9, decimal M10, decimal M11, decimal M12)?>(new CommandDefinition("""
            SELECT TOP (1) CASE WHEN StartingMonth BETWEEN 1 AND 12 THEN StartingMonth ELSE 1 END,
                   ISNULL(january,0), ISNULL(february,0), ISNULL(march,0), ISNULL(april,0), ISNULL(may,0), ISNULL(june,0),
                   ISNULL(july,0), ISNULL(august,0), ISNULL(september,0), ISNULL(october,0), ISNULL(november,0), ISNULL(december,0)
            FROM dbo.balance WHERE account = @account AND [year] = @year ORDER BY idbalance
            """, new { account = StoreSql.Ansi(customer.Account, 45), year }, tx, cancellationToken: ct));
        if (balance is not { } b) return Skip($"No {year} billing", customer);
        var month = AutoMatchRules.FirstOpenMonth(b.StartingMonth, [b.M1, b.M2, b.M3, b.M4, b.M5, b.M6, b.M7, b.M8, b.M9, b.M10, b.M11, b.M12]);
        if (month is null) return Skip($"No unpaid billed month in {year}", customer);

        await tx.SaveAsync("automatch", ct);
        try
        {
            await PostMatch(c, tx, row.MpesaId.Value, row.TransactionNumber, row.Amount.Value, customer.Account,
                AutoMatchRules.PostingDate(row.TransactionDate, today), year, month.Value, new Actor(0, "auto-match"), true, ct);
        }
        catch (Exception e) when (e is ArgumentException or ConcurrencyConflictException)
        {
            await tx.RollbackAsync("automatch", ct);
            return Skip(e.Message, customer);
        }
        return new("done", new(AutomationKinds.Match, "done", customer.Id, customer.Account, row.Tel, row.TransactionNumber,
            $"Matched to {customer.Account} {customer.Name} for {BillingRules.MonthName(month.Value)} {year} by {found.Reason}", null),
            customer.Account, customer.Name, found.Reason, year, month.Value, found.All, row);
    }

    internal static async Task<Found> FindCustomer(SqlConnection c, DbTransaction tx, PendingMatch row, CancellationToken ct)
    {
        const string select = "SELECT idcustomer AS Id, account AS Account, ISNULL(name,'') AS Name, contact1 AS Contact1, contact2 AS Contact2, mpesaname AS MpesaName FROM dbo.customer ";
        async Task<List<MatchCandidate>> Query(string where, object args) =>
            (await c.QueryAsync<MatchCandidate>(new CommandDefinition(select + where, args, tx, cancellationToken: ct))).AsList();

        async Task<List<MatchCandidate>> ByPhone()
        {
            var tel = PaymentIntakeRules.RealPhone(row.Tel);
            if (tel is null) return [];
            var last9 = tel[1..];
            var rows = await Query("WHERE RIGHT(LTRIM(RTRIM(contact1)),9) = @last9 OR RIGHT(LTRIM(RTRIM(contact2)),9) = @last9", new { last9 });
            return rows.Where(r => CustomerRules.PhoneKey(r.Contact1) == tel || CustomerRules.PhoneKey(r.Contact2) == tel).ToList();
        }

        static Found Decided(List<MatchCandidate> list, string reason) =>
            list.Count == 1 ? new(list[0], reason, 1, list) : new(null, reason, list.Count, list);

        if (row.IsPaybill)
        {
            var reference = SystemAccountRules.Match(row.BillRef);
            if (reference.Length is > 0 and <= 30)
            {
                var bySystem = await Query("WHERE SystemAccountNo = @reference", new { reference });
                if (bySystem.Count > 0) return Decided(bySystem, "system account number");
                var byId = await Query("WHERE IdNo = @reference", new { reference });
                if (byId.Count > 0) return Decided(byId, "ID number");
            }
            return Decided(await ByPhone(), "phone");
        }

        // Buy Goods: the M14 suggestion rule (saved M-Pesa name, or tel number), distinct customers.
        var byName = row.Name is null ? [] : await Query("WHERE mpesaname = @name", new { name = row.Name });
        var all = byName.Concat(await ByPhone()).DistinctBy(x => x.Id).ToList();
        if (all.Count != 1) return new(null, "", all.Count, all);
        return new(all[0], byName.Any(x => x.Id == all[0].Id) ? "M-Pesa name" : "phone", 1, all);
    }

    /// <summary>M24: the receipt is queued in the matching transaction, so a match that rolls back queues nothing.</summary>
    private Task<ReceiptNotice?> EnqueueReceipt(SqlConnection c, DbTransaction tx, int mpesaId, RegularPaymentView payment, bool automatic, CancellationToken ct) =>
        ReceiptSql.EnqueueReceipt(c, tx, clock, mpesaId, payment, automatic, ct);
}
