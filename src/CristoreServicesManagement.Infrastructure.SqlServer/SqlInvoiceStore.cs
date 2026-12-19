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
/// M12 invoices for credit customers (port of desktop Frm/Invoices/InvoiceGenerator: credit customers only, services with editable
/// prices, no future date) on new tables (migration 013; owner chose not to reuse the desktop invoice tables). Numbers come from
/// dbo.document_counter inside the saving transaction, so they have no gaps. Invoices are never edited: an unpaid one is
/// cancelled with a reason. Paid = allocations of payments that were not reversed. Every save is audited. No deletes.
/// </summary>
public sealed partial class SqlInvoiceStore(ITenantConnectionFactory connections, TimeProvider clock) : IInvoiceStore
{
    private const string InvoiceSelect = """
        SELECT i.id AS Id, i.number AS Number, i.customerid AS CustomerId, c.account AS CustomerAccount, c.name AS CustomerName, i.[date] AS [Date],
          i.duedate AS DueDate, i.notes AS Notes, i.total AS Total, ISNULL(p.Paid,0) AS Paid, CAST(CASE WHEN i.status='Cancelled' THEN 1 ELSE 0 END AS bit) AS Cancelled,
          i.createdby AS Username, i.cancelreason AS CancelReason
        FROM dbo.sales_invoice i
        JOIN dbo.customer c ON c.idcustomer=i.customerid
        OUTER APPLY (SELECT SUM(a.amount) AS Paid FROM dbo.customer_receipt_allocation a JOIN dbo.customer_receipt r ON r.id=a.receiptid
                     WHERE a.invoiceid=i.id AND r.reversedutc IS NULL) p
        """;

