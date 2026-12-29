using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// Owner, 21 December 2026: the desktop GeneralList lets a clerk type a month's amount straight into the grid. Here a billing.edit user
/// sets one month to a new amount: the difference is written the way the desktop writes it (paidtoday, statement), later years'
/// brought-forward follow, and it is income (rise) or a correction (drop) in the chosen money account. Each edit keeps who, when,
/// before, after and a reason, with every value it touched. Payments and edits are listed together as payment entries.
/// </summary>
public sealed partial class SqlBillingStore
{
    private const string EditSelect = """
        SELECT e.id AS Id, e.number AS Number, e.account AS Account, ISNULL(c.name,'') AS Name, e.[year] AS [Year], CAST(e.[month] AS int) AS [Month],
          e.[before] AS Before, e.[after] AS After, e.[date] AS [Date], e.mode AS Mode, a.name AS AccountName, e.reference AS Reference, e.reason AS Reason,
          e.username AS Username, e.recordedutc AS RecordedUtc
        FROM dbo.regular_month_edit e
        JOIN dbo.money_account a ON a.id=e.accountid
        LEFT JOIN dbo.customer c ON c.account=e.account
        """;

    private sealed record EditRow(int Id, string Number, string Account, string Name, int Year, int Month, decimal Before, decimal After, DateTime Date,
        string Mode, string AccountName, string? Reference, string Reason, string Username, DateTime RecordedUtc);

