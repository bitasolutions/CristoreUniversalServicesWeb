using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M12 money accounts (dbo.money_account, migration 013). Petty cash and Mobile money are seeded: their opening balance and date
/// may change but not their name, and they stay active. Users add and edit bank accounts. Balance = opening balance + the
/// account's dbo.money_movement rows (written only by MoneyLedger). Every save is stale-checked and audited. No deletes.
/// </summary>
public sealed class SqlMoneyStore(ITenantConnectionFactory connections, TimeProvider clock) : IMoneyStore
{
    private const string AccountSelect = """
        SELECT a.id AS Id, a.name AS Name, a.kind AS Kind, a.bankname AS BankName, a.accountnumber AS AccountNumber, a.openingbalance AS OpeningBalance,
          a.openingdate AS OpeningDate, a.active AS Active, a.openingbalance + ISNULL(m.Moved,0) AS Balance
        FROM dbo.money_account a
        OUTER APPLY (SELECT SUM(amount) AS Moved FROM dbo.money_movement WHERE accountid=a.id) m
        """;

    private DateTime Today => BusinessTime.Today(clock.GetUtcNow());
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    public async Task<IReadOnlyList<MoneyAccountView>> Accounts(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var rows = await c.QueryAsync<AccountRow>(new CommandDefinition(
            AccountSelect + " ORDER BY CASE a.kind WHEN 'Cash' THEN 0 WHEN 'MobileMoney' THEN 1 ELSE 2 END, a.active DESC, a.name", cancellationToken: ct));
        return rows.Select(Of).ToList();
    }

    public async Task<MoneyAccountView?> Account(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var row = await Load(c, null, id, false, ct);
        return row is null ? null : Of(row);
    }

