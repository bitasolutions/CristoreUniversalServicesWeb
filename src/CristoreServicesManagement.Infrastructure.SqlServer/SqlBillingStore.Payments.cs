using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M13 regular-customer payments (port of the desktop payment entry: one paidtoday row and one statement line per payment). Owner,
/// Current owner rule: a payment is FOR a chosen open month in the current EAT year; its payment date must be in that year. The amount goes into that
/// month (a lump sum is never split: the balance shows what it covers). All writes go through RegularPaymentPoster under BillingLock;
/// numbers share the RCT- receipt series (M12).
/// </summary>
public sealed partial class SqlBillingStore
{
    private const string PaymentSelect = """
        SELECT p.id AS Id, p.number AS Number, p.account AS Account, ISNULL(c.name,'') AS Name, p.[date] AS [Date], p.[year] AS [Year], ISNULL(CAST(p.paidmonth AS int), MONTH(p.[date])) AS [Month], p.amount AS Amount,
          p.mode AS Mode, a.name AS AccountName, p.reference AS Reference, p.notes AS Notes, p.username AS Username, p.recordedutc AS RecordedUtc,
          CAST(CASE WHEN v.paymentid IS NULL THEN 0 ELSE 1 END AS bit) AS Reversed, v.reason AS ReverseReason, v.username AS ReversedBy
        FROM dbo.regular_payment p
        JOIN dbo.money_account a ON a.id=p.accountid
        LEFT JOIN dbo.customer c ON c.account=p.account
        LEFT JOIN dbo.regular_payment_reversal v ON v.paymentid=p.id
        """;

    private sealed record PaymentRow(int Id, string Number, string Account, string Name, DateTime Date, int Year, int Month, decimal Amount, string Mode, string AccountName,
        string? Reference, string? Notes, string Username, DateTime RecordedUtc, bool Reversed, string? ReverseReason, string? ReversedBy);

    private static RegularPaymentView PaymentOf(PaymentRow r, IReadOnlyList<PaymentEffectView> effects) => new(r.Id, r.Number, r.Account, r.Name, r.Date, r.Year, r.Month,
        r.Amount, r.Mode, r.AccountName, r.Reference, r.Notes, r.Username, r.RecordedUtc, r.Reversed, r.ReverseReason, r.ReversedBy, effects);

    public async Task<IReadOnlyList<RegularCustomerView>> Customers(string? search, CancellationToken ct)
    {
        var today = Today;
        await using var c = await Open(ct);
        var rows = await c.QueryAsync<(string Account, string Name, string? Contact, string? EstateName, string? HouseNo, string Status, decimal Charges,
            int? Year, int? StartingMonth, decimal? RowCharges, decimal? Bf, decimal? Received)>(new CommandDefinition($"""
            SELECT TOP (20) c.account, c.name, c.contact1, e.estate, c.gate_house_no, c.status, c.charges, b.[year], b.StartingMonth, b.charges, b.bf, b.Received
            FROM dbo.customer c
            LEFT JOIN dbo.estate e ON e.id=c.estateid
            CROSS APPLY (SELECT TOP (1) b.[year], b.StartingMonth, b.charges, b.bf, {Received} AS Received
                         FROM dbo.balance b WHERE b.account=c.account ORDER BY b.[year] DESC, b.idbalance) b
            WHERE (@pattern IS NULL OR c.name LIKE @pattern OR c.account LIKE @pattern OR c.contact1 LIKE @pattern OR c.gate_house_no LIKE @pattern)
            ORDER BY c.name, c.account
            """, new { pattern = Search(search) }, cancellationToken: ct));
        return rows.Select(r =>
        {
            // Months billed so far: a closed year counts all twelve, the current year up to this month, a future year none.
            var upTo = r.Year < today.Year ? 12 : r.Year == today.Year ? today.Month : 0;
            var months = Math.Max(0, upTo - Math.Clamp(r.StartingMonth ?? 1, 1, 12) + 1);
            decimal? balance = r.Year is null ? null : months * (r.RowCharges ?? 0) + (r.Bf ?? 0) - (r.Received ?? 0);
            return new RegularCustomerView(r.Account, r.Name, r.Contact, r.EstateName, r.HouseNo ?? "", r.Status, r.Charges, r.Year, balance);
        }).ToList();
    }

