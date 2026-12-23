using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M12 payments received (dbo.customer_receipt + dbo.customer_receipt_allocation) and invoice receivables. A payment is applied
/// to the customer's open invoices oldest first unless the user split it; the invoices are locked while it is saved, so two
/// payments at once cannot overpay. The money goes into the mode's account through MoneyLedger. Payments are never edited:
/// a reversal (with a reason) takes the money back out and frees the invoices. A customer moved off Credit can still pay old invoices.
/// </summary>
public sealed partial class SqlInvoiceStore
{
    private const string ReceiptSelect = """
        SELECT r.id AS Id, r.number AS Number, r.customerid AS CustomerId, c.account AS CustomerAccount, c.name AS CustomerName, r.[date] AS [Date],
          r.amount AS Amount, r.mode AS Mode, r.accountid AS AccountId, a.name AS AccountName, r.reference AS Reference, r.notes AS Notes,
          r.username AS Username, CAST(CASE WHEN r.reversedutc IS NULL THEN 0 ELSE 1 END AS bit) AS Reversed, r.reversereason AS ReverseReason
        FROM dbo.customer_receipt r
        JOIN dbo.customer c ON c.idcustomer=r.customerid
        JOIN dbo.money_account a ON a.id=r.accountid
        """;

    public async Task<ReceiptPage> Receipts(string? search, int? customerId, DateTime? from, DateTime? to, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        if (from is { } f && to is { } t && f.Date > t.Date) throw new ArgumentException("The From date must be on or before the To date.");
        var args = new { pattern = Search(search), customerId, from = from?.Date, to = to?.Date, skip, take };
        var cte = $"WITH x AS ({ReceiptSelect}) ";
        const string where = """
            WHERE (@customerId IS NULL OR x.CustomerId=@customerId) AND (@from IS NULL OR x.[Date] >= @from) AND (@to IS NULL OR x.[Date] <= @to)
              AND (@pattern IS NULL OR x.Number LIKE @pattern OR x.CustomerName LIKE @pattern OR x.CustomerAccount LIKE @pattern OR x.Reference LIKE @pattern)
            """;
        await using var c = await Open(ct);
        var totals = await c.QuerySingleAsync<(int Total, decimal? Amount)>(new CommandDefinition(
            cte + $"SELECT COUNT(*), SUM(CASE WHEN x.Reversed=0 THEN x.Amount ELSE 0 END) FROM x {where}", args, cancellationToken: ct));
        var rows = await c.QueryAsync<ReceiptRow>(new CommandDefinition(
            cte + $"SELECT * FROM x {where} ORDER BY x.[Date] DESC, x.Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct));
        return new(rows.Select(r => ReceiptOf(r, [])).ToList(), totals.Total, totals.Amount ?? 0);
    }

    public async Task<ReceiptView?> Receipt(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await FullReceipt(c, null, id, ct);
    }

    public async Task<ReceiptView> ReceivePayment(ReceiptInput input, Actor actor, CancellationToken ct)
    {
        if (input is null) throw new ArgumentException("Payment details are required.");
        var amount = ExpenseRules.Amount(input.Amount, "Amount received");
        var date = ExpenseRules.Date(input.Date, Today, "Payment date");
        var mode = MoneyRules.Mode(input.Mode);
        var reference = MoneyRules.Reference(mode, input.Reference);
        var notes = ExpenseRules.Optional(input.Notes, InvoiceRules.NotesMax, "Notes");

        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (mode == "M-Pesa")
        {
            // Share the source-code reservation with regular billing/matching before taking invoice locks.
            await BillingLock.Take(c, tx, ct);
            await MpesaReferenceGuard.EnsureAvailable(c, tx, reference, ct);
        }
        var customerName = await c.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT name FROM dbo.customer WHERE idcustomer=@CustomerId", new { input.CustomerId }, tx, cancellationToken: ct))
            ?? throw new ArgumentException("Choose a customer.");
        // Locks the customer's open invoices until this payment is saved: a second payment waits and then sees this one.
        var open = (await c.QueryAsync<(int Id, string Number, decimal Balance)>(new CommandDefinition("""
            SELECT i.id, i.number, i.total - ISNULL((SELECT SUM(a.amount) FROM dbo.customer_receipt_allocation a JOIN dbo.customer_receipt r ON r.id=a.receiptid
                                                    WHERE a.invoiceid=i.id AND r.reversedutc IS NULL),0)
            FROM dbo.sales_invoice i WITH (UPDLOCK, HOLDLOCK)
            WHERE i.customerid=@CustomerId AND i.status='Open'
            ORDER BY i.[date], i.id
            """, new { input.CustomerId }, tx, cancellationToken: ct))).Where(i => i.Balance > 0).ToList();
        if (open.Count == 0) throw new ArgumentException("This customer has no unpaid invoices.");

        IReadOnlyList<(int InvoiceId, decimal Amount)> allocations;
        if (input.Allocations is { Count: > 0 } chosen)
        {
            var list = new List<(int, decimal)>();
            foreach (var a in chosen)
            {
                if (a is null || a.Amount == 0) continue;
                var invoice = open.FirstOrDefault(i => i.Id == a.InvoiceId);
                if (invoice.Id == 0) throw new ArgumentException("A chosen invoice is not an unpaid invoice of this customer.");
                if (list.Any(l => l.Item1 == a.InvoiceId)) throw new ArgumentException($"Invoice {invoice.Number} is listed twice.");
                ExpenseRules.Amount(a.Amount, $"Amount for {invoice.Number}");
                if (a.Amount > invoice.Balance) throw new ArgumentException($"The amount for {invoice.Number} is more than its balance ({invoice.Balance:N2}).");
                list.Add((a.InvoiceId, a.Amount));
            }
            if (list.Sum(l => l.Item2) != amount) throw new ArgumentException("The amounts applied to invoices must add up to the amount received.");
            allocations = list;
        }
        else allocations = InvoiceRules.Allocate(amount, open.Select(i => (i.Id, i.Balance)).ToList());

        var account = await MoneyLedger.AccountFor(c, tx, mode, input.AccountId, ct);
        var number = InvoiceRules.Number("RCT", await NextNumber(c, tx, "Receipt", ct));
        var username = await Username(c, tx, actor, ct);
        var id = await c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.customer_receipt(number,customerid,[date],amount,mode,accountid,reference,notes,username,recordedutc)
            VALUES(@number,@CustomerId,@date,@amount,@mode,@accountId,@reference,@notes,@username,@now);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """, new
        {
            number = Ansi(number, 12), input.CustomerId, date, amount, mode = Ansi(mode, 15), accountId = account.Id, reference = Ansi(reference, MoneyRules.ReferenceMax),
            notes = Ansi(notes, InvoiceRules.NotesMax), username = Ansi(username, 45), now = NowUtc
        }, tx, cancellationToken: ct));
        foreach (var (invoiceId, applied) in allocations)
            await c.ExecuteAsync(new CommandDefinition("INSERT dbo.customer_receipt_allocation(receiptid,invoiceid,amount) VALUES(@id,@invoiceId,@applied)",
                new { id, invoiceId, applied }, tx, cancellationToken: ct));
        await MoneyLedger.Record(c, tx, account.Id, date, amount, "InvoicePayment", id, $"Payment {number} from {customerName}", username, NowUtc, ct);
        var after = (await FullReceipt(c, tx, id, ct))!;
        await Audit(c, tx, clock, actor, "PaymentReceived", "Receipt", id, new { number, input.CustomerId, amount, mode, account = account.Name, reference, allocations = after.Allocations }, ct);
        await tx.CommitAsync(ct);
        return after;
    }

    public async Task<ReceiptView?> ReverseReceipt(int id, ReceiptReverseInput input, Actor actor, CancellationToken ct)
    {
        var reason = Reason(input?.Reason, "Give a reason for reversing the payment.");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadReceipt(c, tx, id, true, ct);
        if (before is null) return null;
        if (input!.Version != Version(before)) throw new ConcurrencyConflictException(Stale);
        if (before.Reversed) throw new ArgumentException("This payment is already reversed.");
        var username = await Username(c, tx, actor, ct);
        await c.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.customer_receipt SET reversedby=@username, reversedutc=@now, reversereason=@reason WHERE id=@id",
            new { id, username = Ansi(username, 45), now = NowUtc, reason = Ansi(reason, InvoiceRules.ReasonMax) }, tx, cancellationToken: ct));
        await MoneyLedger.Record(c, tx, before.AccountId, Today, -before.Amount, "Reversal", id, $"Reversed {before.Number}: {reason}", username, NowUtc, ct);
        await Audit(c, tx, clock, actor, "PaymentReversed", "Receipt", id, new { before.Number, before.Amount, before.AccountName, reason }, ct);
        var after = (await FullReceipt(c, tx, id, ct))!;
        await tx.CommitAsync(ct);
        return after;
    }

    public async Task<ReceiptPrintView?> ReceiptPrint(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var receipt = await FullReceipt(c, null, id, ct);
        return receipt is null ? null : new(await Header(c, ct), receipt);
    }

    public async Task<ReceivablePage> Receivables(string? search, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var args = new { pattern = Search(search), today = Today, skip, take };
        const string cte = """
            WITH inv AS (
              SELECT i.customerid, i.[date], i.duedate,
                i.total - ISNULL((SELECT SUM(a.amount) FROM dbo.customer_receipt_allocation a JOIN dbo.customer_receipt r ON r.id=a.receiptid
                                  WHERE a.invoiceid=i.id AND r.reversedutc IS NULL),0) AS Bal
              FROM dbo.sales_invoice i WHERE i.status='Open'),
            g AS (
              SELECT customerid, COUNT(*) AS Invoices, SUM(Bal) AS Balance, SUM(CASE WHEN duedate < @today THEN Bal ELSE 0 END) AS Overdue, MIN([date]) AS OldestDate
              FROM inv WHERE Bal > 0 GROUP BY customerid),
            x AS (
              SELECT c.idcustomer AS CustomerId, c.account AS Account, c.name AS Name, c.contact1 AS Contact, e.estate AS EstateName, c.gate_house_no AS HouseNo,
                g.Invoices, g.Balance, g.Overdue, g.OldestDate
              FROM g JOIN dbo.customer c ON c.idcustomer=g.customerid LEFT JOIN dbo.estate e ON e.id=c.estateid
              WHERE @pattern IS NULL OR c.name LIKE @pattern OR c.account LIKE @pattern OR c.contact1 LIKE @pattern OR c.gate_house_no LIKE @pattern)
            """;
        await using var c = await Open(ct);
        var totals = await c.QuerySingleAsync<(int Total, decimal? Balance, decimal? Overdue)>(new CommandDefinition(
            cte + " SELECT COUNT(*), SUM(Balance), SUM(Overdue) FROM x", args, cancellationToken: ct));
        var rows = await c.QueryAsync<ReceivableView>(new CommandDefinition(
            cte + " SELECT * FROM x ORDER BY Balance DESC, Account OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct));
        return new(rows.ToList(), totals.Total, totals.Balance ?? 0, totals.Overdue ?? 0);
    }

    private static Task<ReceiptRow?> LoadReceipt(SqlConnection c, DbTransaction? tx, int id, bool locked, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<ReceiptRow>(new CommandDefinition(
            (locked ? ReceiptSelect.Replace("FROM dbo.customer_receipt r", "FROM dbo.customer_receipt r WITH (UPDLOCK, HOLDLOCK)") : ReceiptSelect) + " WHERE r.id=@id",
            new { id }, tx, cancellationToken: ct));

    private static async Task<ReceiptView?> FullReceipt(SqlConnection c, DbTransaction? tx, int id, CancellationToken ct)
    {
        var row = await LoadReceipt(c, tx, id, false, ct);
        if (row is null) return null;
        var allocations = await c.QueryAsync<ReceiptAllocationView>(new CommandDefinition("""
            SELECT a.invoiceid AS InvoiceId, i.number AS InvoiceNumber, a.amount AS Amount
            FROM dbo.customer_receipt_allocation a JOIN dbo.sales_invoice i ON i.id=a.invoiceid WHERE a.receiptid=@id ORDER BY i.[date], i.id
            """, new { id }, tx, cancellationToken: ct));
        return ReceiptOf(row, allocations.ToList());
    }

    private static ReceiptView ReceiptOf(ReceiptRow r, IReadOnlyList<ReceiptAllocationView> allocations) =>
        new(r.Id, r.Number, r.CustomerId, r.CustomerAccount, r.CustomerName, r.Date, r.Amount, r.Mode, r.AccountId, r.AccountName, r.Reference, r.Notes,
            r.Username, r.Reversed, r.ReverseReason, allocations, Version(r));

    private sealed record ReceiptRow(int Id, string Number, int CustomerId, string CustomerAccount, string CustomerName, DateTime Date, decimal Amount,
        string Mode, int AccountId, string AccountName, string? Reference, string? Notes, string Username, bool Reversed, string? ReverseReason);
}
