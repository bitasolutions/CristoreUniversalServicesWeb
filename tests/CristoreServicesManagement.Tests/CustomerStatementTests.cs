using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

[Collection("Internal tenant SQL")]
public sealed class CustomerStatementTests(IsolatedTenantDatabases databases)
{
    private async Task<string> Customer(string tenant)
        => await M13.Customer(tenant, await M13.Estate(tenant), 100, status: "InActive");

    private static async Task<int> Line(string tenant, string account, int year, decimal amount, decimal paid, string? memo = null)
    {
        await using var db = new SqlConnection(tenant);
        return await db.QuerySingleAsync<int>("""
            INSERT dbo.customer_statement(invoice_no,cust_acc,[date],amount,paid,memo,entrydate,statementcomment,billyear,IsOpeningAcc)
            OUTPUT inserted.idcustomer_statement VALUES('TEST',@account,'2026-01-02',@amount,@paid,@memo,NULL,NULL,@year,0)
            """, new { account, year, amount, paid, memo });
    }

    [InternalSqlFact]
    public async Task SavedSignedEntriesPageAndPrintPreserveReceiptDatesAndHistory()
    {
        var account = await Customer(databases.TenantA);
        var code = "S" + Guid.NewGuid().ToString("N")[..12];
        var ids = new List<int>();
        for (var n = 0; n < 17; n++) ids.Add(await Line(databases.TenantA, account, 2025, 10.25m, n == 0 ? 100.50m : n == 1 ? -25.25m : 0, n <= 1 ? code : null));
        var rawCode = "R" + Guid.NewGuid().ToString("N")[..12];
        ids.Add(await Line(databases.TenantA, account, 2025, -1.25m, 0, rawCode));
        await Line(databases.TenantA, account, 2026, 999, 0);
        await Line(databases.TenantA, await Customer(databases.TenantA), 2025, 888, 0);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("""
            INSERT dbo.mpesa_details(transaction_number,transaction_date) VALUES(@code,'30/12/25'),(@rawCode,'not-a-date');
            """, new { code, rawCode });
        var before = await db.QuerySingleAsync<(int, decimal, decimal)>("SELECT COUNT(*),SUM(amount),SUM(paid) FROM dbo.customer_statement WHERE cust_acc=@account", new { account });
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;
        var url = $"/api/billing/statements/{account}?year=2025";
        var page = await M12.Read<CustomerStatementPage>(await client.GetAsync(url));
        Assert.Equal((18, 173m, 75.25m), (page.Total, page.TotalAmount, page.TotalPaid));
        Assert.Equal(ids.Take(15), page.Items.Select(x => x.Id));
        Assert.Equal(1, page.Items[0].ReceiptMatches); Assert.Equal("30/12/25", page.Items[0].ReceiptDate);
        Assert.Null(page.Items[0].EntryDate); Assert.Null(page.Items[0].Comment);
        Assert.Equal(new DateTime(2026, 1, 2), page.Items[0].Date); // selection is billyear, not posting-date year
        var next = await M12.Read<CustomerStatementPage>(await client.GetAsync(url + "&skip=15"));
        Assert.Equal(ids.Skip(15), next.Items.Select(x => x.Id));
        Assert.Equal(page.TotalAmount, next.TotalAmount);
        var print = await M12.Read<CustomerStatementPage>(await client.GetAsync(url + "&all=true&skip=100&take=1"));
        Assert.Equal(ids, print.Items.Select(x => x.Id));
        Assert.Equal("not-a-date", print.Items[^1].ReceiptDate); // retain raw legacy provider date without culture parsing
        Assert.Equal(new[] { 2026, 2025 }, await client.GetFromJsonAsync<int[]>($"/api/billing/statements/{account}/years"));
        Assert.Equal(before, await db.QuerySingleAsync<(int, decimal, decimal)>("SELECT COUNT(*),SUM(amount),SUM(paid) FROM dbo.customer_statement WHERE cust_acc=@account", new { account }));
    }

