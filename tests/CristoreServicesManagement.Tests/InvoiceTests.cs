using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M12 invoices: credit customers only, gap-free numbers, cancel while unpaid, print with the company header.
[Collection("Internal tenant SQL")]
public sealed class InvoiceTests(IsolatedTenantDatabases databases)
{
    private static InvoiceInput OneLine(int customerId, decimal price = 500, DateTime? date = null) =>
        new(customerId, date ?? M12.Today, null, null, [new InvoiceLineInput(null, "Garbage collection", 1, price)]);

    [InternalSqlFact]
    public async Task OnlyActiveCreditCustomersCanBeInvoiced()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var cash = await Customers.Create(databases.TenantA, "Cash");
        var legacy = await Customers.Create(databases.TenantA, "Invoice");
        var inactive = await Customers.Create(databases.TenantA, "Credit", "Inactive");
        var refused = await client.PostAsJsonAsync("/api/invoices", OneLine(cash.Id));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Only credit customers can be invoiced.", await refused.Content.ReadAsStringAsync());
        await M12.Read<InvoiceView>(await client.PostAsJsonAsync("/api/invoices", OneLine(legacy.Id)), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/invoices", OneLine(inactive.Id))).StatusCode);

        var found = await M12.Read<List<CreditCustomerView>>(await client.GetAsync($"/api/credit-customers?search={legacy.Account}"));
        Assert.Equal((legacy.Id, 500m), (found.Single().Id, found.Single().InvoiceBalance));
        Assert.Empty(await M12.Read<List<CreditCustomerView>>(await client.GetAsync($"/api/credit-customers?search={cash.Account}")));
    }

    [InternalSqlFact]
    public async Task InvoiceTotalsNumbersAndDefaults()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customer = await Customers.Create(databases.TenantA, "Credit");
        var service = await M12.Read<ServiceView>(await client.PostAsJsonAsync("/api/services", new ServiceInput(M12.Name("service"), 350.5m)), HttpStatusCode.Created);
        var first = await M12.Read<InvoiceView>(await client.PostAsJsonAsync("/api/invoices", new InvoiceInput(customer.Id, M12.Today.AddDays(-1), null, " First month ",
            [new InvoiceLineInput(service.Id, "  ", 2, 350.5m), new InvoiceLineInput(null, "Extra bin", 1, 100)])), HttpStatusCode.Created);
        Assert.Equal((801.00m, 0m, 801.00m, "Unpaid", "First month"), (first.Total, first.Paid, first.Balance, first.Status, first.Notes));
        Assert.Equal(M12.Today.AddDays(29), first.DueDate);
        Assert.Equal([service.Name, "Extra bin"], first.Lines.Select(l => l.Description).ToList());
        Assert.Equal(701.00m, first.Lines[0].Total);

