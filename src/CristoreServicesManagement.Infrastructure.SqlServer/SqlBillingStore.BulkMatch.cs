using System.Data;
using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M28 "Match several" (desktop MatchPayments: Find Matching, Update Matched). Works whether automatic matching is on or off and
/// for SMS and API payments. The proposal uses the M24 rules (FindCustomer); API rows follow the tenant's Paybill/Buy Goods rule,
/// SMS rows the Buy Goods rule (saved M-Pesa name, then phone). Posting re-checks each payment and its customer in its own
/// transaction with the manual-match checks, so one failure skips only that payment.
/// </summary>
public sealed partial class SqlBillingStore
{
    public const int BulkMatchMax = 200;

    private sealed record BulkSource(int Id, string TransactionNumber, string? Name, DateTime? EntryDate, string? Tel, decimal? Amount, int? Status,
        string? BillRef, string? TransactionDate, bool FromApi, int MatchRevision);

    private const string BulkColumns = """
        idvouchermpesa AS Id, transaction_number AS TransactionNumber, NULLIF(LTRIM(RTRIM(customer_name)),'') AS Name, entry_date AS EntryDate,
        NULLIF(LTRIM(RTRIM(tel)),'') AS Tel, amount AS Amount, status AS Status, BillRefNumber AS BillRef, transaction_date AS TransactionDate,
        CONVERT(bit, ISNULL(FromApi,0)) AS FromApi,
        (SELECT ISNULL(MAX(b.paymentid),0) FROM dbo.mpesa_billing_payment b WHERE b.mpesaid=mpesa_details.idvouchermpesa) AS MatchRevision
        """;

    private static PendingMatch AsPending(BulkSource s, bool tenantPaybill) =>
        new(0, s.Id, s.TransactionNumber, s.Amount, s.Status, s.Name, s.Tel, s.BillRef, s.TransactionDate, true, s.FromApi && tenantPaybill);

    private static Task<bool> TenantPaybill(SqlConnection c, DbTransaction tx, CancellationToken ct) =>
        c.QuerySingleAsync<bool>(new CommandDefinition("SELECT ISNULL((SELECT TOP (1) IsPaybill FROM dbo.tblMpesaApiAuth ORDER BY Id), CAST(1 AS bit))",
            transaction: tx, cancellationToken: ct));