    private DateTime Today => clock.GetLocalNow().Date;
    private DateTime NowUtc => clock.GetUtcNow().UtcDateTime;
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    public async Task<IReadOnlyList<CreditCustomerView>> CreditCustomers(string? search, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var rows = await c.QueryAsync<CreditCustomerView>(new CommandDefinition("""
            SELECT TOP (20) c.idcustomer AS Id, c.account AS Account, c.name AS Name, c.contact1 AS Contact, e.estate AS EstateName, c.gate_house_no AS HouseNo,
              ISNULL(b.Balance,0) AS InvoiceBalance
            FROM dbo.customer c
            LEFT JOIN dbo.estate e ON e.id=c.estateid
            OUTER APPLY (SELECT SUM(x.Total - x.Paid) AS Balance FROM (
                SELECT i.total AS Total, (SELECT ISNULL(SUM(a.amount),0) FROM dbo.customer_receipt_allocation a JOIN dbo.customer_receipt r ON r.id=a.receiptid
                                          WHERE a.invoiceid=i.id AND r.reversedutc IS NULL) AS Paid
                FROM dbo.sales_invoice i WHERE i.customerid=c.idcustomer AND i.status='Open') x) b
            WHERE c.status='Active' AND c.category IN ('Credit','Invoice')
              AND (@pattern IS NULL OR c.name LIKE @pattern OR c.account LIKE @pattern OR c.contact1 LIKE @pattern OR c.gate_house_no LIKE @pattern)
            ORDER BY c.name, c.account
            """, new { pattern = Search(search) }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<InvoicePage> Invoices(string? search, string? status, int? customerId, DateTime? from, DateTime? to, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var st = (status ?? "all").Trim().ToLowerInvariant();
        if (st is not ("all" or "unpaid" or "paid" or "overdue" or "cancelled")) throw new ArgumentException("Status must be all, unpaid, paid, overdue or cancelled.");
        if (from is { } f && to is { } t && f.Date > t.Date) throw new ArgumentException("The From date must be on or before the To date.");
        var args = new { pattern = Search(search), st, customerId, from = from?.Date, to = to?.Date, today = Today, skip, take };
        var cte = $"WITH x AS ({InvoiceSelect}) ";
        const string where = """
            WHERE (@customerId IS NULL OR x.CustomerId=@customerId) AND (@from IS NULL OR x.[Date] >= @from) AND (@to IS NULL OR x.[Date] <= @to)
              AND (@st='all'
                OR (@st='cancelled' AND x.Cancelled=1)
                OR (@st='paid' AND x.Cancelled=0 AND x.Total - x.Paid <= 0)
                OR (@st='unpaid' AND x.Cancelled=0 AND x.Total - x.Paid > 0)
                OR (@st='overdue' AND x.Cancelled=0 AND x.Total - x.Paid > 0 AND x.DueDate < @today))
              AND (@pattern IS NULL OR x.Number LIKE @pattern OR x.CustomerName LIKE @pattern OR x.CustomerAccount LIKE @pattern)
            """;
        await using var c = await Open(ct);
        var totals = await c.QuerySingleAsync<(int Total, decimal? Amount, decimal? Balance)>(new CommandDefinition(
            cte + $"SELECT COUNT(*), SUM(CASE WHEN x.Cancelled=0 THEN x.Total ELSE 0 END), SUM(CASE WHEN x.Cancelled=0 AND x.Total > x.Paid THEN x.Total - x.Paid ELSE 0 END) FROM x {where}",
            args, cancellationToken: ct));
        var rows = await c.QueryAsync<InvoiceRow>(new CommandDefinition(
            cte + $"SELECT * FROM x {where} ORDER BY x.[Date] DESC, x.Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct));
        return new(rows.Select(r => InvoiceOf(r, [], [])).ToList(), totals.Total, totals.Amount ?? 0, totals.Balance ?? 0);
    }

    public async Task<InvoiceView?> Invoice(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await FullInvoice(c, null, id, ct);
    }

    public async Task<InvoiceView> CreateInvoice(InvoiceInput input, Actor actor, CancellationToken ct)
    {
        if (input is null) throw new ArgumentException("Invoice details are required.");
        var date = ExpenseRules.Date(input.Date, Today, "Invoice date");
        var due = input.DueDate?.Date ?? date.AddDays(InvoiceRules.DefaultDueDays);
        if (due < date) throw new ArgumentException("The due date cannot be before the invoice date.");
        var notes = ExpenseRules.Optional(input.Notes, InvoiceRules.NotesMax, "Notes");
        if (input.Lines is not { Count: > 0 }) throw new ArgumentException("Add at least one line to the invoice.");
        if (input.Lines.Count > InvoiceRules.MaxLines) throw new ArgumentException($"An invoice can have at most {InvoiceRules.MaxLines} lines.");

        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var customer = await c.QuerySingleOrDefaultAsync<(string Category, string Status)?>(new CommandDefinition(
            "SELECT category, status FROM dbo.customer WHERE idcustomer=@CustomerId", new { input.CustomerId }, tx, cancellationToken: ct))
            ?? throw new ArgumentException("Choose a customer.");
        if (!InvoiceRules.CreditCategories.Contains(customer.Category.Trim(), StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("Only credit customers can be invoiced.");
        if (!string.Equals(customer.Status.Trim(), "Active", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("This customer is not active, so it cannot be invoiced.");

        var lines = new List<(int? ServiceId, string Description, decimal Quantity, decimal UnitPrice, decimal Total)>();
        foreach (var line in input.Lines)
        {
            if (line is null) throw new ArgumentException("Each line needs a description, a quantity and a price.");
            string? serviceName = null;
            if (line.ServiceId is { } sid)
                serviceName = await c.ExecuteScalarAsync<string?>(new CommandDefinition("SELECT service FROM dbo.service WHERE idservice=@sid", new { sid }, tx, cancellationToken: ct))
                    ?? throw new ArgumentException("A chosen service no longer exists.");
            var description = ExpenseRules.Optional(line.Description, InvoiceRules.DescriptionMax, "Description") ?? serviceName?.Trim()
                ?? throw new ArgumentException("Each line needs a description.");
            if (description.Length > InvoiceRules.DescriptionMax) description = description[..InvoiceRules.DescriptionMax];
            lines.Add((line.ServiceId, description, line.Quantity, line.UnitPrice, InvoiceRules.Line(line.Quantity, line.UnitPrice)));
        }
        var total = lines.Sum(l => l.Total);
        if (total <= 0) throw new ArgumentException("The invoice total must be more than zero.");
        if (total > ExpenseRules.AmountMax) throw new ArgumentException("The invoice total is too large.");

        var number = InvoiceRules.Number("INV", await NextNumber(c, tx, "Invoice", ct));
        var username = await Username(c, tx, actor, ct);
        var id = await c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.sales_invoice(number,customerid,[date],duedate,notes,total,status,createdby,createdutc)
            VALUES(@number,@CustomerId,@date,@due,@notes,@total,'Open',@username,@now);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """, new { number = Ansi(number, 12), input.CustomerId, date, due, notes = Ansi(notes, InvoiceRules.NotesMax), total, username = Ansi(username, 45), now = NowUtc },
            tx, cancellationToken: ct));
        foreach (var l in lines)
            await c.ExecuteAsync(new CommandDefinition("""
                INSERT dbo.sales_invoice_line(invoiceid,serviceid,description,quantity,unitprice,linetotal) VALUES(@id,@ServiceId,@Description,@Quantity,@UnitPrice,@Total)
                """, new { id, l.ServiceId, Description = Ansi(l.Description, InvoiceRules.DescriptionMax), l.Quantity, l.UnitPrice, l.Total }, tx, cancellationToken: ct));
        var after = (await FullInvoice(c, tx, id, ct))!;
        await Audit(c, tx, clock, actor, "InvoiceCreated", "Invoice", id, new { after.Number, after.CustomerId, after.Date, after.DueDate, after.Total, lines = after.Lines.Count }, ct);
        await tx.CommitAsync(ct);
        return after;
    }

    public async Task<InvoiceView?> CancelInvoice(int id, InvoiceCancelInput input, Actor actor, CancellationToken ct)
    {
        var reason = Reason(input?.Reason, "Give a reason for cancelling the invoice.");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadInvoice(c, tx, id, true, ct);
        if (before is null) return null;
        if (input!.Version != Version(before)) throw new ConcurrencyConflictException(Stale);
        if (before.Cancelled) throw new ArgumentException("This invoice is already cancelled.");
        if (before.Paid > 0) throw new ArgumentException("Payments were applied to this invoice. Reverse its payments first.");
        var username = await Username(c, tx, actor, ct);
        await c.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.sales_invoice SET status='Cancelled', cancelledby=@username, cancelledutc=@now, cancelreason=@reason WHERE id=@id",
            new { id, username = Ansi(username, 45), now = NowUtc, reason = Ansi(reason, InvoiceRules.ReasonMax) }, tx, cancellationToken: ct));
        await Audit(c, tx, clock, actor, "InvoiceCancelled", "Invoice", id, new { before.Number, before.Total, reason }, ct);
        var after = (await FullInvoice(c, tx, id, ct))!;
        await tx.CommitAsync(ct);
        return after;
    }

    public async Task<InvoicePrintView?> InvoicePrint(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var invoice = await FullInvoice(c, null, id, ct);
        if (invoice is null) return null;
        var customer = await c.QuerySingleAsync<(string? Contact, string? EstateName, string? HouseNo)>(new CommandDefinition("""
            SELECT c.contact1, e.estate, c.gate_house_no FROM dbo.customer c LEFT JOIN dbo.estate e ON e.id=c.estateid WHERE c.idcustomer=@CustomerId
            """, new { invoice.CustomerId }, cancellationToken: ct));
        return new(await Header(c, ct), invoice, customer.Contact, customer.EstateName, customer.HouseNo ?? "");
    }

    // ---------- shared ----------

    private static async Task<PrintHeader> Header(SqlConnection c, CancellationToken ct)
    {
        var h = await c.QuerySingleOrDefaultAsync<(string? Name, string? Address, string? Contact, string? Email, string? Footer1, string? Footer2)?>(new CommandDefinition(
            "SELECT TOP (1) name, address, contact, email, footer1, footer2 FROM dbo.company_details ORDER BY idcompany", cancellationToken: ct));
        return new(h?.Name ?? "", h?.Address ?? "", h?.Contact ?? "", h?.Email ?? "", h?.Footer1 ?? "", h?.Footer2 ?? "");
    }

    /// <summary>Takes the next gap-free number: the counter row stays locked until the saving transaction ends.</summary>
    private static async Task<int> NextNumber(SqlConnection c, DbTransaction tx, string kind, CancellationToken ct) =>
        await c.QuerySingleAsync<int>(new CommandDefinition(
            "UPDATE dbo.document_counter WITH (UPDLOCK, HOLDLOCK) SET nextnumber = nextnumber + 1 OUTPUT deleted.nextnumber WHERE kind=@kind",
            new { kind = Ansi(kind, 12) }, tx, cancellationToken: ct));

    private static string Reason(string? value, string missing)
    {
        var reason = ExpenseRules.Optional(value, InvoiceRules.ReasonMax, "Reason") ?? throw new ArgumentException(missing);
        return reason;
    }

    private static Task<InvoiceRow?> LoadInvoice(SqlConnection c, DbTransaction? tx, int id, bool locked, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<InvoiceRow>(new CommandDefinition(
            (locked ? InvoiceSelect.Replace("FROM dbo.sales_invoice i", "FROM dbo.sales_invoice i WITH (UPDLOCK, HOLDLOCK)") : InvoiceSelect) + " WHERE i.id=@id",
            new { id }, tx, cancellationToken: ct));

    private async Task<InvoiceView?> FullInvoice(SqlConnection c, DbTransaction? tx, int id, CancellationToken ct)
    {
        var row = await LoadInvoice(c, tx, id, false, ct);
        if (row is null) return null;
        var lines = await c.QueryAsync<InvoiceLineView>(new CommandDefinition("""
            SELECT id AS Id, serviceid AS ServiceId, description AS Description, quantity AS Quantity, unitprice AS UnitPrice, linetotal AS Total
            FROM dbo.sales_invoice_line WHERE invoiceid=@id ORDER BY id
            """, new { id }, tx, cancellationToken: ct));
        var payments = await c.QueryAsync<InvoicePaymentView>(new CommandDefinition("""
            SELECT r.id AS ReceiptId, r.number AS ReceiptNumber, r.[date] AS [Date], a.amount AS Amount, r.mode AS Mode,
              CAST(CASE WHEN r.reversedutc IS NULL THEN 0 ELSE 1 END AS bit) AS Reversed
            FROM dbo.customer_receipt_allocation a JOIN dbo.customer_receipt r ON r.id=a.receiptid WHERE a.invoiceid=@id ORDER BY r.[date], r.id
            """, new { id }, tx, cancellationToken: ct));
        return InvoiceOf(row, lines.ToList(), payments.ToList());
    }

    private InvoiceView InvoiceOf(InvoiceRow r, IReadOnlyList<InvoiceLineView> lines, IReadOnlyList<InvoicePaymentView> payments)
    {
        var balance = r.Cancelled ? 0 : Math.Max(0, r.Total - r.Paid);
        return new(r.Id, r.Number, r.CustomerId, r.CustomerAccount, r.CustomerName, r.Date, r.DueDate, r.Notes, r.Total, r.Paid, balance,
            InvoiceRules.Status(r.Cancelled, r.Total, r.Paid, r.DueDate, Today), r.Username, r.CancelReason, lines, payments, Version(r));
    }

    private sealed record InvoiceRow(int Id, string Number, int CustomerId, string CustomerAccount, string CustomerName, DateTime Date, DateTime DueDate,
        string? Notes, decimal Total, decimal Paid, bool Cancelled, string Username, string? CancelReason);
}