    public async Task<RegularMonthEditView?> EditMonth(int rowId, int month, RegularMonthEditInput input, Actor actor, CancellationToken ct)
    {
        if (input is null) throw new ArgumentException("Edit details are required.");
        if (month is < 1 or > 12) throw new ArgumentException("Choose a month from January to December.");
        var today = Today;
        var date = ExpenseRules.Date(input.Date, today, "Date");
        if (input.Amount < 0) throw new ArgumentException("The amount cannot be below zero.");
        var amount = input.Amount == 0 ? 0 : BillingRules.Amount(input.Amount);
        var mode = MoneyRules.Mode(input.Mode);
        var reference = ExpenseRules.Optional(input.Reference, MoneyRules.ReferenceMax, "Reference")?.ToUpperInvariant();
        var reason = ExpenseRules.Optional(input.Reason, 150, "Reason") ?? throw new ArgumentException("Give a reason for the change.");
        var column = BillingRules.MonthColumn(month);

        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await BillingLock.Take(c, tx, ct);
        var row = await c.QuerySingleOrDefaultAsync<(string Account, int Year, decimal Current)?>(new CommandDefinition($"""
            SELECT account, [year], ISNULL([{column}],0) FROM dbo.balance WITH (UPDLOCK, HOLDLOCK) WHERE idbalance=@rowId
            """, new { rowId }, tx, cancellationToken: ct));
        if (row is not { } r) return null;
        BillingRules.RequireCurrentPaymentYear(r.Year, date, today);
        var label = $"{BillingRules.MonthName(month)} {r.Year}";
        if (r.Current != input.Expected)
            throw new ConcurrencyConflictException($"{label} changed since you opened it (it is now {r.Current:N0}). Close and try again.");
        if (amount == r.Current) throw new ArgumentException($"{label} is already {r.Current:N0}.");

        var moneyAccount = await MoneyLedger.AccountFor(c, tx, mode, input.AccountId, ct);
        var number = InvoiceRules.Number("EDT", await NextNumber(c, tx, "MonthEdit", ct));
        var username = await Username(c, tx, actor, ct);
        var nowUtc = NowUtc;
        var id = await c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.regular_month_edit(number,account,balanceid,[year],[month],[before],[after],[date],mode,accountid,reference,reason,username,recordedutc)
            OUTPUT inserted.id
            VALUES(@number,@account,@rowId,@year,@month,@before,@after,@date,@mode,@accountId,@reference,@reason,@username,@nowUtc)
            """, new
        {
            number = Ansi(number, 12), account = Ansi(r.Account, 45), rowId, year = r.Year, month = (byte)month, before = r.Current, after = amount, date,
            mode = Ansi(mode, 15), accountId = moneyAccount.Id, reference = Ansi(reference, MoneyRules.ReferenceMax), reason = Ansi(reason, 150),
            username = Ansi(username, 45), nowUtc
        }, tx, cancellationToken: ct));
        await RegularPaymentPoster.EditMonth(c, tx, id,
            new(number, r.Account, rowId, r.Year, month, r.Current, amount, date, mode, moneyAccount.Id, reference, reason, username), today, nowUtc, ct);
        await Audit(c, tx, clock, actor, "RegularMonthEdited", "RegularMonthEdit", id,
            new { number, r.Account, r.Year, month, before = r.Current, after = amount, mode, moneyAccount = moneyAccount.Name, reason }, ct);
        var view = (await FullEdit(c, tx, id, ct))!;
        await tx.CommitAsync(ct);
        return view;
    }

    public async Task<RegularMonthEditView?> MonthEdit(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await FullEdit(c, null, id, ct);
    }

    private static async Task<RegularMonthEditView?> FullEdit(SqlConnection c, DbTransaction? tx, int id, CancellationToken ct)
    {
        var e = await c.QuerySingleOrDefaultAsync<EditRow>(new CommandDefinition(EditSelect + " WHERE e.id=@id", new { id }, tx, cancellationToken: ct));
        if (e is null) return null;
        var effects = await c.QueryAsync<PaymentEffectView>(new CommandDefinition("""
            SELECT CAST(0 AS bit) AS Reversal, tablename AS [Table], rowid AS RowId, columnname AS [Column], [before] AS Before, [after] AS After
            FROM dbo.regular_month_edit_effect WHERE editid=@id ORDER BY id
            """, new { id }, tx, cancellationToken: ct));
        return new(e.Id, e.Number, e.Account, e.Name, e.Year, e.Month, e.Before, e.After, e.Date, e.Mode, e.AccountName, e.Reference, e.Reason, e.Username,
            e.RecordedUtc, effects.ToList());
    }

    public async Task<PrintHeader> PrintHeader(CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await SqlInvoiceStore.Header(c, ct);
    }

    public async Task<IReadOnlyList<RegularOpenMonths>> OpenMonths(string account, CancellationToken ct)
    {
        var accountNo = (account ?? "").Trim();
        if (accountNo.Length is 0 or > 45) return [];
        await using var c = await Open(ct);
        var rows = await c.QueryAsync<(int Year, int StartingMonth, decimal Charges, decimal M1, decimal M2, decimal M3, decimal M4, decimal M5, decimal M6,
            decimal M7, decimal M8, decimal M9, decimal M10, decimal M11, decimal M12)>(new CommandDefinition("""
            SELECT [year], CASE WHEN StartingMonth BETWEEN 1 AND 12 THEN StartingMonth ELSE 1 END, ISNULL(charges,0),
                   ISNULL(january,0), ISNULL(february,0), ISNULL(march,0), ISNULL(april,0), ISNULL(may,0), ISNULL(june,0),
                   ISNULL(july,0), ISNULL(august,0), ISNULL(september,0), ISNULL(october,0), ISNULL(november,0), ISNULL(december,0)
            FROM dbo.balance WHERE account=@account AND [year]=@year ORDER BY idbalance
            """, new { account = Ansi(accountNo, 45), year = await PayableYear(c, null, accountNo, Today, ct) }, cancellationToken: ct));
        // A payment goes to the first row of its year (as in ReceivePayment), so only that row counts.
        return rows.GroupBy(r => r.Year).Select(g =>
        {
            var r = g.First();
            decimal[] months = [r.M1, r.M2, r.M3, r.M4, r.M5, r.M6, r.M7, r.M8, r.M9, r.M10, r.M11, r.M12];
            var open = Enumerable.Range(r.StartingMonth, 13 - r.StartingMonth).Where(m => months[m - 1] <= 0).ToList();
            return new RegularOpenMonths(r.Year, r.StartingMonth, r.Charges, months, open);
        }).ToList();
    }

    public async Task<PaymentEntryPage> Entries(string? search, DateTime? from, DateTime? to, string? mode, string? kind, int skip, int take, CancellationToken ct, string? account = null)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        if (from is { } f && to is { } t && f.Date > t.Date) throw new ArgumentException("The From date must be on or before the To date.");
        var modeValue = string.IsNullOrWhiteSpace(mode) ? null : MoneyRules.Mode(mode);
        var kindValue = string.IsNullOrWhiteSpace(kind) ? null
            : kind.Trim() switch { "Payment" or "payment" => "Payment", "Edit" or "edit" => "Edit", _ => throw new ArgumentException("Choose Payment or Edit.") };
        var args = new { pattern = Search(search), account = Ansi(string.IsNullOrWhiteSpace(account) ? null! : account.Trim(), 45), from = from?.Date, to = to?.Date, mode = modeValue, kind = kindValue, skip, take };
        const string cte = """
            WITH x AS (
              SELECT 'Payment' AS Kind, p.id AS Id, p.number AS Number, p.[date] AS [Date], p.recordedutc AS RecordedUtc, p.account AS Account,
                     ISNULL(c.name,'') AS Name, p.[year] AS [Year], ISNULL(CAST(p.paidmonth AS int), MONTH(p.[date])) AS [Month], p.amount AS Amount,
                     CAST(NULL AS decimal(15,2)) AS Before, CAST(NULL AS decimal(15,2)) AS After, p.mode AS Mode, a.name AS AccountName,
                     p.reference AS Reference, p.notes AS Note, p.username AS Username, CAST(CASE WHEN v.paymentid IS NULL THEN 0 ELSE 1 END AS bit) AS Reversed
              FROM dbo.regular_payment p
              JOIN dbo.money_account a ON a.id=p.accountid
              LEFT JOIN dbo.customer c ON c.account=p.account
              LEFT JOIN dbo.regular_payment_reversal v ON v.paymentid=p.id
              UNION ALL
              SELECT 'Edit', e.id, e.number, e.[date], e.recordedutc, e.account, ISNULL(c.name,''), e.[year], CAST(e.[month] AS int), e.[after]-e.[before],
                     e.[before], e.[after], e.mode, a.name, e.reference, e.reason, e.username, CAST(0 AS bit)
              FROM dbo.regular_month_edit e
              JOIN dbo.money_account a ON a.id=e.accountid
              LEFT JOIN dbo.customer c ON c.account=e.account)
            """;
        const string where = """
             WHERE (@from IS NULL OR x.[Date] >= @from) AND (@to IS NULL OR x.[Date] <= @to)
               AND (@mode IS NULL OR x.Mode=@mode) AND (@kind IS NULL OR x.Kind=@kind) AND (@account IS NULL OR x.Account=@account)
               AND (@pattern IS NULL OR x.Number LIKE @pattern OR x.Account LIKE @pattern OR x.Name LIKE @pattern OR x.Reference LIKE @pattern)
            """;
        await using var c = await Open(ct);
        var total = await c.QuerySingleAsync<int>(new CommandDefinition(cte + " SELECT COUNT(*) FROM x " + where, args, cancellationToken: ct));
        var byMode = (await c.QueryAsync<ModeTotal>(new CommandDefinition(cte + """
             SELECT x.Mode AS Mode, COUNT(*) AS [Count], SUM(x.Amount) AS Amount FROM x
            """ + where + " AND x.Reversed=0 GROUP BY x.Mode ORDER BY x.Mode", args, cancellationToken: ct))).ToList();
        var items = await c.QueryAsync<PaymentEntryView>(new CommandDefinition(cte + " SELECT * FROM x " + where +
            " ORDER BY x.RecordedUtc DESC, x.Kind, x.Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct));
        return new(items.ToList(), total, byMode.Sum(m => m.Amount), byMode);
    }
}
