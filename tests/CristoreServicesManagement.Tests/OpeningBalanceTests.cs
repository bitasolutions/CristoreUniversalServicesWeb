using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M05 opening balances: desktop CustomerOpeningBalance port, scoped to one dbo.balance year row, with reason + audit.
[Collection("Internal tenant SQL")]
public sealed class OpeningBalanceTests(IsolatedTenantDatabases databases)
{
    private sealed record Seeded(string Account, int EstateId, int Row2031, int Row2032);

    /// <summary>Synthetic customer with balance rows for 2031 (bf 1000, Jan+Feb paid 600) and 2032, plus an optional OB line.</summary>
    private async Task<Seeded> Seed(int? obBillYear = 2031, bool customer = true)
    {
        var marker = Random.Shared.Next(0, 100_000_000).ToString("D8");
        var account = "OB" + marker;
        await using var db = new SqlConnection(databases.TenantA);
        var estateCode = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        var estateId = await db.QuerySingleAsync<int>("INSERT dbo.estate(estate_no,estate,start_no,charges) VALUES(@estateCode,@name,1,300); SELECT CONVERT(int,SCOPE_IDENTITY());",
            new { estateCode, name = "OB ESTATE " + estateCode });
        if (customer)
            await db.ExecuteAsync("""
                INSERT dbo.customer(account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no,charges,estateid)
                VALUES(@account,@name,@contact,'','Active','2031-01-01','Cash',@house,'',300,@estateId)
                """, new { account, name = "BALANCE CUSTOMER " + marker, contact = "09" + marker, house = estateCode + "001", estateId });
        const string balance = """
            INSERT dbo.balance(account,code,january,february,[year],estateid,openingbalance,charges,bf,cbalance) VALUES(@account,'',@jan,@feb,@year,@estateId,@opening,300,@bf,@cbalance);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """;
        var r1 = await db.QuerySingleAsync<int>(balance, new { account, jan = 300, feb = 300, year = 2031, estateId, opening = 4600m, bf = 1000m, cbalance = 3600m });
        var r2 = await db.QuerySingleAsync<int>(balance, new { account, jan = 0, feb = 0, year = 2032, estateId, opening = 5000m, bf = 5000m, cbalance = 3600m });
        if (obBillYear is { } y)
            await db.ExecuteAsync("INSERT dbo.customer_statement(invoice_no,cust_acc,date,amount,paid,memo,billyear,IsOpeningAcc) VALUES(@inv,@account,'2031-01-01',1000,0,'Opening Balance:FP January',@y,1)",
                new { inv = "OB/" + account, account, y });
        return new(account, estateId, r1, r2);
    }

    private static BalanceSnapshot Snap(BalanceRowView r) => new(r.Charges, r.Bf, r.OpeningBalance, r.CBalance, r.Paid);

