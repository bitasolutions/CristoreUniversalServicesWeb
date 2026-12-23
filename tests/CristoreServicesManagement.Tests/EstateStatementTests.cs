using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

[Collection("Internal tenant SQL")]
public sealed class EstateStatementTests(IsolatedTenantDatabases databases)
{
    private static async Task Line(string tenant, string account, decimal amount, decimal paid, int year = 2025)
    {
        await using var db = new SqlConnection(tenant);
        await db.ExecuteAsync("""
            INSERT dbo.customer_statement(invoice_no,cust_acc,[date],amount,paid,billyear)
            VALUES('TEST',@account,'2026-01-02',@amount,@paid,@year)
            """, new { account, amount, paid, year });
    }
    private static string Url(int estate, string extra = "") => $"/api/billing/estate-statements?estateId={estate}&year=2025{extra}";

    [InternalSqlFact]
    public async Task SummaryPagesAllStatusesAndCompleteBatchMatchesSavedIndividualStatements()
    {
        var estate = await M13.Estate(databases.TenantA);
        var accounts = new List<string>();
        await using var db = new SqlConnection(databases.TenantA);
        for (var n = 0; n < 17; n++)
        {
            var account = await M13.Customer(databases.TenantA, estate, 100, status: n % 2 == 0 ? "InActive" : "Active");
            accounts.Add(account);
            await db.ExecuteAsync("UPDATE dbo.customer SET gate_house_no=@house WHERE account=@account", new { account, house = "H" + n.ToString("D2") });
            // Lower-case legacy account matches still attach to the canonical customer under SQL collation.
            await Line(databases.TenantA, account.ToLowerInvariant(), 10.25m, n == 0 ? 100.50m : 0);
        }
        await Line(databases.TenantA, accounts[0], -1.25m, -25.25m);
        await Line(databases.TenantA, accounts[0], 999, 0, 2026);
        await M13.Customer(databases.TenantA, estate, 100); // no saved entries: excluded explicitly
        await Line(databases.TenantA, await M13.Customer(databases.TenantA, await M13.Estate(databases.TenantA), 100), 888, 0);
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;
        var first = await M12.Read<EstateStatementPage>(await client.GetAsync(Url(estate)));
        Assert.Equal((17, 18, 173m, 75.25m, false), (first.Total, first.TotalEntries, first.TotalAmount, first.TotalPaid, first.Complete));
        Assert.Equal(accounts.Take(15), first.Items.Select(x => x.Account));
        Assert.All(first.Items, item => Assert.Empty(item.Items));
        var next = await M12.Read<EstateStatementPage>(await client.GetAsync(Url(estate, "&skip=15")));
        Assert.Equal(accounts.Skip(15), next.Items.Select(x => x.Account));
        var complete = await M12.Read<EstateStatementPage>(await client.GetAsync(Url(estate, "&all=true&skip=999&take=1")));
        Assert.True(complete.Complete); Assert.Equal(accounts, complete.Items.Select(x => x.Account));
        Assert.Equal(18, complete.Items.Sum(x => x.Items.Count));
        Assert.All(complete.Items, item => Assert.Equal(item.Total, item.Items.Count));
        var single = await M12.Read<CustomerStatementPage>(await client.GetAsync($"/api/billing/statements/{accounts[0]}?year=2025&all=true"));
        Assert.Equal(single.Items, complete.Items[0].Items);
        Assert.Equal(single.TotalAmount, complete.Items[0].TotalAmount);
        Assert.Equal(single.TotalPaid, complete.Items[0].TotalPaid);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE estateid=@estate", new { estate }));
    }