    /// <summary>The year monthly payments for this customer go to (BillingRules.PayableYear): its latest balance year after today's, otherwise today's.</summary>
    internal static async Task<int> PayableYear(SqlConnection c, DbTransaction? tx, string account, DateTime today, CancellationToken ct) =>
        BillingRules.PayableYear(await c.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT MAX([year]) FROM dbo.balance WHERE account = @account", new { account = StoreSql.Ansi(account, 45) }, tx, cancellationToken: ct)), today);

    /// <summary>The customer's balance row for the year: whether it exists, and its open months (nothing paid) from the starting month.</summary>
    internal static async Task<(bool Billed, IReadOnlyList<int> Open)> OpenMonths(SqlConnection c, DbTransaction tx, string account, int year, CancellationToken ct)
    {
        var b = await c.QueryFirstOrDefaultAsync<(int StartingMonth, decimal M1, decimal M2, decimal M3, decimal M4, decimal M5, decimal M6,
            decimal M7, decimal M8, decimal M9, decimal M10, decimal M11, decimal M12)?>(new CommandDefinition("""
            SELECT TOP (1) CASE WHEN StartingMonth BETWEEN 1 AND 12 THEN StartingMonth ELSE 1 END,
                   ISNULL(january,0), ISNULL(february,0), ISNULL(march,0), ISNULL(april,0), ISNULL(may,0), ISNULL(june,0),
                   ISNULL(july,0), ISNULL(august,0), ISNULL(september,0), ISNULL(october,0), ISNULL(november,0), ISNULL(december,0)
            FROM dbo.balance WHERE account = @account AND [year] = @year ORDER BY idbalance
            """, new { account = StoreSql.Ansi(account, 45), year }, tx, cancellationToken: ct));
        if (b is not { } r) return (false, []);
        decimal[] months = [r.M1, r.M2, r.M3, r.M4, r.M5, r.M6, r.M7, r.M8, r.M9, r.M10, r.M11, r.M12];
        return (true, Enumerable.Range(r.StartingMonth, 13 - r.StartingMonth).Where(m => months[m - 1] <= 0).ToList());
    }

    public async Task<IReadOnlyList<BulkMatchRow>> BulkMatchPreview(BulkMatchQuery q, CancellationToken ct)
    {
        if (q is null) throw new ArgumentException("Matching details are required.");
        if (q.Month is { } m && m is < 1 or > 12) throw new ArgumentException("Choose a month from January to December.");
        if (q.From is { } f && q.To is { } t && f.Date > t.Date) throw new ArgumentException("The from date must be on or before the to date.");
        var term = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim();
        if (term is { Length: > 100 }) throw new ArgumentException("Search must be at most 100 characters.");
        var pattern = term is null ? null : "%" + term.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";
        var today = Today;

        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var paybill = await TenantPaybill(c, tx, ct);
        var sources = (await c.QueryAsync<BulkSource>(new CommandDefinition($"""
            SELECT TOP (@max) {BulkColumns} FROM dbo.mpesa_details
            WHERE ISNULL(status,0)<>1 AND (@from IS NULL OR entry_date>=@from) AND (@to IS NULL OR entry_date<=@to)
              AND (@pattern IS NULL OR customer_name LIKE @pattern OR transaction_number LIKE @pattern OR tel LIKE @pattern)
            ORDER BY entry_date, idvouchermpesa
            """, new { max = BulkMatchMax, from = q.From?.Date, to = q.To?.Date, pattern = StoreSql.Ansi(pattern, 255) }, tx, cancellationToken: ct))).AsList();

        // First-unpaid mode: two payments from one customer are shown on consecutive open months, as posting will do.
        var taken = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<BulkMatchRow>(sources.Count);
        foreach (var s in sources)
        {
            BulkMatchRow Row(bool ready, string reason, MatchCandidate? who = null, int? month = null, int? forYear = null) =>
                new(s.Id, s.TransactionNumber, s.EntryDate, s.Name, s.Tel, s.Amount, s.FromApi, who?.Account, who?.Name, forYear ?? today.Year, month, ready, reason, s.MatchRevision);
            if (s.Amount is null) { rows.Add(Row(false, "The payment has no amount")); continue; }
            var found = await FindCustomer(c, tx, AsPending(s, paybill), ct);
            if (found.Customer is not { } customer) { rows.Add(Row(false, found.Count == 0 ? "No match" : $"{found.Count} candidates")); continue; }
            var payable = await PayableYear(c, tx, customer.Account, today, ct);
            var (billed, open) = await OpenMonths(c, tx, customer.Account, payable, ct);
            if (!billed) { rows.Add(Row(false, $"No {payable} billing", customer, null, payable)); continue; }
            int? month = q.Month;
            if (month is null)
            {
                var used = taken.GetValueOrDefault(customer.Account);
                if (used >= open.Count) { rows.Add(Row(false, $"No unpaid billed month in {payable}", customer, null, payable)); continue; }
                month = open[used]; taken[customer.Account] = used + 1;
            }
            rows.Add(Row(true, "by " + found.Reason, customer, month, payable));
        }
        await tx.RollbackAsync(ct);
        return rows;
    }

    public async Task<BulkMatchResult> BulkMatch(BulkMatchRequest request, Actor actor, CancellationToken ct)
    {
        var items = request?.Items ?? [];
        if (items.Count == 0) throw new ArgumentException("Tick at least one payment to match.");
        if (items.Count > BulkMatchMax) throw new ArgumentException($"Match at most {BulkMatchMax} payments at a time.");
        if (items.Any(i => i.Month is < 1 or > 12)) throw new ArgumentException("Choose a month from January to December.");
        if (items.Select(i => i.Id).Distinct().Count() != items.Count) throw new ArgumentException("A payment is listed twice.");

        var matched = 0;
        var skipped = new List<BulkMatchSkip>();
        var receiptsOn = false; var sending = 0;
        var notSent = new List<BulkMatchSkip>();
        await using var c = await Open(ct);
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            await using var tx = await c.BeginTransactionAsync(ct);
            try
            {
                var (reason, receipt) = await BulkMatchOne(c, tx, item, actor, ct);
                if (reason is null)
                {
                    await tx.CommitAsync(ct); matched++;
                    if (receipt is not null) { receiptsOn = true; if (receipt.Sending) sending++; else notSent.Add(new(item.Id, item.ExpectedTransactionNumber, receipt.Reason ?? "")); }
                }
                else { await tx.RollbackAsync(ct); skipped.Add(new(item.Id, item.ExpectedTransactionNumber, reason)); }
            }
            catch (Exception e) when (e is ArgumentException or ConcurrencyConflictException)
            {
                await tx.RollbackAsync(ct);
                skipped.Add(new(item.Id, item.ExpectedTransactionNumber, e.Message));
            }
        }
        return new(matched, skipped, receiptsOn ? new BulkReceiptSummary(sending, notSent) : null);
    }