    public async Task<RegularPaymentPage> Payments(string? search, DateTime? from, DateTime? to, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        if (from is { } f && to is { } t && f.Date > t.Date) throw new ArgumentException("The From date must be on or before the To date.");
        var args = new { pattern = Search(search), from = from?.Date, to = to?.Date, skip, take };
        var cte = $"WITH x AS ({PaymentSelect}) ";
        const string where = """
            WHERE (@from IS NULL OR x.[Date] >= @from) AND (@to IS NULL OR x.[Date] <= @to)
              AND (@pattern IS NULL OR x.Number LIKE @pattern OR x.Account LIKE @pattern OR x.Name LIKE @pattern OR x.Reference LIKE @pattern)
            """;
        await using var c = await Open(ct);
        var totals = await c.QuerySingleAsync<(int Total, decimal? Amount)>(new CommandDefinition(
            cte + $"SELECT COUNT(*), SUM(CASE WHEN x.Reversed=0 THEN x.Amount ELSE 0 END) FROM x {where}", args, cancellationToken: ct));
        var rows = await c.QueryAsync<PaymentRow>(new CommandDefinition(
            cte + $"SELECT * FROM x {where} ORDER BY x.[Date] DESC, x.Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct));
        return new(rows.Select(r => PaymentOf(r, [])).ToList(), totals.Total, totals.Amount ?? 0);
    }

    public async Task<RegularPaymentView?> Payment(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await FullPayment(c, null, id, ct);
    }

    public async Task<RegularPaymentView> ReceivePayment(RegularPaymentInput input, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await BillingLock.Take(c, tx, ct);
        var view = await ReceivePaymentInTransaction(c, tx, input, actor, ct);
        await tx.CommitAsync(ct);
        return view;
    }

    /// <summary><paramref name="automatic"/> (M24 auto matching): username "auto" and no audit event, which needs a real user; the automation log records it.</summary>
    private async Task<RegularPaymentView> ReceivePaymentInTransaction(SqlConnection c, DbTransaction tx, RegularPaymentInput input, Actor actor, CancellationToken ct, bool automatic = false)
    {
        if (input is null) throw new ArgumentException("Payment details are required.");
        var today = Today;
        var date = ExpenseRules.Date(input.Date, today, "Payment date");
        var amount = BillingRules.Amount(input.Amount);
        var mode = MoneyRules.Mode(input.Mode);
        var reference = MoneyRules.Reference(mode, input.Reference);
        var notes = ExpenseRules.Optional(input.Notes, 255, "Notes");
        var accountNo = (input.Account ?? "").Trim();
        if (accountNo.Length is 0 or > 45) throw new ArgumentException("Choose a customer.");
        if (input.Month is not (>= 1 and <= 12)) throw new ArgumentException("Choose the month being paid for.");
        var month = input.Month.Value;
        var column = BillingRules.MonthColumn(month);

        var customer = await c.QuerySingleOrDefaultAsync<(string Account, string Name)?>(new CommandDefinition(
            "SELECT account, name FROM dbo.customer WHERE account=@accountNo", new { accountNo = Ansi(accountNo, 45) }, tx, cancellationToken: ct))
            ?? throw new ArgumentException("Choose a customer.");
        var payable = await PayableYear(c, tx, customer.Account, today, ct);
        var year = input.Year ?? payable;
        BillingRules.RequirePaymentYear(year, payable, date, today);
        var row = await c.QuerySingleOrDefaultAsync<(int StartingMonth, decimal Paid)?>(new CommandDefinition($"""
            SELECT TOP (1) CASE WHEN StartingMonth BETWEEN 1 AND 12 THEN StartingMonth ELSE 1 END, ISNULL([{column}],0)
            FROM dbo.balance WITH (UPDLOCK, HOLDLOCK) WHERE account=@account AND [year]=@year ORDER BY idbalance
            """, new { account = Ansi(customer.Account, 45), year }, tx, cancellationToken: ct))
            ?? throw new ArgumentException($"Generate {year} billing first.");
        if (month < row.StartingMonth)
            throw new ArgumentException($"{BillingRules.MonthName(month)} {year} is before this customer's first billed month ({BillingRules.MonthName(row.StartingMonth)}).");
        if (row.Paid > 0)
            throw new ArgumentException($"{BillingRules.MonthName(month)} {year} already has a payment. Choose a month with nothing paid, or ask someone who may edit months to change it.");
        // M14: one code across regular/desktop payments and unreversed invoice receipts.
        if (mode == "M-Pesa") await MpesaReferenceGuard.EnsureAvailable(c, tx, reference, ct);

        var moneyAccount = await MoneyLedger.AccountFor(c, tx, mode, input.AccountId, ct);
        var number = InvoiceRules.Number("RCT", await NextNumber(c, tx, "Receipt", ct));
        var username = automatic ? AutoUsername : await Username(c, tx, actor, ct);
        var id = await RegularPaymentPoster.Post(c, tx,
            new(number, customer.Account, customer.Name, date, year, month, amount, mode, moneyAccount.Id, reference, notes, username), today, NowUtc, ct);
        if (!automatic) await Audit(c, tx, clock, actor, "RegularPaymentReceived", "RegularPayment", id, new { number, customer.Account, date, year, month, amount, mode, moneyAccount = moneyAccount.Name, reference }, ct);
        var view = (await FullPayment(c, tx, id, ct))!;
        return view;
    }

    public async Task<RegularPaymentView?> ReversePayment(int id, RegularPaymentReverseInput input, Actor actor, CancellationToken ct)
    {
        var reason = ExpenseRules.Optional(input?.Reason, 150, "Reason") ?? throw new ArgumentException("Give a reason for reversing the payment.");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await BillingLock.Take(c, tx, ct);
        if (await FullPayment(c, tx, id, ct) is not { } before) return null;
        if (before.Reversed) throw new ArgumentException("This payment is already reversed.");
        if (before.Year < Today.Year) BillingRules.RequireCurrentPaymentYear(before.Year, Today, Today); // a later year (next year generated) may be reversed too
        // Reversing takes the amount back off the month; after a direct edit set that month, that would undo part of the edit.
        if (await c.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT COUNT(*) FROM dbo.regular_month_edit WHERE account=@Account AND [year]=@Year AND [month]=@Month AND recordedutc >= @RecordedUtc
                """, new { Account = Ansi(before.Account, 45), before.Year, Month = (byte)before.Month, before.RecordedUtc }, tx, cancellationToken: ct)) > 0)
            throw new ArgumentException($"{BillingRules.MonthName(before.Month)} {before.Year} was edited after this payment. Edit the month instead of reversing the payment.");
        var username = await Username(c, tx, actor, ct);
        await RegularPaymentPoster.Reverse(c, tx, id, reason, username, Today, NowUtc, ct);
        // M14: release only the source receipt linked to this payment, retaining all match/reversal history.
        var mpesaId = await c.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT mpesaid FROM dbo.mpesa_billing_payment WHERE paymentid=@id", new { id }, tx, cancellationToken: ct));
        if (mpesaId is { } sourceId)
        {
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.mpesa_details SET status=0 WHERE idvouchermpesa=@sourceId", new { sourceId }, tx, cancellationToken: ct));
            await Audit(c, tx, clock, actor, "MpesaPaymentUnmatched", "MpesaPayment", sourceId, new { paymentId = id, before.Number, reason }, ct);
        }
        await Audit(c, tx, clock, actor, "RegularPaymentReversed", "RegularPayment", id, new { before.Number, before.Account, before.Amount, reason }, ct);
        var after = (await FullPayment(c, tx, id, ct))!;
        await tx.CommitAsync(ct);
        return after;
    }

    private static async Task<RegularPaymentView?> FullPayment(SqlConnection c, DbTransaction? tx, int id, CancellationToken ct)
    {
        var row = await c.QuerySingleOrDefaultAsync<PaymentRow>(new CommandDefinition(PaymentSelect + " WHERE p.id=@id", new { id }, tx, cancellationToken: ct));
        if (row is null) return null;
        var effects = await c.QueryAsync<PaymentEffectView>(new CommandDefinition("""
            SELECT reversal AS Reversal, tablename AS [Table], rowid AS RowId, columnname AS [Column], [before] AS Before, [after] AS After
            FROM dbo.regular_payment_effect WHERE paymentid=@id ORDER BY id
            """, new { id }, tx, cancellationToken: ct));
        return PaymentOf(row, effects.ToList());
    }
}