    private async Task<(TenantApiHost Host, HttpClient Client)> Admin()
    {
        var host = new TenantApiHost(databases);
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client);
    }

    [InternalSqlFact]
    public async Task OpeningChangeUpdatesOnlySelectedYearAndSetsOpeningLineAmountWithAudit()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var s = await Seed();
        var row = (await client.GetFromJsonAsync<BalanceRowView>($"/api/opening-balances/{s.Row2031}"))!;
        Assert.Equal((s.Account, 2031, 600m, 1000m, 1000m, 2031, 2031, 2032), (row.Account, row.Year, row.Paid, row.StatementAmount!.Value, row.Bf, row.StatementYear!.Value, row.FirstYear!.Value, row.LastYear!.Value));

        var response = await client.PutAsJsonAsync($"/api/opening-balances/{s.Row2031}/opening", new OpeningBalanceChange(Snap(row), 2700m, 1250.50m, 350m, "  Migrated arrears corrected  "));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = (await response.Content.ReadFromJsonAsync<BalanceRowView>())!;
        Assert.Equal((2700m, 1250.50m, 350m, 3950.50m, 1250.50m), (after.CBalance, after.Bf, after.Charges, after.OpeningBalance, after.StatementAmount!.Value));

        await using var db = new SqlConnection(databases.TenantA);
        // The other year is untouched (desktop updated every year of the account).
        Assert.Equal((5000m, 5000m, 300m, 3600m), await db.QuerySingleAsync<(decimal, decimal, decimal, decimal)>("SELECT openingbalance,bf,charges,cbalance FROM dbo.balance WHERE idbalance=@Row2032", s));
        // Amount set, paid untouched, no extra line.
        Assert.Equal((1250.50m, 0m, 1), await db.QuerySingleAsync<(decimal, decimal, int)>("SELECT amount,paid,(SELECT COUNT(*) FROM dbo.customer_statement WHERE cust_acc=@Account) FROM dbo.customer_statement WHERE cust_acc=@Account", s));
        var audit = await db.QuerySingleAsync<string>("SELECT Details FROM app.AuditEvents WHERE EntityType=N'Balance' AND EntityId=@Row2031 AND Action=N'OpeningBalanceChanged'", s);
        Assert.Contains("\"reason\":\"Migrated arrears corrected\"", audit);
        Assert.Contains("\"action\":\"updated\"", audit);
    }

    [InternalSqlFact]
    public async Task OpeningLineIsInsertedOnlyForTheFirstYearAndLeftAloneForOtherBillYears()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);

        var none = await Seed(obBillYear: null);
        var later = (await client.GetFromJsonAsync<BalanceRowView>($"/api/opening-balances/{none.Row2032}"))!;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/opening-balances/{none.Row2032}/opening", new OpeningBalanceChange(Snap(later), 100m, 200m, 300m, "Later year fix"))).StatusCode);
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.customer_statement WHERE cust_acc=@Account", none));

        var first = (await client.GetFromJsonAsync<BalanceRowView>($"/api/opening-balances/{none.Row2031}"))!;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/opening-balances/{none.Row2031}/opening", new OpeningBalanceChange(Snap(first), 100m, 750m, 300m, "First year fix"))).StatusCode);
        var line = await db.QuerySingleAsync<(string Invoice, decimal Amount, decimal Paid, string Memo, string Comment, int BillYear, bool Opening)>(
            "SELECT invoice_no,amount,paid,memo,statementcomment,billyear,IsOpeningAcc FROM dbo.customer_statement WHERE cust_acc=@Account", none);
        Assert.Equal(("OB/" + none.Account, 750m, 0m, "OPENINGBAL", "CUSTOMER OPENING BALANCE", 2031, true), line);

        var other = await Seed(obBillYear: 2031);
        var row = (await client.GetFromJsonAsync<BalanceRowView>($"/api/opening-balances/{other.Row2032}"))!;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/opening-balances/{other.Row2032}/opening", new OpeningBalanceChange(Snap(row), 100m, 9m, 300m, "Bill year differs"))).StatusCode);
        Assert.Equal(1000m, await db.QuerySingleAsync<decimal>("SELECT amount FROM dbo.customer_statement WHERE cust_acc=@Account", other));
        Assert.Contains("\"action\":\"unchanged\"", await db.QuerySingleAsync<string>("SELECT Details FROM app.AuditEvents WHERE EntityType=N'Balance' AND EntityId=@Row2032", other));
    }

    [InternalSqlFact]
    public async Task ChargesChangeRecalculatesYearAndUpdatesCustomerOnlyForLatestYear()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var s = await Seed();
        await using var db = new SqlConnection(databases.TenantA);

        // 2031: paid = 600 − bf 1000 = −400 → cbalance = 400 × 12 + 400 = 5200. Not the latest year: customer charge unchanged.
        var old = (await client.GetFromJsonAsync<BalanceRowView>($"/api/opening-balances/{s.Row2031}"))!;
        var r = (await (await client.PutAsJsonAsync($"/api/opening-balances/{s.Row2031}/charges", new BalanceChargesChange(Snap(old), 400m, "Rate corrected"))).Content.ReadFromJsonAsync<BalanceRowView>())!;
        Assert.Equal((400m, 5200m, 300m), (r.Charges, r.CBalance, r.CustomerCharges!.Value));
        Assert.Equal((300m, 3600m), await db.QuerySingleAsync<(decimal, decimal)>("SELECT charges,cbalance FROM dbo.balance WHERE idbalance=@Row2032", s));

        // 2032 (latest): paid = 0 − 5000 → cbalance = 450 × 12 + 5000 = 10400; customer charge follows.
        var latest = (await client.GetFromJsonAsync<BalanceRowView>($"/api/opening-balances/{s.Row2032}"))!;
        r = (await (await client.PutAsJsonAsync($"/api/opening-balances/{s.Row2032}/charges", new BalanceChargesChange(Snap(latest), 450m, "New rate from 2032"))).Content.ReadFromJsonAsync<BalanceRowView>())!;
        Assert.Equal((450m, 10400m, 450m), (r.Charges, r.CBalance, r.CustomerCharges!.Value));
        Assert.Equal(2, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityType=N'Balance' AND Action=N'BalanceChargesChanged' AND EntityId IN (@Row2031,@Row2032)", s));
    }

    [InternalSqlFact]
    public async Task ValidationStaleEditsMissingCustomerAndListFilters()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var s = await Seed();
        var row = (await client.GetFromJsonAsync<BalanceRowView>($"/api/opening-balances/{s.Row2031}"))!;
        var url = $"/api/opening-balances/{s.Row2031}/opening";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, new OpeningBalanceChange(Snap(row), 1m, 1m, 300m, "  "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, new OpeningBalanceChange(Snap(row), null, 1m, 300m, "Valid reason"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, new OpeningBalanceChange(Snap(row), 1m, 1m, 0m, "Valid reason"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, new OpeningBalanceChange(Snap(row), 1m, 1.005m, 300m, "Valid reason"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(url, new OpeningBalanceChange(Snap(row) with { Bf = 999m }, 1m, 1m, 300m, "Valid reason"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"/api/opening-balances/{s.Row2031}/charges", new BalanceChargesChange(Snap(row) with { Paid = 1m }, 300m, "Valid reason"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/opening-balances/2147483000/opening", new OpeningBalanceChange(Snap(row), 1m, 1m, 300m, "Valid reason"))).StatusCode);

        var orphan = await Seed(customer: false);
        var o = (await client.GetFromJsonAsync<BalanceRowView>($"/api/opening-balances/{orphan.Row2031}"))!;
        Assert.Null(o.Name);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/opening-balances/{orphan.Row2031}/charges", new BalanceChargesChange(Snap(o), 300m, "Valid reason"))).StatusCode);

        Assert.Contains(2032, (await client.GetFromJsonAsync<int[]>("/api/opening-balances/years"))!);
        var page = (await client.GetFromJsonAsync<BalancePage>($"/api/opening-balances?year=2031&search={s.Account}"))!;
        Assert.Equal(1, page.Total); Assert.Equal(s.Row2031, page.Items[0].Id);
        Assert.Equal(1, (await client.GetFromJsonAsync<BalancePage>($"/api/opening-balances?year=2032&estateId={s.EstateId}"))!.Total);
        Assert.Equal(0, (await client.GetFromJsonAsync<BalancePage>($"/api/opening-balances?year=2030&search={s.Account}"))!.Total);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/opening-balances")).StatusCode);
    }

    [InternalSqlFact]
    public async Task OrdinaryUsersNeedReadAndWriteGrantsAndRuntimeRoleCanOnlyCorrectAmount()
    {
        await using var host = new TenantApiHost(databases);
        var user = await host.Seed(IsolatedTenantDatabases.NoPermissionRole);
        using var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        var s = await Seed();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/opening-balances?year=2031")).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'opening-balances.read')", user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/opening-balances?year=2031")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/opening-balances/estate-options")).StatusCode);
        var row = (await client.GetFromJsonAsync<BalanceRowView>($"/api/opening-balances/{s.Row2031}"))!;
        var change = new BalanceChargesChange(Snap(row), 310m, "Granted user change");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync($"/api/opening-balances/{s.Row2031}/charges", change)).StatusCode);
        // Migration 006 widened the permission CHECK.
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'opening-balances.write')", user);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'opening-balances.delete')", user))).Number);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/opening-balances/{s.Row2031}/charges", change)).StatusCode);

        await db.OpenAsync();
        await db.ExecuteAsync("IF DATABASE_PRINCIPAL_ID(N'CristoreBalanceProbe') IS NULL BEGIN CREATE USER CristoreBalanceProbe WITHOUT LOGIN; ALTER ROLE app_runtime ADD MEMBER CristoreBalanceProbe; END");
        await db.ExecuteAsync("EXECUTE AS USER=N'CristoreBalanceProbe'");
        try
        {
            await db.ExecuteAsync("UPDATE dbo.customer_statement SET amount=amount WHERE 1=0");
            foreach (var sql in new[] { "UPDATE dbo.customer_statement SET paid=paid WHERE 1=0", "UPDATE dbo.customer_statement SET memo=memo WHERE 1=0",
                         "DELETE dbo.customer_statement WHERE 1=0", "DELETE dbo.balance WHERE 1=0" })
                Assert.Contains((await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(sql))).Number, new[] { 229, 230 }); // object / column permission denied
        }
        finally { await db.ExecuteAsync("REVERT"); }
    }
}
