using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M12 payments received against invoices: oldest first, three modes into money accounts, reversal, receivables from invoices.
[Collection("Internal tenant SQL")]
public sealed class ReceiptTests(IsolatedTenantDatabases databases)
{
    private static async Task<InvoiceView> Invoice(HttpClient client, int customerId, decimal amount, int daysAgo = 0) =>
        await M12.Read<InvoiceView>(await client.PostAsJsonAsync("/api/invoices",
            new InvoiceInput(customerId, M12.Today.AddDays(-daysAgo), null, null, [new InvoiceLineInput(null, "Collection", 1, amount)])), HttpStatusCode.Created);

    private static ReceiptInput Pay(int customerId, decimal amount, string mode = "M-Pesa", string? reference = "__unique__", int? accountId = null,
        IReadOnlyList<ReceiptAllocationInput>? allocations = null) =>
        new(customerId, M12.Today, amount, mode, accountId, reference == "__unique__" ? "T" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant() : reference, null, allocations);

    private static async Task<MoneyAccountView> Account(HttpClient client, string kind) =>
        (await client.GetFromJsonAsync<List<MoneyAccountView>>("/api/money-accounts"))!.First(a => a.Kind == kind);

    [InternalSqlFact]
    public async Task PaymentIsAppliedOldestFirstAndMovesMoneyIn()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customer = await Customers.Create(databases.TenantA, "Credit");
        var older = await Invoice(client, customer.Id, 500, 5);
        var newer = await Invoice(client, customer.Id, 300);
        var mobile = (await Account(client, "MobileMoney")).Balance;
        var receipt = await M12.Read<ReceiptView>(await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 600, reference: " qk1 ")), HttpStatusCode.Created);
        Assert.Matches("^RCT-[0-9]{6}$", receipt.Number);
        Assert.Equal(("M-Pesa", "Mobile money", "QK1"), (receipt.Mode, receipt.AccountName, receipt.Reference));
        Assert.Equal([(older.Id, 500m), (newer.Id, 100m)], receipt.Allocations.Select(a => (a.InvoiceId, a.Amount)).ToList());
        Assert.Equal("Paid", (await client.GetFromJsonAsync<InvoiceView>($"/api/invoices/{older.Id}"))!.Status);
        var part = (await client.GetFromJsonAsync<InvoiceView>($"/api/invoices/{newer.Id}"))!;
        Assert.Equal(("Part paid", 200m, receipt.Number), (part.Status, part.Balance, part.Payments.Single().ReceiptNumber));
        Assert.Equal(mobile + 600, (await Account(client, "MobileMoney")).Balance);

        var print = await M12.Read<ReceiptPrintView>(await client.GetAsync($"/api/receipts/{receipt.Id}/print"));
        Assert.Equal((receipt.Number, 2), (print.Receipt.Number, print.Receipt.Allocations.Count));
        Assert.False(string.IsNullOrEmpty(print.Company.Name));
    }

    [InternalSqlFact]
    public async Task ExplicitAllocationsMustMatchTheAmount()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customer = await Customers.Create(databases.TenantA, "Credit");
        var other = await Customers.Create(databases.TenantA, "Credit");
        var older = await Invoice(client, customer.Id, 500, 5);
        var newer = await Invoice(client, customer.Id, 300);
        var foreign = await Invoice(client, other.Id, 300);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 300, allocations: [new(newer.Id, 200)]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 300, allocations: [new(foreign.Id, 300)]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 400, allocations: [new(newer.Id, 400)]))).StatusCode);
        var receipt = await M12.Read<ReceiptView>(await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 300, allocations: [new(newer.Id, 300)])), HttpStatusCode.Created);
        Assert.Equal([(newer.Id, 300m)], receipt.Allocations.Select(a => (a.InvoiceId, a.Amount)).ToList());
        Assert.Equal(500m, (await client.GetFromJsonAsync<InvoiceView>($"/api/invoices/{older.Id}"))!.Balance);
    }

    [InternalSqlFact]
    public async Task OverpaymentAndBadModesAreRefused()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customer = await Customers.Create(databases.TenantA, "Credit");
        await Invoice(client, customer.Id, 500);
        var petty = await Account(client, "Cash");
        var inactive = await M12.Read<MoneyAccountView>(await client.PostAsJsonAsync("/api/money-accounts", new MoneyAccountInput(M12.Name("closed"), null, null, 0, M12.Today, false)), HttpStatusCode.Created);
        var overpaid = await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 501));
        Assert.Equal(HttpStatusCode.BadRequest, overpaid.StatusCode);
        Assert.Contains("more than the customer owes", await overpaid.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 100, "Cheque"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 100, "Bank transfer", "T1"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 100, "Bank transfer", "T1", petty.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 100, "Bank transfer", "T1", inactive.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 100, "M-Pesa", null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 100) with { Date = M12.Today.AddDays(1) })).StatusCode);
        var cash = await M12.Read<ReceiptView>(await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 100, "cash", null)), HttpStatusCode.Created);
        Assert.Equal(("Cash", petty.Id), (cash.Mode, cash.AccountId));
    }

    [InternalSqlFact]
    public async Task ReversalRestoresBalancesAndAllowsCancel()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customer = await Customers.Create(databases.TenantA, "Credit");
        var invoice = await Invoice(client, customer.Id, 500);
        var receipt = await M12.Read<ReceiptView>(await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 500)), HttpStatusCode.Created);
        var paid = (await client.GetFromJsonAsync<InvoiceView>($"/api/invoices/{invoice.Id}"))!;
        var cancel = await client.PostAsJsonAsync($"/api/invoices/{invoice.Id}/cancel", new InvoiceCancelInput(paid.Version, "Duplicate"));
        Assert.Equal(HttpStatusCode.BadRequest, cancel.StatusCode);
        Assert.Contains("Reverse its payments first.", await cancel.Content.ReadAsStringAsync());

        var mobile = (await Account(client, "MobileMoney")).Balance;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/receipts/{receipt.Id}/reverse", new ReceiptReverseInput(receipt.Version, ""))).StatusCode);
        var reversed = await M12.Read<ReceiptView>(await client.PostAsJsonAsync($"/api/receipts/{receipt.Id}/reverse", new ReceiptReverseInput(receipt.Version, "Wrong customer")));
        Assert.Equal((true, "Wrong customer"), (reversed.Reversed, reversed.ReverseReason));
        Assert.Equal(mobile - 500, (await Account(client, "MobileMoney")).Balance);
        var unpaid = (await client.GetFromJsonAsync<InvoiceView>($"/api/invoices/{invoice.Id}"))!;
        Assert.Equal(("Unpaid", 500m, true), (unpaid.Status, unpaid.Balance, unpaid.Payments.Single().Reversed));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/receipts/{receipt.Id}/reverse", new ReceiptReverseInput(reversed.Version, "again"))).StatusCode);
        await M12.Read<InvoiceView>(await client.PostAsJsonAsync($"/api/invoices/{invoice.Id}/cancel", new InvoiceCancelInput(unpaid.Version, "Duplicate")));

        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.money_movement WHERE sourcekind='Reversal' AND sourceid=@Id AND amount=-500", receipt));
    }

    [InternalSqlFact]
    public async Task ConcurrentPaymentsCannotOverpayAnInvoice()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customer = await Customers.Create(databases.TenantA, "Credit");
        var invoice = await Invoice(client, customer.Id, 500);
        var mobile = await Account(client, "MobileMoney");
        // Another payment is being saved: it holds the invoice and has applied 400 but not committed yet.
        await using var other = new SqlConnection(databases.TenantA); await other.OpenAsync();
        await using var tx = await other.BeginTransactionAsync();
        await other.ExecuteAsync("SELECT id FROM dbo.sales_invoice WITH (UPDLOCK, HOLDLOCK) WHERE id=@Id", invoice, tx);
        var request = client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 400));
        await Task.Delay(1500);
        Assert.False(request.IsCompleted, "The second payment must wait for the first.");
        var receiptId = await other.QuerySingleAsync<int>("""
            INSERT dbo.customer_receipt(number,customerid,[date],amount,mode,accountid,reference,username,recordedutc)
            OUTPUT inserted.id VALUES(@n,@cid,@d,400,'M-Pesa',@acc,'QK9','test',SYSUTCDATETIME())
            """, new { n = "RCT-T" + Random.Shared.Next(1000000, 9999999), cid = customer.Id, d = M12.Today, acc = mobile.Id }, tx);
        await other.ExecuteAsync("INSERT dbo.customer_receipt_allocation(receiptid,invoiceid,amount) VALUES(@receiptId,@Id,400)", new { receiptId, invoice.Id }, tx);
        await tx.CommitAsync();
        var second = await request;
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal(400m, (await client.GetFromJsonAsync<InvoiceView>($"/api/invoices/{invoice.Id}"))!.Paid);
    }

    [InternalSqlFact]
    public async Task CustomerNoLongerCreditCanStillPayExistingInvoices()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customer = await Customers.Create(databases.TenantA, "Credit");
        await Invoice(client, customer.Id, 500);
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("UPDATE dbo.customer SET category='Cash' WHERE idcustomer=@Id", customer);
        await M12.Read<ReceiptView>(await client.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 200)), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/invoices",
            new InvoiceInput(customer.Id, M12.Today, null, null, [new InvoiceLineInput(null, "More", 1, 10)]))).StatusCode);
    }

    [InternalSqlFact]
    public async Task ReceivablesListInvoiceBalancesOnly()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var owesServices = await Customers.Create(databases.TenantA, "Cash", currentBalance: 1234.50m);
        var invoiced = await Customers.Create(databases.TenantA, "Credit");
        await Invoice(client, invoiced.Id, 500, 40); // due 10 days ago
        await Invoice(client, invoiced.Id, 300);
        Assert.Equal(0, (await M12.Read<ReceivablePage>(await client.GetAsync($"/api/receivables?search={owesServices.Account}"))).Total);
        var page = await M12.Read<ReceivablePage>(await client.GetAsync($"/api/receivables?search={invoiced.Account}"));
        var row = page.Items.Single();
        Assert.Equal((invoiced.Id, 2, 800m, 500m, M12.Today.AddDays(-40)), (row.CustomerId, row.Invoices, row.Balance, row.Overdue, row.OldestDate));
        Assert.Equal((800m, 500m), (page.TotalBalance, page.TotalOverdue));
    }

    [InternalSqlFact]
    public async Task ReceivingNeedsPaymentsReceive()
    {
        var (host, admin) = await M12.SignIn(databases); await using var _h = host; using var _a = admin;
        var customer = await Customers.Create(databases.TenantA, "Credit");
        await Invoice(admin, customer.Id, 500);
        var (readerHost, reader) = await M12.SignIn(databases, "invoices.read"); await using var _rh = readerHost; using var _r = reader;
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync($"/api/receipts?customerId={customer.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/receivables")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/receipts", Pay(customer.Id, 100))).StatusCode);
        var (noneHost, none) = await M12.SignIn(databases, []); await using var _nh = noneHost; using var _n = none;
        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync("/api/receivables")).StatusCode);
    }
}