    [InternalSqlFact]
    public async Task ExplicitEstateYearAndBillingReadAreRequiredWhileAdminCanReadEmptyEstates()
    {
        var estate = await M13.Estate(databases.TenantA);
        var (host, client) = await M12.SignIn(databases, "customers.read"); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url(estate))).StatusCode);
        using var anonymous = host.Client(); Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url(estate))).StatusCode);
        var admin = await host.Seed("admin"); using var allowed = host.Client(); await host.Login(allowed, admin);
        var empty = await M12.Read<EstateStatementPage>(await allowed.GetAsync(Url(estate, "&all=true")));
        Assert.Empty(empty.Items); Assert.True(empty.Complete); Assert.Equal((0, 0, 0m, 0m), (empty.Total, empty.TotalEntries, empty.TotalAmount, empty.TotalPaid));
        Assert.Equal(HttpStatusCode.BadRequest, (await allowed.GetAsync(Url(0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await allowed.GetAsync($"/api/billing/estate-statements?estateId={estate}&year=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await allowed.GetAsync("/api/billing/estate-statements?year=2025")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await allowed.GetAsync(Url(int.MaxValue))).StatusCode);
    }

    [InternalSqlFact]
    public async Task OversizedCustomerAndEntryBatchesRefuseWithoutTruncatingThePreview()
    {
        var estate = await M13.Estate(databases.TenantA);
        var entryEstate = await M13.Estate(databases.TenantA);
        var marker = Guid.NewGuid().ToString("N")[..8];
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("""
            ;WITH n AS (SELECT TOP (501) ROW_NUMBER() OVER(ORDER BY a.object_id,b.object_id) AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b)
            INSERT dbo.customer(account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no,paymentperiod,charges,estateid)
            SELECT @marker+CAST(n AS varchar(10)),'BATCH TEST',@phonePrefix+RIGHT('000'+CAST(n AS varchar(3)),3),'','Active','2025-01-01','Cash','T','H',1,100,@estate FROM n;
            INSERT dbo.customer_statement(invoice_no,cust_acc,[date],amount,paid,billyear)
            SELECT 'TEST',account,'2025-01-01',1,0,2025 FROM dbo.customer WHERE estateid=@estate;
            """, new { estate, marker, phonePrefix = "08" + Random.Shared.Next(100000).ToString("D5") });
        var account = await M13.Customer(databases.TenantA, entryEstate, 100);
        await db.ExecuteAsync("""
            INSERT dbo.customer_statement(invoice_no,cust_acc,[date],amount,paid,billyear)
            SELECT TOP(5001) 'TEST',@account,'2025-01-01',1,0,2025 FROM sys.all_objects a CROSS JOIN sys.all_objects b
            """, new { account });
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;
        var preview = await M12.Read<EstateStatementPage>(await client.GetAsync(Url(estate, "&take=10000")));
        Assert.Equal(501, preview.Total); Assert.Equal(100, preview.Items.Count);
        foreach (var id in new[] { estate, entryEstate })
        {
            var refused = await client.GetAsync(Url(id, "&all=true"));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("no partial batch", await refused.Content.ReadAsStringAsync());
        }
    }

    [InternalSqlFact]
    public async Task SameEstateIdIsTenantLocalAndHistoricalSelectionUsesCurrentEstateAssignment()
    {
        var id = Random.Shared.Next(100000, 900000);
        foreach (var tenant in new[] { databases.TenantA, databases.TenantB })
        {
            await using var db = new SqlConnection(tenant);
            await db.ExecuteAsync("SET IDENTITY_INSERT dbo.estate ON; INSERT dbo.estate(id,estate_no,estate,charges) VALUES(@id,@code,'BATCH ESTATE',100); SET IDENTITY_INSERT dbo.estate OFF;", new { id, code = Guid.NewGuid().ToString("N")[..5] });
        }
        var first = await M13.Customer(databases.TenantA, id, 100);
        var second = await M13.Customer(databases.TenantB, id, 100);
        await Line(databases.TenantA, first, 123.45m, 67.89m);
        await Line(databases.TenantB, second, 900, 100);
        await using var host = new TenantApiHost(databases); var user = await host.Seed("admin", mirror: true);
        using var one = host.Client(); using var two = host.Client(); await host.Login(one, user); await host.Login(two, user, "tenant-b");
        var a = await M12.Read<EstateStatementPage>(await one.GetAsync(Url(id, "&all=true")));
        var b = await M12.Read<EstateStatementPage>(await two.GetAsync(Url(id, "&all=true")));
        Assert.Equal(first, Assert.Single(a.Items).Account); Assert.Equal(123.45m, a.TotalAmount);
        Assert.Equal(second, Assert.Single(b.Items).Account); Assert.Equal(900m, b.TotalAmount);
        var movedTo = await M13.Estate(databases.TenantA);
        await using var dbA = new SqlConnection(databases.TenantA);
        await dbA.ExecuteAsync("UPDATE dbo.customer SET estateid=@movedTo WHERE account=@first", new { movedTo, first });
        Assert.Empty((await M12.Read<EstateStatementPage>(await one.GetAsync(Url(id)))).Items);
        Assert.Equal(first, Assert.Single((await M12.Read<EstateStatementPage>(await one.GetAsync(Url(movedTo, "&all=true")))).Items).Account);
    }
}