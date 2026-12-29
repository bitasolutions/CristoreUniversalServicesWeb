using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// Owner 29 Dec 2026: an admin may delete a customer added by mistake (a duplicate, say) only while it has no payment history at all.
// Its own billing row and opening statement line go with it; anything showing money received, or an invoice, keeps it.
[Collection("Internal tenant SQL")]
public sealed class CustomerDeleteTests(IsolatedTenantDatabases databases)
{
    private static int Year => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Africa/Nairobi")).Year;
    private static string Phone() => "07" + Random.Shared.Next(0, 100_000_000).ToString("D8");

    private async Task<CustomerView> NewCustomer(HttpClient client, string category = "Cash")
    {
        var estate = await M13.Estate(databases.TenantA);
        var input = new CustomerInput("delete me", "Delete M", Phone(), "", "Active", new DateTime(Year, 1, 1), category, estate, "d1", "", 1, 300,
            null, 0, true, false, "January") with { FirstPaymentYear = Year };
        return await M12.Read<CustomerView>(await client.PostAsJsonAsync("/api/customers", input), HttpStatusCode.Created);
    }

    private static Task<HttpResponseMessage> Delete(HttpClient client, CustomerView c, string? account = null) =>
        client.PostAsJsonAsync($"/api/customers/{c.Id}/delete", new CustomerDeleteInput(account ?? c.Account));

    private async Task<int> Rows(string account) =>
        await new SqlConnection(databases.TenantA).QuerySingleAsync<int>("""
            SELECT (SELECT COUNT(*) FROM dbo.customer WHERE account=@account) + (SELECT COUNT(*) FROM dbo.balance WHERE account=@account)
                 + (SELECT COUNT(*) FROM dbo.customer_statement WHERE cust_acc=@account)
            """, new { account });

    private static async Task<string> Detail(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("detail", out var d) ? d.GetString() ?? "" : "";

    [InternalSqlFact]
    public async Task ACustomerWithNoPaymentHistoryIsDeletedWithItsBillingRowAndOpeningLine()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customer = await NewCustomer(client);
        Assert.True(await Rows(customer.Account) >= 2);
        var response = await Delete(client, customer);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await Rows(customer.Account));
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE Action='CustomerDeleted' AND EntityId=@Id", new { customer.Id }));
        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, customer)).StatusCode);
    }

    [InternalSqlFact]
    public async Task AnyPaymentHistoryKeepsTheCustomer()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        var blockers = new (string Label, string Sql)[]
        {
            ("payments", "INSERT dbo.paidtoday([date],amount,payment_id,username,paidmode,customer,paidmonth,transactionno) VALUES(GETDATE(),100,'','desk','Cash',@account,'january/2026','')"),
            ("payments", "UPDATE dbo.balance SET march=300 WHERE account=@account"),
            ("payments", "UPDATE dbo.customer_statement SET paid=50 WHERE cust_acc=@account"),
        };
        foreach (var (label, sql) in blockers)
        {
            var customer = await NewCustomer(client);
            await db.ExecuteAsync(sql, new { account = customer.Account });
            var refused = await Delete(client, customer);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            var detail = await Detail(refused);
            Assert.Contains("has payment history", detail);
            Assert.Contains(label, detail);
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.customer WHERE idcustomer=@Id", new { customer.Id }));
        }

        var paid = await NewCustomer(client);
        await M12.Read<RegularPaymentView>(await RegularPaymentTests.Pay(client, paid.Account, 300, M12.Today, "Cash", month: 1, year: Year), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await Delete(client, paid)).StatusCode);

        var invoiced = await NewCustomer(client, "Credit");
        await M12.Read<InvoiceView>(await client.PostAsJsonAsync("/api/invoices", new InvoiceInput(invoiced.Id, M12.Today, null, null,
            [new InvoiceLineInput(null, "Collection", 1, 500)])), HttpStatusCode.Created);
        var refusedInvoice = await Delete(client, invoiced);
        Assert.Equal(HttpStatusCode.BadRequest, refusedInvoice.StatusCode);
        Assert.Contains("invoices", await Detail(refusedInvoice));
    }

    [InternalSqlFact]
    public async Task OnlyAnAdminDeletesAndTheAccountMustMatch()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customer = await NewCustomer(client);
        var stale = await Delete(client, customer, "CA0");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var (host2, user) = await M12.SignIn(databases, "customers.read", "customers.write"); await using var _h2 = host2; using var _u = user;
        Assert.Equal(HttpStatusCode.Forbidden, (await Delete(user, customer)).StatusCode);
        Assert.Equal(1, await new SqlConnection(databases.TenantA).ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.customer WHERE idcustomer=@Id", new { customer.Id }));
    }
}
