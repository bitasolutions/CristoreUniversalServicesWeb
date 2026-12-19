using System.Data.Common;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M13: the only writer of a regular-customer payment and its reversal. A payment writes what the desktop writes (dbo.paidtoday row,
/// customer_statement "Payment" line, the received month's column of the payment year += amount), reduces the brought-forward of every
/// later year that was already generated, and records the money as income (dbo.money_movement, CustomerPayment). Every row it adds and
/// every value it changes is kept in dbo.regular_payment_effect with its before/after value. Callers validate and hold BillingLock.
/// </summary>
internal static class RegularPaymentPoster
{
    internal sealed record Payment(string Number, string Account, string Name, DateTime Date, decimal Amount, string Mode, int MoneyAccountId,
        string? Reference, string? Notes, string Username);

    private sealed record Effect(string Table, int RowId, string Column, decimal? Before, decimal? After);
    private const string NewRow = "(new row)";

    public static async Task<int> Post(SqlConnection c, DbTransaction tx, Payment p, DateTime today, DateTime nowUtc, CancellationToken ct)
    {
        var year = p.Date.Year;
        var column = BillingRules.MonthColumn(p.Date.Month);
        var paidMonth = BillingRules.PaidMonth(p.Date);
        var transactionNo = p.Reference ?? p.Number;
        var balanceId = await c.QuerySingleAsync<int>(new CommandDefinition(
            "SELECT TOP (1) idbalance FROM dbo.balance WITH (UPDLOCK, HOLDLOCK) WHERE account=@account AND [year]=@year ORDER BY idbalance",
            new { account = Ansi(p.Account, 45), year }, tx, cancellationToken: ct));
        var id = await c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.regular_payment(number,account,[date],[year],amount,mode,accountid,reference,notes,username,recordedutc) OUTPUT inserted.id
            VALUES(@number,@account,@date,@year,@amount,@mode,@accountId,@reference,@notes,@username,@nowUtc)
            """, new
        {
            number = Ansi(p.Number, 12), account = Ansi(p.Account, 45), date = p.Date, year, amount = p.Amount, mode = Ansi(p.Mode, 15), accountId = p.MoneyAccountId,
            reference = Ansi(p.Reference, MoneyRules.ReferenceMax), notes = Ansi(p.Notes, 255), username = Ansi(p.Username, 45), nowUtc
        }, tx, cancellationToken: ct));

        var effects = new List<Effect>();
        effects.Add(new("paidtoday", await PaidToday(c, tx, p.Date, p.Amount, p, paidMonth, transactionNo, today, ct), NewRow, null, p.Amount));
        effects.Add(new("customer_statement", await StatementLine(c, tx, p.Date, p.Amount, p.Account, paidMonth, transactionNo, year, today, ct), NewRow, null, p.Amount));
        effects.Add(await AddToColumn(c, tx, balanceId, column, p.Amount, ct));
        effects.AddRange(await AdjustLaterYears(c, tx, p.Account, year, -p.Amount, ct));
        var movement = await MoneyLedger.Record(c, tx, p.MoneyAccountId, p.Date, p.Amount, "CustomerPayment", id, $"Payment {p.Number} from {p.Account} {p.Name}", p.Username, nowUtc, ct);
        effects.Add(new("money_movement", movement, NewRow, null, p.Amount));
        await SaveEffects(c, tx, id, false, effects, ct);
        return id;
    }

    /// <summary>Writes the opposite of every effect of the payment; nothing is edited away or deleted.</summary>
    public static async Task Reverse(SqlConnection c, DbTransaction tx, int paymentId, string reason, string username, DateTime today, DateTime nowUtc, CancellationToken ct)
    {
        var p = await c.QuerySingleAsync<(string Number, string Account, DateTime Date, int Year, decimal Amount, int AccountId, string Mode)>(new CommandDefinition(
            "SELECT number, account, [date], [year], amount, accountid, mode FROM dbo.regular_payment WITH (UPDLOCK, HOLDLOCK) WHERE id=@paymentId",
            new { paymentId }, tx, cancellationToken: ct));
        var paidMonth = BillingRules.PaidMonth(p.Date);
        var memo = $"REV {p.Number}";
        var original = new Payment(p.Number, p.Account, "", p.Date, p.Amount, p.Mode, p.AccountId, null, null, username);
        var effects = new List<Effect>
        {
            new("paidtoday", await PaidToday(c, tx, today, -p.Amount, original, paidMonth, memo, today, ct), NewRow, null, -p.Amount),
            new("customer_statement", await StatementLine(c, tx, today, -p.Amount, p.Account, paidMonth, memo, p.Year, today, ct), NewRow, null, -p.Amount)
        };
        // The month total goes back on the row it was added to. Every later year that exists now reflects the payment, whether it was
        // adjusted when the payment was posted or generated afterwards (its brought-forward was computed from the received total), so
        // all of them get the amount back.
        var months = Enumerable.Range(1, 12).Select(BillingRules.MonthColumn).ToArray();
        var changed = await c.QueryAsync<(int RowId, string Column, decimal Before, decimal After)>(new CommandDefinition("""
            SELECT rowid, columnname, [before], [after] FROM dbo.regular_payment_effect
            WHERE paymentid=@paymentId AND reversal=0 AND tablename='balance' ORDER BY id
            """, new { paymentId }, tx, cancellationToken: ct));
        foreach (var e in changed.Where(e => months.Contains(e.Column)))
            effects.Add(await AddToColumn(c, tx, e.RowId, e.Column, e.Before - e.After, ct));
        effects.AddRange(await AdjustLaterYears(c, tx, p.Account, p.Year, p.Amount, ct));
        var movement = await MoneyLedger.Record(c, tx, p.AccountId, today, -p.Amount, "CustomerPayment", paymentId, $"Reversed {p.Number}: {reason}", username, nowUtc, ct);
        effects.Add(new("money_movement", movement, NewRow, null, -p.Amount));
        await c.ExecuteAsync(new CommandDefinition(
            "INSERT dbo.regular_payment_reversal(paymentid,reason,username,recordedutc) VALUES(@paymentId,@reason,@username,@nowUtc)",
            new { paymentId, reason = Ansi(reason, 150), username = Ansi(username, 45), nowUtc }, tx, cancellationToken: ct));
        await SaveEffects(c, tx, paymentId, true, effects, ct);
    }

    private static Task<int> PaidToday(SqlConnection c, DbTransaction tx, DateTime date, decimal amount, Payment p, string paidMonth, string transactionNo, DateTime today, CancellationToken ct) =>
        c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.paidtoday([date],amount,payment_id,username,entrydate,paidmode,customer,paidmonth,transactionno) OUTPUT inserted.idpaidtoday
            VALUES(@date,@amount,@number,@username,@today,@paidMode,@account,@paidMonth,@transactionNo)
            """, new
        {
            date, amount, number = Ansi(p.Number, 45), username = Ansi(p.Username, 45), today,
            paidMode = Ansi(BillingRules.DesktopPaidMode(p.Mode), 55), account = Ansi(p.Account, 50),
            paidMonth = Ansi(paidMonth, 50), transactionNo = Ansi(transactionNo, 100)
        }, tx, cancellationToken: ct));

    private static Task<int> StatementLine(SqlConnection c, DbTransaction tx, DateTime date, decimal paid, string account, string paidMonth, string memo, int year, DateTime today, CancellationToken ct) =>
        c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.customer_statement(invoice_no,cust_acc,[date],amount,paid,memo,entrydate,statementcomment,billyear,IsOpeningAcc) OUTPUT inserted.idcustomer_statement
            VALUES(@paidMonth,@account,@date,0,@paid,@memo,@today,'Payment',@year,0)
            """, new { paidMonth = Ansi(paidMonth, 45), account = Ansi(account, 45), date, paid, memo = Ansi(memo.Length > 55 ? memo[..55] : memo, 55), today, year }, tx, cancellationToken: ct));

    /// <summary>column comes only from BillingRules.MonthColumn.</summary>
    private static async Task<Effect> AddToColumn(SqlConnection c, DbTransaction tx, int balanceId, string column, decimal delta, CancellationToken ct)
    {
        var (before, after) = await c.QuerySingleAsync<(decimal, decimal)>(new CommandDefinition(
            $"UPDATE dbo.balance SET [{column}] = [{column}] + @delta OUTPUT deleted.[{column}], inserted.[{column}] WHERE idbalance=@balanceId",
            new { delta, balanceId }, tx, cancellationToken: ct));
        return new("balance", balanceId, column, before, after);
    }

    private static async Task<List<Effect>> AdjustLaterYears(SqlConnection c, DbTransaction tx, string account, int year, decimal delta, CancellationToken ct)
    {
        var rows = await c.QueryAsync<(int Id, decimal BfB, decimal BfA, decimal ObB, decimal ObA, decimal CbB, decimal CbA)>(new CommandDefinition("""
            UPDATE dbo.balance SET bf = bf + @delta, openingbalance = openingbalance + @delta, cbalance = cbalance + @delta
            OUTPUT inserted.idbalance, deleted.bf, inserted.bf, deleted.openingbalance, inserted.openingbalance, deleted.cbalance, inserted.cbalance
            WHERE account=@account AND [year] > @year
            """, new { delta, account = Ansi(account, 45), year }, tx, cancellationToken: ct));
        return rows.OrderBy(r => r.Id).SelectMany(r => new Effect[]
        {
            new("balance", r.Id, "bf", r.BfB, r.BfA), new("balance", r.Id, "openingbalance", r.ObB, r.ObA), new("balance", r.Id, "cbalance", r.CbB, r.CbA)
        }).ToList();
    }

    private static Task SaveEffects(SqlConnection c, DbTransaction tx, int paymentId, bool reversal, List<Effect> effects, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.regular_payment_effect(paymentid,reversal,tablename,rowid,columnname,[before],[after])
            VALUES(@paymentId,@reversal,@Table,@RowId,@Column,@Before,@After)
            """, effects.Select(e => new { paymentId, reversal, e.Table, e.RowId, e.Column, e.Before, e.After }), tx, cancellationToken: ct));
}