    /// <summary>One ticked payment: Reason null when posted (with what happened to its receipt), otherwise why it was skipped (the caller rolls back).</summary>
    private async Task<(string? Reason, ReceiptNotice? Receipt)> BulkMatchOne(SqlConnection c, DbTransaction tx, BulkMatchItem item, Actor actor, CancellationToken ct)
    {
        await BillingLock.Take(c, tx, ct);
        var s = await c.QuerySingleOrDefaultAsync<BulkSource>(new CommandDefinition(
            $"SELECT {BulkColumns} FROM dbo.mpesa_details WITH (UPDLOCK, HOLDLOCK) WHERE idvouchermpesa=@Id", new { item.Id }, tx, cancellationToken: ct));
        if (s is null) return ("The payment is no longer in the M-Pesa list", null);
        if (s.Status == 1) return ("Already matched", null);
        if (await c.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM dbo.mpesa_billing_payment m
            WHERE m.mpesaid=@Id AND NOT EXISTS (SELECT 1 FROM dbo.regular_payment_reversal r WHERE r.paymentid=m.paymentid)
            """, new { item.Id }, tx, cancellationToken: ct)) > 0) return ("Already matched", null);
        if (s.Amount is null || s.Amount != item.ExpectedAmount || !string.Equals(s.TransactionNumber, item.ExpectedTransactionNumber, StringComparison.Ordinal)
            || s.MatchRevision != item.ExpectedMatchRevision)
            return ("Changed since the list was made; find matches again", null);

        var found = await FindCustomer(c, tx, AsPending(s, await TenantPaybill(c, tx, ct)), ct);
        if (found.Customer is not { } customer || !string.Equals(customer.Account, item.Account, StringComparison.OrdinalIgnoreCase))
            return ("The customer match changed; match it by hand", null);

        var today = Today;
        var month = item.Month;
        var year = await PayableYear(c, tx, customer.Account, today, ct);
        if (month is null)
        {
            var (billed, open) = await OpenMonths(c, tx, customer.Account, year, ct);
            if (!billed) return ($"No {year} billing", null);
            if (open.Count == 0) return ($"No unpaid billed month in {year}", null);
            month = open[0];
        }
        var payment = await PostMatch(c, tx, s.Id, s.TransactionNumber, s.Amount.Value, customer.Account,
            AutoMatchRules.PostingDate(s.TransactionDate, today), year, month.Value, actor, false, ct);
        await StoreSql.Audit(c, tx, clock, actor, "MpesaPaymentMatched", "MpesaPayment", s.Id,
            new { paymentId = payment.Id, payment.Number, payment.Account, payment.Year, payment.Month, payment.Date, payment.Amount, s.TransactionNumber, s.EntryDate, bulk = true }, ct);
        await AutomationLogSql.Write(c, tx, new(AutomationKinds.Match, "done", customer.Id, customer.Account, s.Tel, s.TransactionNumber,
            $"Matched to {customer.Account} {customer.Name} for {BillingRules.MonthName(month.Value)} {year} by {found.Reason} (Match several)", actor.Id), clock, ct);
        return (null, payment.Receipt);
    }
}