    public async Task<MoneyAccountView> CreateBankAccount(MoneyAccountInput input, Actor actor, CancellationToken ct)
    {
        var v = Values(input);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await EnsureFree(c, tx, 0, v.Name!, ct);
        var username = await Username(c, tx, actor, ct);
        var id = await c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.money_account(name,kind,bankname,accountnumber,openingbalance,openingdate,active,createdby,createdutc)
            VALUES(@Name,'Bank',@BankName,@AccountNumber,@OpeningBalance,@OpeningDate,@Active,@username,@now);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """, Args(0, v, username), tx, cancellationToken: ct));
        var after = (await Load(c, tx, id, false, ct))!;
        await Audit(c, tx, clock, actor, "MoneyAccountCreated", "MoneyAccount", id, new { after }, ct);
        await tx.CommitAsync(ct);
        return Of(after);
    }

    public async Task<MoneyAccountView?> UpdateAccount(int id, MoneyAccountUpdate update, Actor actor, CancellationToken ct)
    {
        var v = Values(update?.Changes);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await Load(c, tx, id, true, ct);
        if (before is null) return null;
        if (update!.Version != VersionOf(before)) throw new ConcurrencyConflictException(Stale);
        if (before.Kind != "Bank")
        {
            if (!string.Equals(v.Name, before.Name, StringComparison.Ordinal)) throw new ArgumentException($"{before.Name} is a built-in account and cannot be renamed.");
            if (!v.Active) throw new ArgumentException($"{before.Name} is a built-in account and stays active.");
            v = v with { BankName = null, AccountNumber = null };
        }
        else if (!string.Equals(v.Name, before.Name, StringComparison.OrdinalIgnoreCase))
            await EnsureFree(c, tx, id, v.Name!, ct);
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.money_account SET name=@Name, bankname=@BankName, accountnumber=@AccountNumber, openingbalance=@OpeningBalance,
              openingdate=@OpeningDate, active=@Active WHERE id=@id
            """, Args(id, v, ""), tx, cancellationToken: ct));
        var after = (await Load(c, tx, id, false, ct))!;
        await Audit(c, tx, clock, actor, "MoneyAccountUpdated", "MoneyAccount", id, new { before, after }, ct);
        await tx.CommitAsync(ct);
        return Of(after);
    }

    public async Task<MoneyMovementPage?> Movements(int id, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        await using var c = await Open(ct);
        var account = await Load(c, null, id, false, ct);
        if (account is null) return null;
        var total = await c.QuerySingleAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.money_movement WHERE accountid=@id", new { id }, cancellationToken: ct));
        var rows = await c.QueryAsync<MovementRow>(new CommandDefinition("""
            WITH r AS (
              SELECT id, [date], description, amount, sourcekind, sourceid, username,
                SUM(amount) OVER (ORDER BY [date], id ROWS UNBOUNDED PRECEDING) AS Running
              FROM dbo.money_movement WHERE accountid=@id)
            SELECT id AS Id, [date] AS [Date], description AS Description, amount AS Amount, sourcekind AS SourceKind, sourceid AS SourceId,
              username AS Username, @opening + Running AS Balance
            FROM r ORDER BY [date] DESC, id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, new { id, opening = account.OpeningBalance, skip, take }, cancellationToken: ct));
        var items = rows.Select(r => new MoneyMovementView(r.Id, r.Date, r.Description, r.Amount > 0 ? r.Amount : 0, r.Amount < 0 ? -r.Amount : 0,
            r.Balance, r.SourceKind, r.SourceId, r.Username)).ToList();
        return new(items, total, account.OpeningBalance, account.Balance);
    }

    // Income = regular payments (CustomerPayment, reversals negative; CustomerPaymentEdit = the +/- difference of a corrected amount, M27)
    // and invoice payments (InvoicePayment; their reversals are the only 'Reversal' movements, written by M12 receipt reversal).
    // Expense movements are not income. The P&L (M27) uses the same kinds so both screens agree.
    internal const string IncomeKinds = "'CustomerPayment','CustomerPaymentEdit','InvoicePayment','Reversal'";
    internal const string RegularKinds = "'CustomerPayment','CustomerPaymentEdit'";

    private const string IncomeFrom = $"""
        FROM dbo.money_movement m JOIN dbo.money_account a ON a.id=m.accountid
        WHERE m.sourcekind IN ({IncomeKinds}) AND m.[date] BETWEEN @from AND @to
          AND (@accountId IS NULL OR m.accountid=@accountId)
          AND (@source IS NULL OR (@source='regular' AND m.sourcekind IN ({RegularKinds})) OR (@source='invoice' AND m.sourcekind IN ('InvoicePayment','Reversal')))
        """;

    public async Task<IncomePage> Income(DateTime from, DateTime to, int? accountId, string? source, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        if (from.Date > to.Date) throw new ArgumentException("The From date must be on or before the To date.");
        var src = string.IsNullOrWhiteSpace(source) ? null : source.Trim().ToLowerInvariant();
        if (src is not (null or "regular" or "invoice")) throw new ArgumentException("Source must be regular or invoice.");
        var args = new { from = from.Date, to = to.Date, accountId, source = Ansi(src, 10), skip, take };
        await using var c = await Open(ct);
        var totals = await c.QuerySingleAsync<(int Total, decimal? Amount)>(new CommandDefinition("SELECT COUNT(*), SUM(m.amount) " + IncomeFrom, args, cancellationToken: ct));
        var byAccount = await c.QueryAsync<IncomeAccountTotal>(new CommandDefinition(
            "SELECT a.name AS AccountName, SUM(m.amount) AS Amount " + IncomeFrom + " GROUP BY a.name ORDER BY a.name", args, cancellationToken: ct));
        var rows = await c.QueryAsync<IncomeLineView>(new CommandDefinition("""
            SELECT m.id AS Id, m.[date] AS [Date], a.name AS AccountName,
              CASE m.sourcekind WHEN 'CustomerPayment' THEN 'Regular payment' WHEN 'CustomerPaymentEdit' THEN 'Payment correction' ELSE 'Invoice payment' END AS Source,
              m.sourceid AS SourceId, m.description AS Description, m.amount AS Amount, m.username AS Username
            """ + " " + IncomeFrom + " ORDER BY m.[date] DESC, m.id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct));
        return new(rows.ToList(), totals.Total, totals.Amount ?? 0, byAccount.ToList());
    }

    // M27 Profit & Loss. Income uses the Income screen's movement kinds (IncomeKinds) so the totals agree. Expenses = every
    // monthly_expense dated in range (paid now and pay-later bills alike, as the desktop P&L), grouped by expense type.
    public async Task<ProfitLossReport> ProfitLoss(DateTime from, DateTime to, CancellationToken ct)
    {
        from = from.Date; to = to.Date;
        if (from > to) throw new ArgumentException("Choose a from date on or before the to date.");
        if ((to - from).TotalDays > 366) throw new ArgumentException("Choose at most one year.");
        await using var c = await Open(ct);
        var sums = await c.QuerySingleAsync<(decimal? Regular, decimal? Invoice)>(new CommandDefinition($"""
            SELECT SUM(CASE WHEN m.sourcekind IN ({RegularKinds}) THEN m.amount END), SUM(CASE WHEN m.sourcekind IN ('InvoicePayment','Reversal') THEN m.amount END)
            FROM dbo.money_movement m WHERE m.sourcekind IN ({IncomeKinds}) AND m.[date] BETWEEN @from AND @to
            """, new { from, to }, cancellationToken: ct));
        var expenses = (await c.QueryAsync<ProfitLossLine>(new CommandDefinition("""
            SELECT x.Label, SUM(x.amount) AS Amount FROM (
              SELECT ISNULL(t.expenses_category, 'No type') AS Label, e.amount
              FROM dbo.monthly_expense e LEFT JOIN dbo.expenses_category t ON t.id=e.expenseid
              WHERE e.[date] >= @from AND e.[date] < DATEADD(day, 1, @to)) x
            GROUP BY x.Label ORDER BY x.Label
            """, new { from, to }, cancellationToken: ct))).ToList();
        var income = new List<ProfitLossLine> { new("Regular payments", sums.Regular ?? 0), new("Invoice payments", sums.Invoice ?? 0) };
        decimal totalIncome = income.Sum(l => l.Amount), totalExpenses = expenses.Sum(l => l.Amount);
        return new(from, to, income, totalIncome, expenses, totalExpenses, totalIncome - totalExpenses);
    }

    private MoneyAccountInput Values(MoneyAccountInput? input)
    {
        if (input is null) throw new ArgumentException("Account details are required.");
        var openingDate = input.OpeningDate.Date;
        if (openingDate > Today) throw new ArgumentException("Opening date cannot be in the future.");
        if (openingDate.Year < 2000) throw new ArgumentException("Opening date must be in 2000 or later.");
        return new(MoneyRules.AccountName(input.Name), ExpenseRules.Optional(input.BankName, MoneyRules.BankNameMax, "Bank"),
            ExpenseRules.Optional(input.AccountNumber, MoneyRules.AccountNumberMax, "Account number"), MoneyRules.OpeningBalance(input.OpeningBalance),
            openingDate, input.Active);
    }

    private object Args(int id, MoneyAccountInput v, string username) => new
    {
        id, Name = Ansi(v.Name, MoneyRules.AccountNameMax), BankName = Ansi(v.BankName, MoneyRules.BankNameMax),
        AccountNumber = Ansi(v.AccountNumber, MoneyRules.AccountNumberMax), v.OpeningBalance, v.OpeningDate, v.Active,
        username = Ansi(username, 45), now = clock.GetUtcNow().UtcDateTime
    };

    private static async Task EnsureFree(SqlConnection c, DbTransaction tx, int id, string name, CancellationToken ct)
    {
        var taken = await c.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT TOP (1) id FROM dbo.money_account WITH (UPDLOCK, HOLDLOCK) WHERE UPPER(name)=UPPER(@name) AND id<>@id",
            new { name = Ansi(name, MoneyRules.AccountNameMax), id }, tx, cancellationToken: ct));
        if (taken is not null) throw new ArgumentException($"An account named {name} already exists. Choose another name.");
    }

    private static Task<AccountRow?> Load(SqlConnection c, DbTransaction? tx, int id, bool locked, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<AccountRow>(new CommandDefinition(
            (locked ? AccountSelect.Replace("FROM dbo.money_account a", "FROM dbo.money_account a WITH (UPDLOCK, HOLDLOCK)") : AccountSelect) + " WHERE a.id=@id",
            new { id }, tx, cancellationToken: ct));

    // The balance is not part of the version: money moving elsewhere must not make the account form stale.
    private static string VersionOf(AccountRow r) => Version(new { r.Id, r.Name, r.Kind, r.BankName, r.AccountNumber, r.OpeningBalance, r.OpeningDate, r.Active });
    private static MoneyAccountView Of(AccountRow r) =>
        new(r.Id, r.Name, r.Kind, r.BankName, r.AccountNumber, r.OpeningBalance, r.OpeningDate, r.Active, r.Balance, VersionOf(r));

    private sealed record AccountRow(int Id, string Name, string Kind, string? BankName, string? AccountNumber, decimal OpeningBalance, DateTime OpeningDate, bool Active, decimal Balance);
    private sealed record MovementRow(int Id, DateTime Date, string Description, decimal Amount, string SourceKind, int SourceId, string Username, decimal Balance);
}
