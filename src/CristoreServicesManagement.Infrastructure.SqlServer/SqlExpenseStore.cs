using System.Data.Common;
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
/// M11 expenses and simple payables on the desktop tables dbo.expenses_category, dbo.monthly_expense and dbo.service (ports of
/// desktop ExpensesService / ExpenseType / AddExpense / service list), plus dbo.supplier and dbo.expense_payment (migration 012).
/// Expenses saved by the desktop have onaccount NULL and count as paid when entered. A bill (onaccount=1) is paid with
/// dbo.expense_payment rows; its balance is amount minus payments. New or renamed names must be unique (legacy duplicates
/// stay editable while unchanged); every save is stale-checked with a version token and audited. No deletes.
/// </summary>
public sealed class SqlExpenseStore(ITenantConnectionFactory connections, TimeProvider clock) : IExpenseStore
{
    private const string Stale = "This record was changed since you opened it. Reload it and try again.";
    private static DbString Ansi(string? value, int length) => new() { Value = value, IsAnsi = true, Length = length };
    private static string Like(string value) => value.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
    private static string Version(object row) => Convert.ToBase64String(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(row)))[..22];
    private DateTime Today => clock.GetLocalNow().Date;
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    // ---------- expense types (dbo.expenses_category) ----------

    public async Task<IReadOnlyList<NamedItemView>> ExpenseTypes(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var rows = await c.QueryAsync<NameRow>(new CommandDefinition("SELECT id AS Id, expenses_category AS Name FROM dbo.expenses_category ORDER BY expenses_category, id", cancellationToken: ct));
        return rows.Select(r => new NamedItemView(r.Id, r.Name ?? "", Version(r))).ToList();
    }

    public async Task<NamedItemView> CreateExpenseType(NamedItemInput input, Actor actor, CancellationToken ct)
    {
        var name = ExpenseRules.Name(input?.Name, ExpenseRules.TypeNameMax, "Expense type");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await EnsureFree(c, tx, "dbo.expenses_category", "id", "expenses_category", 0, name, ExpenseRules.TypeNameMax, "An expense type", ct);
        var id = await c.QuerySingleAsync<int>(new CommandDefinition("INSERT dbo.expenses_category(expenses_category) VALUES(@name); SELECT CONVERT(int,SCOPE_IDENTITY());",
            new { name = Ansi(name, ExpenseRules.TypeNameMax) }, tx, cancellationToken: ct));
        var after = new NameRow(id, name);
        await Audit(c, tx, actor, "ExpenseTypeCreated", "ExpenseType", id, new { after }, ct);
        await tx.CommitAsync(ct);
        return new(id, name, Version(after));
    }

    public async Task<NamedItemView?> UpdateExpenseType(int id, NamedItemUpdate update, Actor actor, CancellationToken ct)
    {
        var name = ExpenseRules.Name(update?.Changes?.Name, ExpenseRules.TypeNameMax, "Expense type");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await c.QuerySingleOrDefaultAsync<NameRow>(new CommandDefinition(
            "SELECT id AS Id, expenses_category AS Name FROM dbo.expenses_category WITH (UPDLOCK, HOLDLOCK) WHERE id=@id", new { id }, tx, cancellationToken: ct));
        if (before is null) return null;
        if (update!.Version != Version(before)) throw new ConcurrencyConflictException(Stale);
        if (!string.Equals((before.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
            await EnsureFree(c, tx, "dbo.expenses_category", "id", "expenses_category", id, name, ExpenseRules.TypeNameMax, "An expense type", ct);
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.expenses_category SET expenses_category=@name WHERE id=@id",
            new { id, name = Ansi(name, ExpenseRules.TypeNameMax) }, tx, cancellationToken: ct));
        var after = new NameRow(id, name);
        await Audit(c, tx, actor, "ExpenseTypeUpdated", "ExpenseType", id, new { before, after }, ct);
        await tx.CommitAsync(ct);
        return new(id, name, Version(after));
    }

    // ---------- services (dbo.service) ----------

    public async Task<IReadOnlyList<ServiceView>> Services(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var rows = await c.QueryAsync<ServiceRow>(new CommandDefinition("SELECT idservice AS Id, service AS Name, charges AS Charges FROM dbo.service ORDER BY service, idservice", cancellationToken: ct));
        return rows.Select(ServiceOf).ToList();
    }

    public async Task<ServiceView> CreateService(ServiceInput input, Actor actor, CancellationToken ct)
    {
        var name = ExpenseRules.Name(input?.Name, ExpenseRules.ServiceNameMax, "Service name");
        var charges = ExpenseRules.Charges(input!.Charges);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await EnsureFree(c, tx, "dbo.service", "idservice", "service", 0, name, ExpenseRules.ServiceNameMax, "A service", ct);
        var id = await c.QuerySingleAsync<int>(new CommandDefinition("INSERT dbo.service(service,charges) VALUES(@name,@charges); SELECT CONVERT(int,SCOPE_IDENTITY());",
            new { name = Ansi(name, ExpenseRules.ServiceNameMax), charges }, tx, cancellationToken: ct));
        var after = (await LoadService(c, tx, id, false, ct))!;
        await Audit(c, tx, actor, "ServiceCreated", "Service", id, new { after }, ct);
        await tx.CommitAsync(ct);
        return ServiceOf(after);
    }

    public async Task<ServiceView?> UpdateService(int id, ServiceUpdate update, Actor actor, CancellationToken ct)
    {
        var x = update?.Changes ?? throw new ArgumentException("Service details are required.");
        var name = ExpenseRules.Name(x.Name, ExpenseRules.ServiceNameMax, "Service name");
        var charges = ExpenseRules.Charges(x.Charges);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadService(c, tx, id, true, ct);
        if (before is null) return null;
        if (update.Version != Version(before)) throw new ConcurrencyConflictException(Stale);
        if (!string.Equals((before.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
            await EnsureFree(c, tx, "dbo.service", "idservice", "service", id, name, ExpenseRules.ServiceNameMax, "A service", ct);
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.service SET service=@name, charges=@charges WHERE idservice=@id",
            new { id, name = Ansi(name, ExpenseRules.ServiceNameMax), charges }, tx, cancellationToken: ct));
        var after = (await LoadService(c, tx, id, false, ct))!;
        await Audit(c, tx, actor, "ServiceUpdated", "Service", id, new { before, after }, ct);
        await tx.CommitAsync(ct);
        return ServiceOf(after);
    }

    // Reloaded after a write so the version is computed from stored values (decimal scale 2), the same as on a later read.
    private static Task<ServiceRow?> LoadService(SqlConnection c, DbTransaction tx, int id, bool locked, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<ServiceRow>(new CommandDefinition(
            $"SELECT idservice AS Id, service AS Name, charges AS Charges FROM dbo.service {(locked ? "WITH (UPDLOCK, HOLDLOCK)" : "")} WHERE idservice=@id", new { id }, tx, cancellationToken: ct));
    private static ServiceView ServiceOf(ServiceRow r) => new(r.Id, r.Name ?? "", r.Charges, Version(r));

    // ---------- suppliers (dbo.supplier) ----------

    private const string SupplierSelect = """
        SELECT s.id AS Id, s.name AS Name, s.phone AS Phone, s.notes AS Notes, s.active AS Active,
          ISNULL((SELECT SUM(x.Balance) FROM (SELECT e.amount - ISNULL((SELECT SUM(p.amount) FROM dbo.expense_payment p WHERE p.expenseid=e.idmonthly_expense),0) AS Balance
                  FROM dbo.monthly_expense e WHERE e.supplierid=s.id AND e.onaccount=1) x WHERE x.Balance > 0),0) AS Owed
        FROM dbo.supplier s
        """;

    public async Task<IReadOnlyList<SupplierView>> Suppliers(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var rows = await c.QueryAsync<SupplierRow>(new CommandDefinition(SupplierSelect + " ORDER BY s.name", cancellationToken: ct));
        return rows.Select(SupplierOf).ToList();
    }

    public async Task<SupplierView> CreateSupplier(SupplierInput input, Actor actor, CancellationToken ct)
    {
        var v = SupplierValues(input);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await EnsureFree(c, tx, "dbo.supplier", "id", "name", 0, v.Name!, ExpenseRules.SupplierNameMax, "A supplier", ct);
        var id = await c.QuerySingleAsync<int>(new CommandDefinition(
            "INSERT dbo.supplier(name,phone,notes,active) VALUES(@Name,@Phone,@Notes,@Active); SELECT CONVERT(int,SCOPE_IDENTITY());", SupplierArgs(0, v), tx, cancellationToken: ct));
        var after = await LoadSupplier(c, tx, id, false, ct);
        await Audit(c, tx, actor, "SupplierCreated", "Supplier", id, new { after }, ct);
        await tx.CommitAsync(ct);
        return SupplierOf(after!);
    }

    public async Task<SupplierView?> UpdateSupplier(int id, SupplierUpdate update, Actor actor, CancellationToken ct)
    {
        var v = SupplierValues(update?.Changes);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadSupplier(c, tx, id, true, ct);
        if (before is null) return null;
        if (update!.Version != SupplierVersion(before)) throw new ConcurrencyConflictException(Stale);
        if (!string.Equals(before.Name.Trim(), v.Name!, StringComparison.OrdinalIgnoreCase))
            await EnsureFree(c, tx, "dbo.supplier", "id", "name", id, v.Name!, ExpenseRules.SupplierNameMax, "A supplier", ct);
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.supplier SET name=@Name, phone=@Phone, notes=@Notes, active=@Active WHERE id=@id",
            SupplierArgs(id, v), tx, cancellationToken: ct));
        var after = await LoadSupplier(c, tx, id, false, ct);
        await Audit(c, tx, actor, "SupplierUpdated", "Supplier", id, new { before, after }, ct);
        await tx.CommitAsync(ct);
        return SupplierOf(after!);
    }

    private static SupplierInput SupplierValues(SupplierInput? input)
    {
        if (input is null) throw new ArgumentException("Supplier details are required.");
        return new(ExpenseRules.Name(input.Name, ExpenseRules.SupplierNameMax, "Supplier name"), ExpenseRules.Phone(input.Phone),
            ExpenseRules.Optional(input.Notes, ExpenseRules.NotesMax, "Notes"), input.Active);
    }
    private static object SupplierArgs(int id, SupplierInput v) => new
    {
        id, Name = Ansi(v.Name, ExpenseRules.SupplierNameMax), Phone = Ansi(v.Phone, ExpenseRules.PhoneMax), Notes = Ansi(v.Notes, ExpenseRules.NotesMax), v.Active
    };
    private static Task<SupplierRow?> LoadSupplier(SqlConnection c, DbTransaction tx, int id, bool locked, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<SupplierRow>(new CommandDefinition(
            SupplierSelect.Replace("FROM dbo.supplier s", locked ? "FROM dbo.supplier s WITH (UPDLOCK, HOLDLOCK)" : "FROM dbo.supplier s") + " WHERE s.id=@id",
            new { id }, tx, cancellationToken: ct));
    // The owed amount is not part of the version: a payment elsewhere must not make the supplier form stale.
    private static string SupplierVersion(SupplierRow r) => Version(new { r.Id, r.Name, r.Phone, r.Notes, r.Active });
    private static SupplierView SupplierOf(SupplierRow r) => new(r.Id, r.Name, r.Phone, r.Notes, r.Active, r.Owed, SupplierVersion(r));

    // ---------- expenses (dbo.monthly_expense) and payments ----------

    private const string ExpenseSelect = """
        SELECT e.idmonthly_expense AS Id, e.expenseid AS TypeId, t.expenses_category AS TypeName, e.amount AS Amount, e.[date] AS [Date],
          e.expensememo AS Memo, e.supplierid AS SupplierId, s.name AS SupplierName, CAST(ISNULL(e.onaccount,0) AS bit) AS PayLater,
          e.duedate AS DueDate, e.paymentmode AS PaymentMode, e.reference AS Reference, e.username AS Username,
          CASE WHEN ISNULL(e.onaccount,0)=1 THEN ISNULL(p.Paid,0) ELSE e.amount END AS Paid, ISNULL(p.Payments,0) AS Payments
        FROM dbo.monthly_expense e
        LEFT JOIN dbo.expenses_category t ON t.id=e.expenseid
        LEFT JOIN dbo.supplier s ON s.id=e.supplierid
        OUTER APPLY (SELECT SUM(amount) AS Paid, COUNT(*) AS Payments FROM dbo.expense_payment WHERE expenseid=e.idmonthly_expense) p
        """;

    public async Task<ExpensePage> Expenses(DateTime? from, DateTime? to, int? typeId, int? supplierId, string? status, string? search, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (term is { Length: > 100 }) throw new ArgumentException("Search must be at most 100 characters.");
        var st = (status ?? "all").Trim().ToLowerInvariant();
        if (st is not ("all" or "paid" or "unpaid")) throw new ArgumentException("Status must be all, paid or unpaid.");
        if (from is { } f && to is { } t2 && f.Date > t2.Date) throw new ArgumentException("The From date must be on or before the To date.");
        var args = new { from = from?.Date, to = to?.Date, typeId, supplierId, st, pattern = Ansi(term is null ? null : "%" + Like(term) + "%", 255), skip, take };
        var cte = $"WITH x AS ({ExpenseSelect}) ";
        const string where = """
            WHERE (@from IS NULL OR x.[Date] >= @from) AND (@to IS NULL OR x.[Date] <= @to) AND (@typeId IS NULL OR x.TypeId=@typeId)
              AND (@supplierId IS NULL OR x.SupplierId=@supplierId)
              AND (@st='all' OR (@st='paid' AND x.Amount - x.Paid <= 0) OR (@st='unpaid' AND x.Amount - x.Paid > 0))
              AND (@pattern IS NULL OR x.Memo LIKE @pattern OR x.TypeName LIKE @pattern OR x.SupplierName LIKE @pattern OR x.Reference LIKE @pattern)
            """;
        await using var c = await Open(ct);
        var totals = await c.QuerySingleAsync<(int Total, decimal? Amount, decimal? Balance)>(new CommandDefinition(
            cte + $"SELECT COUNT(*), SUM(x.Amount), SUM(CASE WHEN x.Amount - x.Paid > 0 THEN x.Amount - x.Paid ELSE 0 END) FROM x {where}", args, cancellationToken: ct));
        var rows = (await c.QueryAsync<ExpenseRow>(new CommandDefinition(
            cte + $"SELECT * FROM x {where} ORDER BY x.[Date] DESC, x.Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct))).ToList();
        return new(rows.Select(r => ExpenseOf(r, [])).ToList(), totals.Total, totals.Amount ?? 0, totals.Balance ?? 0);
    }

    public async Task<ExpenseView?> Expense(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var row = await LoadExpense(c, null, id, false, ct);
        return row is null ? null : ExpenseOf(row, await PaymentsOf(c, null, id, ct));
    }

    public async Task<ExpenseView> CreateExpense(ExpenseInput input, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var v = await ExpenseValues(c, tx, input, null, ct);
        var username = await Username(c, tx, actor, ct);
        var id = await c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.monthly_expense(expenseid,amount,[date],username,expensememo,supplierid,onaccount,duedate,paymentmode,reference)
            VALUES(@TypeId,@Amount,@Date,@username,@Memo,@SupplierId,@PayLater,@DueDate,@PaymentMode,@Reference);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """, ExpenseArgs(0, v, username), tx, cancellationToken: ct));
        var after = (await LoadExpense(c, tx, id, false, ct))!;
        await Audit(c, tx, actor, "ExpenseCreated", "Expense", id, new { after }, ct);
        await tx.CommitAsync(ct);
        return ExpenseOf(after, []);
    }

    public async Task<ExpenseView?> UpdateExpense(int id, ExpenseUpdate update, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadExpense(c, tx, id, true, ct);
        if (before is null) return null;
        // Owner, 19 Dec 2026: a paid expense (paid now, a fully paid bill or a desktop entry) is final and cannot be edited.
        if (!before.PayLater || before.Paid >= before.Amount) throw new ArgumentException("This expense is paid, so it cannot be edited.");
        if (update?.Version != ExpenseVersion(before)) throw new ConcurrencyConflictException(Stale);
        var v = await ExpenseValues(c, tx, update.Changes, before, ct);
        if (before.Payments > 0 && !v.PayLater) throw new ArgumentException("Payments were made on this bill, so it stays a bill to pay later.");
        if (before.Payments > 0 && v.Amount < before.Paid) throw new ArgumentException($"The amount cannot be less than what was already paid ({before.Paid:N2}).");
        if (before.Payments > 0 && v.Date > (await PaymentsOf(c, tx, id, ct)).Min(p => p.Date)) throw new ArgumentException("The date cannot be after the first payment.");
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.monthly_expense SET expenseid=@TypeId, amount=@Amount, [date]=@Date, expensememo=@Memo, supplierid=@SupplierId, onaccount=@PayLater,
              duedate=@DueDate, paymentmode=@PaymentMode, reference=@Reference WHERE idmonthly_expense=@id
            """, ExpenseArgs(id, v, before.Username ?? "web"), tx, cancellationToken: ct));
        var after = (await LoadExpense(c, tx, id, false, ct))!;
        await Audit(c, tx, actor, "ExpenseUpdated", "Expense", id, new { before, after }, ct);
        await tx.CommitAsync(ct);
        return ExpenseOf(after, await PaymentsOf(c, null, id, ct));
    }

    public async Task<ExpenseView?> PayExpense(int id, ExpensePaymentInput input, Actor actor, CancellationToken ct)
    {
        if (input is null) throw new ArgumentException("Payment details are required.");
        var amount = ExpenseRules.Amount(input.Amount, "Amount paid");
        var date = ExpenseRules.Date(input.Date, Today, "Payment date");
        var mode = ExpenseRules.Mode(input.PaymentMode);
        var reference = ExpenseRules.Optional(input.Reference, ExpenseRules.ReferenceMax, "Reference");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadExpense(c, tx, id, true, ct);
        if (before is null) return null;
        if (input.Version != ExpenseVersion(before)) throw new ConcurrencyConflictException(Stale);
        if (!before.PayLater) throw new ArgumentException("This expense was paid when it was entered. Only bills are paid later.");
        var balance = before.Amount - before.Paid;
        if (balance <= 0) throw new ArgumentException("This bill is already fully paid.");
        if (amount > balance) throw new ArgumentException($"The amount paid cannot be more than the balance ({balance:N2}).");
        if (date < before.Date.Date) throw new ArgumentException("The payment date cannot be before the bill date.");
        var username = await Username(c, tx, actor, ct);
        var paymentId = await c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.expense_payment(expenseid,amount,[date],paymentmode,reference,username,recordedutc) VALUES(@id,@amount,@date,@mode,@reference,@username,@now);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """, new { id, amount, date, mode = Ansi(mode, 30), reference = Ansi(reference, ExpenseRules.ReferenceMax), username = Ansi(username, 45), now = clock.GetUtcNow().UtcDateTime },
            tx, cancellationToken: ct));
        await Audit(c, tx, actor, "ExpensePaid", "Expense", id, new { paymentId, amount, date, mode, reference, balanceBefore = balance, balanceAfter = balance - amount }, ct);
        var after = (await LoadExpense(c, tx, id, false, ct))!;
        await tx.CommitAsync(ct);
        return ExpenseOf(after, await PaymentsOf(c, null, id, ct));
    }

    public async Task<PayablesView> Payables(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var rows = (await c.QueryAsync<ExpenseRow>(new CommandDefinition(
            $"WITH x AS ({ExpenseSelect}) SELECT * FROM x WHERE x.PayLater=1 AND x.Amount - x.Paid > 0 ORDER BY CASE WHEN x.DueDate IS NULL THEN 1 ELSE 0 END, x.DueDate, x.[Date], x.Id",
            cancellationToken: ct))).ToList();
        var bills = rows.Select(r => ExpenseOf(r, [])).ToList();
        var suppliers = bills.GroupBy(b => (b.SupplierId, Name: b.SupplierName ?? "No supplier"))
            .Select(g => new PayableSupplierView(g.Key.SupplierId, g.Key.Name, g.Count(), g.Sum(b => b.Balance), g.Where(b => b.Status == "Overdue").Sum(b => b.Balance)))
            .OrderByDescending(s => s.Balance).ThenBy(s => s.SupplierName).ToList();
        return new(suppliers, bills, bills.Sum(b => b.Balance), bills.Where(b => b.Status == "Overdue").Sum(b => b.Balance));
    }

    public async Task<ReceivablePage> Receivables(string? search, int? estateId, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (term is { Length: > 100 }) throw new ArgumentException("Search must be at most 100 characters.");
        var args = new { estateId, pattern = Ansi(term is null ? null : "%" + Like(term) + "%", 255), skip, take };
        const string from = """
            FROM dbo.customer c LEFT JOIN dbo.estate e ON e.id=c.estateid
            WHERE c.currentbalance > 0 AND (@estateId IS NULL OR c.estateid=@estateId)
              AND (@pattern IS NULL OR c.name LIKE @pattern OR c.account LIKE @pattern OR c.gate_house_no LIKE @pattern OR c.contact1 LIKE @pattern)
            """;
        await using var c = await Open(ct);
        var totals = await c.QuerySingleAsync<(int Total, decimal? Balance)>(new CommandDefinition($"SELECT COUNT(*), SUM(c.currentbalance) {from}", args, cancellationToken: ct));
        var rows = await c.QueryAsync<ReceivableView>(new CommandDefinition($"""
            SELECT c.idcustomer AS Id, c.account AS Account, c.name AS Name, c.contact1 AS Contact, c.estateid AS EstateId, e.estate AS EstateName,
              c.gate_house_no AS HouseNo, c.currentbalance AS Balance {from}
            ORDER BY c.currentbalance DESC, c.account OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, args, cancellationToken: ct));
        return new(rows.ToList(), totals.Total, totals.Balance ?? 0);
    }

    private async Task<ExpenseInput> ExpenseValues(SqlConnection c, DbTransaction tx, ExpenseInput? input, ExpenseRow? before, CancellationToken ct)
    {
        if (input is null) throw new ArgumentException("Expense details are required.");
        var amount = ExpenseRules.Amount(input.Amount);
        var date = ExpenseRules.Date(input.Date, Today);
        var memo = ExpenseRules.Optional(input.Memo, ExpenseRules.MemoMax, "Memo");
        if (await c.ExecuteScalarAsync<int?>(new CommandDefinition("SELECT id FROM dbo.expenses_category WHERE id=@TypeId", new { input.TypeId }, tx, cancellationToken: ct)) is null)
            throw new ArgumentException("Choose an expense type.");
        if (input.SupplierId is { } sid)
        {
            var active = await c.ExecuteScalarAsync<bool?>(new CommandDefinition("SELECT active FROM dbo.supplier WHERE id=@sid", new { sid }, tx, cancellationToken: ct));
            if (active is null) throw new ArgumentException("The chosen supplier no longer exists.");
            if (active == false && before?.SupplierId != sid) throw new ArgumentException("The chosen supplier is inactive. Choose an active supplier.");
        }
        if (input.PayLater)
        {
            if (input.SupplierId is null) throw new ArgumentException("Choose the supplier you owe for a bill to pay later.");
            if (input.DueDate is { } due && due.Date < date) throw new ArgumentException("The due date cannot be before the expense date.");
            return new(input.TypeId, amount, date, memo, input.SupplierId, true, input.DueDate?.Date, null, null);
        }
        return new(input.TypeId, amount, date, memo, input.SupplierId, false, null, ExpenseRules.Mode(input.PaymentMode),
            ExpenseRules.Optional(input.Reference, ExpenseRules.ReferenceMax, "Reference"));
    }

    private static object ExpenseArgs(int id, ExpenseInput v, string username) => new
    {
        id, v.TypeId, v.Amount, v.Date, username = Ansi(username, 45), Memo = Ansi(v.Memo, ExpenseRules.MemoMax), v.SupplierId, v.PayLater, v.DueDate,
        PaymentMode = Ansi(v.PaymentMode, 30), Reference = Ansi(v.Reference, ExpenseRules.ReferenceMax)
    };

    private static async Task<string> Username(SqlConnection c, DbTransaction tx, Actor actor, CancellationToken ct)
    {
        var name = await c.ExecuteScalarAsync<string?>(new CommandDefinition("SELECT Username FROM app.Users WHERE Id=@Id", new { actor.Id }, tx, cancellationToken: ct)) ?? "web";
        return name.Length > 45 ? name[..45] : name; // dbo.monthly_expense.username is varchar(45)
    }

    private static Task<ExpenseRow?> LoadExpense(SqlConnection c, DbTransaction? tx, int id, bool locked, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<ExpenseRow>(new CommandDefinition(
            (locked ? ExpenseSelect.Replace("FROM dbo.monthly_expense e", "FROM dbo.monthly_expense e WITH (UPDLOCK, HOLDLOCK)") : ExpenseSelect) + " WHERE e.idmonthly_expense=@id",
            new { id }, tx, cancellationToken: ct));

    private static async Task<IReadOnlyList<ExpensePaymentView>> PaymentsOf(SqlConnection c, DbTransaction? tx, int id, CancellationToken ct) =>
        (await c.QueryAsync<ExpensePaymentView>(new CommandDefinition(
            "SELECT id AS Id, amount AS Amount, [date] AS [Date], paymentmode AS PaymentMode, reference AS Reference, username AS Username FROM dbo.expense_payment WHERE expenseid=@id ORDER BY [date], id",
            new { id }, tx, cancellationToken: ct))).ToList();

    private static string ExpenseVersion(ExpenseRow r) => Version(r);

    private ExpenseView ExpenseOf(ExpenseRow r, IReadOnlyList<ExpensePaymentView> payments)
    {
        var balance = Math.Max(0, r.Amount - r.Paid);
        return new(r.Id, r.TypeId, r.TypeName, r.Amount, r.Date, r.Memo, r.SupplierId, r.SupplierName, r.PayLater, r.DueDate, r.PaymentMode, r.Reference,
            r.Paid, balance, ExpenseRules.Status(r.PayLater, r.Paid, balance, r.DueDate, Today), r.Username ?? "", payments, ExpenseVersion(r));
    }

    // ---------- shared ----------

    private static async Task EnsureFree(SqlConnection c, DbTransaction tx, string table, string idColumn, string nameColumn, int id, string name, int length, string what, CancellationToken ct)
    {
        var taken = await c.ExecuteScalarAsync<int?>(new CommandDefinition(
            $"SELECT TOP (1) {idColumn} FROM {table} WITH (UPDLOCK, HOLDLOCK) WHERE UPPER(LTRIM(RTRIM({nameColumn})))=@name AND {idColumn}<>@id",
            new { name = Ansi(name, length), id }, tx, cancellationToken: ct));
        if (taken is not null) throw new ArgumentException($"{what} named {name} already exists. Choose another name.");
    }

    private async Task Audit(SqlConnection c, DbTransaction tx, Actor actor, string action, string entity, int id, object details, CancellationToken ct) =>
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,@entity,@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, action, entity, entityId = id, details = JsonSerializer.Serialize(details), now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }, tx, cancellationToken: ct));

    private sealed record NameRow(int Id, string? Name);
    private sealed record ServiceRow(int Id, string? Name, decimal Charges);
    private sealed record SupplierRow(int Id, string Name, string? Phone, string? Notes, bool Active, decimal Owed);
    private sealed record ExpenseRow(int Id, int? TypeId, string? TypeName, decimal Amount, DateTime Date, string? Memo, int? SupplierId, string? SupplierName,
        bool PayLater, DateTime? DueDate, string? PaymentMode, string? Reference, string? Username, decimal Paid, int Payments);
}