    [InternalSqlFact]
    public async Task ReadsNeedBillingPermissionAndSupportEmptyYearsWithoutCreatingRows()
    {
        var account = await Customer(databases.TenantA);
        var (host, client) = await M12.SignIn(databases, "customers.read"); await using var _h = host; using var _c = client;
        var url = $"/api/billing/statements/{account}";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url + "?year=2025")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url + "/years")).StatusCode);
        using var anonymous = host.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url + "?year=2025")).StatusCode);
        var admin = await host.Seed("admin"); using var allowed = host.Client(); await host.Login(allowed, admin);
        var empty = await M12.Read<CustomerStatementPage>(await allowed.GetAsync(url + "?year=2024"));
        Assert.Empty(empty.Items); Assert.Equal((0, 0m, 0m), (empty.Total, empty.TotalAmount, empty.TotalPaid));
        Assert.Empty((await allowed.GetFromJsonAsync<int[]>(url + "/years"))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await allowed.GetAsync(url + "?year=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await allowed.GetAsync("/api/billing/statements/MISSING-STATEMENT?year=2025")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await allowed.GetAsync("/api/billing/statements/MISSING-STATEMENT/years")).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE account=@account", new { account }));
    }

    [InternalSqlFact]
    public async Task CompletePrintRefusesMoreThanFiveThousandInsteadOfTruncating()
    {
        var account = await Customer(databases.TenantA);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("""
            INSERT dbo.customer_statement(invoice_no,cust_acc,[date],amount,paid,billyear)
            SELECT TOP (5001) 'TEST',@account,'2025-01-01',1,0,2025 FROM sys.all_objects a CROSS JOIN sys.all_objects b
            """, new { account });
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;
        var url = $"/api/billing/statements/{account}?year=2025";
        var page = await M12.Read<CustomerStatementPage>(await client.GetAsync(url + "&take=10000"));
        Assert.Equal(5001, page.Total); Assert.Equal(100, page.Items.Count); Assert.Equal(5001m, page.TotalAmount);
        var refused = await client.GetAsync(url + "&all=true");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("no partial statement", await refused.Content.ReadAsStringAsync());
    }

    [InternalSqlFact]
    public async Task SameAccountInDifferentTenantsReturnsOnlyItsOwnYearAndTotals()
    {
        var a = await Customer(databases.TenantA); var b = await Customer(databases.TenantB);
        await using var db = new SqlConnection(databases.TenantB);
        await db.ExecuteAsync("UPDATE dbo.customer SET account=@a WHERE account=@b", new { a, b });
        await Line(databases.TenantA, a, 2025, 123.45m, 67.89m);
        await Line(databases.TenantB, a, 2024, 900, 100);
        await using var host = new TenantApiHost(databases);
        var user = await host.Seed("admin", mirror: true);
        using var one = host.Client(); using var two = host.Client();
        await host.Login(one, user); await host.Login(two, user, "tenant-b");
        var first = await M12.Read<CustomerStatementPage>(await one.GetAsync($"/api/billing/statements/{a}?year=2025&all=true"));
        var second = await M12.Read<CustomerStatementPage>(await two.GetAsync($"/api/billing/statements/{a}?year=2024&all=true"));
        Assert.Equal((123.45m, 67.89m), (first.TotalAmount, first.TotalPaid));
        Assert.Equal((900m, 100m), (second.TotalAmount, second.TotalPaid));
        Assert.Empty((await M12.Read<CustomerStatementPage>(await two.GetAsync($"/api/billing/statements/{a}?year=2025"))).Items);
        Assert.Equal(new[] { 2025 }, await one.GetFromJsonAsync<int[]>($"/api/billing/statements/{a}/years"));
        Assert.Equal(new[] { 2024 }, await two.GetFromJsonAsync<int[]>($"/api/billing/statements/{a}/years"));
    }
}