        var second = await M12.Read<InvoiceView>(await client.PostAsJsonAsync("/api/invoices", OneLine(customer.Id)), HttpStatusCode.Created);
        Assert.Matches("^INV-[0-9]{6}$", first.Number);
        Assert.Equal(int.Parse(first.Number[4..]) + 1, int.Parse(second.Number[4..]));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/invoices", OneLine(customer.Id, date: M12.Today.AddDays(1)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/invoices", OneLine(customer.Id) with { DueDate = M12.Today.AddDays(-1) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/invoices", new InvoiceInput(customer.Id, M12.Today, null, null, []))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/invoices", OneLine(customer.Id, 0))).StatusCode); // total must be > 0

        var page = await M12.Read<InvoicePage>(await client.GetAsync($"/api/invoices?customerId={customer.Id}&status=unpaid"));
        Assert.Equal((2, 1301m, 1301m), (page.Total, page.TotalAmount, page.TotalBalance));
        Assert.Empty(page.Items[0].Lines);
    }

    [InternalSqlFact]
    public async Task UnpaidInvoiceCanBeCancelledWithAReason()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customer = await Customers.Create(databases.TenantA, "Credit");
        var invoice = await M12.Read<InvoiceView>(await client.PostAsJsonAsync("/api/invoices", OneLine(customer.Id)), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/invoices/{invoice.Id}/cancel", new InvoiceCancelInput(invoice.Version, " "))).StatusCode);
        var cancelled = await M12.Read<InvoiceView>(await client.PostAsJsonAsync($"/api/invoices/{invoice.Id}/cancel", new InvoiceCancelInput(invoice.Version, "Wrong customer")));
        Assert.Equal(("Cancelled", 0m, "Wrong customer"), (cancelled.Status, cancelled.Balance, cancelled.CancelReason));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/invoices/{invoice.Id}/cancel", new InvoiceCancelInput(invoice.Version, "again"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/invoices/{invoice.Id}/cancel", new InvoiceCancelInput(cancelled.Version, "again"))).StatusCode);
    }

    [InternalSqlFact]
    public async Task PrintIncludesCompanyHeaderForInvoiceReaders()
    {
        var (host, admin) = await M12.SignIn(databases); await using var _h = host; using var _a = admin;
        var customer = await Customers.Create(databases.TenantA, "Credit");
        var invoice = await M12.Read<InvoiceView>(await admin.PostAsJsonAsync("/api/invoices", OneLine(customer.Id)), HttpStatusCode.Created);
        var (readerHost, reader) = await M12.SignIn(databases, "invoices.read"); await using var _rh = readerHost; using var _r = reader;
        var print = await M12.Read<InvoicePrintView>(await reader.GetAsync($"/api/invoices/{invoice.Id}/print"));
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(await db.QuerySingleAsync<string>("SELECT TOP (1) name FROM dbo.company_details ORDER BY idcompany"), print.Company.Name);
        Assert.Equal((invoice.Number, 1, customer.Phone), (print.Invoice.Number, print.Invoice.Lines.Count, print.CustomerContact));
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/invoices", OneLine(customer.Id))).StatusCode);
    }

    [InternalSqlFact]
    public async Task InvoicesAreTenantIsolated()
    {
        await using var b = new SqlConnection(databases.TenantB);
        var customer = await Customers.Create(databases.TenantB, "Credit");
        // An id far above anything tenant A creates, so a 404 can only mean tenant A's database was queried.
        var otherId = 900000 + Random.Shared.Next(1, 99999);
        await b.ExecuteAsync("""
            SET IDENTITY_INSERT dbo.sales_invoice ON;
            INSERT dbo.sales_invoice(id,number,customerid,[date],duedate,total,status,createdby,createdutc)
            VALUES(@otherId,@n,@Id,@d,@d,10,'Open','test',SYSUTCDATETIME());
            SET IDENTITY_INSERT dbo.sales_invoice OFF;
            """, new { otherId, n = "INV-B" + Random.Shared.Next(100000, 999999), customer.Id, d = M12.Today });
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        await using (var a = new SqlConnection(databases.TenantA))
            Assert.Equal(0, await a.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.sales_invoice WHERE id=@otherId", new { otherId }));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/invoices/{otherId}")).StatusCode);
    }
}

/// <summary>Synthetic desktop customers for M12 tests (no production rows).</summary>
internal static class Customers
{
    public sealed record Created(int Id, string Account, string Phone);

    public static async Task<Created> Create(string tenant, string category, string status = "Active", decimal currentBalance = 0)
    {
        var account = "M" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var phone = "07" + Random.Shared.Next(10000000, 99999999);
        await using var db = new SqlConnection(tenant);
        var id = await db.QuerySingleAsync<int>("""
            INSERT dbo.customer(account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no,currentbalance)
            OUTPUT inserted.idcustomer VALUES(@account,@name,@phone,'',@status,@d,@category,'X001','H7',@currentBalance)
            """, new { account, name = "INVOICE TEST " + account, phone, status, d = M12.Today, category, currentBalance });
        return new(id, account, phone);
    }
}
