using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// Owner, 21 December 2026: a regular payment is received FOR a chosen open month (lump sum, never split); the Month by month grid judges
// a month by the running balance, sorts by estate, house and name, and lets a billing.edit user set a month directly (auditable);
// payments and edits have their own entries list with the mode of payment.
[Collection("Internal tenant SQL")]
public sealed class BillingMonthTests(IsolatedTenantDatabases databases)
{
    private static readonly DateTime August29 = new(2026, 8, 29);

    private async Task<(string Account, Dictionary<int, int> Rows)> Customer(decimal charges, decimal bf, params int[] years)
    {
        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, charges);
        var rows = new Dictionary<int, int>();
        foreach (var y in years) rows[y] = await M13.Row(databases.TenantA, account, y, charges, bf, received: 0);
        return (account, rows);
    }

    private static Task<HttpResponseMessage> Edit(HttpClient client, int rowId, int month, decimal expected, decimal amount, string? reason = "Desk correction", string mode = "Cash") =>
        client.PostAsJsonAsync($"/api/billing/monthly/{rowId}/months/{month}", new RegularMonthEditInput(expected, amount, August29, mode, null, null, reason));

    private static async Task Refused(HttpResponseMessage r, string text, HttpStatusCode status = HttpStatusCode.BadRequest)
    {
        Assert.Equal(status, r.StatusCode);
        Assert.Contains(text, await r.Content.ReadAsStringAsync());
    }

    [InternalSqlFact]
    public async Task BillingReadersGetTheCompanyPrintHeader()
    {
        string expected;
        await using (var db = new SqlConnection(databases.TenantA))
            expected = await db.ExecuteScalarAsync<string?>("SELECT TOP (1) name FROM dbo.company_details ORDER BY idcompany") ?? "";
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;
        var header = await M12.Read<PrintHeader>(await client.GetAsync("/api/billing/print-header"));
        Assert.Equal(expected, header.Name);

        var (host2, other) = await M12.SignIn(databases, "customers.read"); await using var _h2 = host2; using var _c2 = other;
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/billing/print-header")).StatusCode);
    }

    [InternalSqlFact]
    public async Task PaymentIsFiledUnderTheChosenMonthOfAnyGeneratedYear()
    {
        var (account, _) = await Customer(500, 1000, 2025, 2026);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;

        var paid = await M12.Read<RegularPaymentView>(await RegularPaymentTests.Pay(client, account, 1500, August29, month: 12, year: 2025), HttpStatusCode.Created);
        Assert.Equal((2025, 12, August29), (paid.Year, paid.Month, paid.Date));

        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal((1500m, 0m), await db.QuerySingleAsync<(decimal, decimal)>(
            "SELECT (SELECT december FROM dbo.balance WHERE account=@account AND [year]=2025), (SELECT august FROM dbo.balance WHERE account=@account AND [year]=2026)", new { account }));
        Assert.Equal("december/2025", await db.QuerySingleAsync<string>("SELECT paidmonth FROM dbo.paidtoday WHERE customer=@account", new { account }));
        Assert.Equal(("december/2025", 2025), await db.QuerySingleAsync<(string, int)>(
            "SELECT invoice_no, billyear FROM dbo.customer_statement WHERE cust_acc=@account AND statementcomment='Payment'", new { account }));
        Assert.Equal(12, await db.QuerySingleAsync<int>("SELECT paidmonth FROM dbo.regular_payment WHERE id=@Id", new { paid.Id }));
        Assert.Equal(-500m, await db.QuerySingleAsync<decimal>("SELECT bf FROM dbo.balance WHERE account=@account AND [year]=2026", new { account }));

        await M12.Read<RegularPaymentView>(await client.PostAsJsonAsync($"/api/billing/payments/{paid.Id}/reverse", new RegularPaymentReverseInput("Wrong month")));
        Assert.Equal(0m, await db.QuerySingleAsync<decimal>("SELECT december FROM dbo.balance WHERE account=@account AND [year]=2025", new { account }));
        Assert.All(await db.QueryAsync<string>("SELECT paidmonth FROM dbo.paidtoday WHERE customer=@account", new { account }), m => Assert.Equal("december/2025", m));
    }

    [InternalSqlFact]
    public async Task TheMonthMustBeAnOpenBilledMonth()
    {
        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 500);
        await M13.Row(databases.TenantA, account, 2026, 500, bf: 0, received: 0, startingMonth: 3, month: 3);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;

        await Refused(await client.PostAsJsonAsync("/api/billing/payments", new RegularPaymentInput(account, August29, 500, "Cash", null, null, null)), "Choose the month being paid for.");
        await Refused(await RegularPaymentTests.Pay(client, account, 500, August29, "Cash", month: 13), "Choose the month being paid for.");
        await Refused(await RegularPaymentTests.Pay(client, account, 500, August29, "Cash", month: 2), "February 2026 is before this customer's first billed month (March).");
        await Refused(await RegularPaymentTests.Pay(client, account, 500, August29, "Cash", month: 1, year: 2027), "Generate 2027 billing first.");
        Assert.Equal(HttpStatusCode.Created, (await RegularPaymentTests.Pay(client, account, 500, August29, "Cash", month: 11)).StatusCode); // paying ahead is allowed
    }

    [InternalSqlFact]
    public async Task OpenMonthsListOnlyBilledMonthsWithNothingPaid()
    {
        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 500);
        await M13.Row(databases.TenantA, account, 2025, 500, bf: 0, received: 500, startingMonth: 1, month: 1);
        await M13.Row(databases.TenantA, account, 2026, 500, bf: 0, received: 900, startingMonth: 4, month: 5);
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("UPDATE dbo.balance SET february=500,march=500,april=500,may=500,june=500,july=500,august=500,september=500,october=500,november=500 WHERE account=@account AND [year]=2025", new { account });
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;

        var years = await M12.Read<List<RegularOpenMonths>>(await client.GetAsync($"/api/billing/customers/{account}/months"));
        Assert.Equal([2025, 2026], years.Select(y => y.Year));
        Assert.Equal([12], years[0].Open);
        Assert.Equal([4, 6, 7, 8, 9, 10, 11, 12], years[1].Open);
        Assert.Equal((4, 500m, 900m), (years[1].StartingMonth, years[1].Charges, years[1].Months[4]));
        Assert.Empty(await M12.Read<List<RegularOpenMonths>>(await client.GetAsync("/api/billing/customers/NOSUCHACCOUNT/months")));
    }

    [InternalSqlFact]
    public async Task EditSetsTheMonthAndKeepsTheDifferenceAsIncome()
    {
        var (account, rows) = await Customer(500, 1000, 2026, 2027);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var cash = (await M12.Read<List<MoneyAccountView>>(await client.GetAsync("/api/money-accounts"))).Single(a => a.Kind == "Cash").Balance;

        var rise = await M12.Read<RegularMonthEditView>(await Edit(client, rows[2026], 3, 0, 800, "Paid at the desk"), HttpStatusCode.Created);
        Assert.StartsWith("EDT-", rise.Number);
        Assert.Equal((2026, 3, 0m, 800m, "Cash", "Paid at the desk"), (rise.Year, rise.Month, rise.Before, rise.After, rise.Mode, rise.Reason));
        var drop = await M12.Read<RegularMonthEditView>(await Edit(client, rows[2026], 3, 800, 300, "Typed 800 for 300"), HttpStatusCode.Created);

        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(300m, await db.QuerySingleAsync<decimal>("SELECT march FROM dbo.balance WHERE idbalance=@id", new { id = rows[2026] }));
        Assert.Equal(1000m - 300m, await db.QuerySingleAsync<decimal>("SELECT bf FROM dbo.balance WHERE idbalance=@id", new { id = rows[2027] }));
        Assert.Equal((2, 300m), await db.QuerySingleAsync<(int, decimal)>("SELECT COUNT(*), SUM(amount) FROM dbo.paidtoday WHERE customer=@account AND paidmonth='march/2026'", new { account }));
        Assert.Equal(300m, await db.QuerySingleAsync<decimal>("SELECT SUM(paid) FROM dbo.customer_statement WHERE cust_acc=@account AND invoice_no='march/2026'", new { account }));
        Assert.Equal(300m, await db.QuerySingleAsync<decimal>("SELECT SUM(amount) FROM dbo.money_movement WHERE sourcekind='CustomerPaymentEdit' AND sourceid IN @ids", new { ids = new[] { rise.Id, drop.Id } }));
        Assert.Equal(cash + 300, (await M12.Read<List<MoneyAccountView>>(await client.GetAsync("/api/money-accounts"))).Single(a => a.Kind == "Cash").Balance);
        Assert.Equal(2, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE Action='RegularMonthEdited' AND EntityId IN @ids", new { ids = new[] { rise.Id, drop.Id } }));

        var history = await M12.Read<RegularMonthEditView>(await client.GetAsync($"/api/billing/edits/{drop.Id}"));
        Assert.Contains(history.Effects, e => e is { Table: "balance", Column: "march", Before: 800m, After: 300m });
        Assert.Contains(history.Effects, e => e is { Table: "money_movement", Column: "(new row)", After: -500m });
        Assert.Contains(history.Effects, e => e is { Table: "balance", Column: "bf", Before: 200m, After: 700m });
    }

    [InternalSqlFact]
    public async Task EditsAreCheckedAndNeedBillingEdit()
    {
        var (account, rows) = await Customer(500, 0, 2026);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        await M12.Read<RegularMonthEditView>(await Edit(client, rows[2026], 5, 0, 500), HttpStatusCode.Created);
        await Refused(await Edit(client, rows[2026], 5, 0, 700), "changed since you opened it", HttpStatusCode.Conflict);
        await Refused(await Edit(client, rows[2026], 5, 500, 500), "already 500");
        await Refused(await Edit(client, rows[2026], 5, 500, 300, " "), "Give a reason");
        await Refused(await Edit(client, rows[2026], 5, 500, -1), "cannot be below zero");
        await Refused(await Edit(client, rows[2026], 13, 0, 100), "Choose a month from January to December.");
        Assert.Equal(HttpStatusCode.NotFound, (await Edit(client, 990000 + Random.Shared.Next(1, 9999), 5, 0, 100)).StatusCode);

        var (host2, payer) = await M12.SignIn(databases, "billing.read", "billing.payments"); await using var _h2 = host2; using var _p = payer;
        Assert.Equal(HttpStatusCode.Forbidden, (await Edit(payer, rows[2026], 6, 0, 100)).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(500m, await db.QuerySingleAsync<decimal>("SELECT may + june FROM dbo.balance WHERE account=@account", new { account }));
    }

    [InternalSqlFact]
    public async Task APaymentWhoseMonthWasEditedLaterCannotBeReversed()
    {
        var (account, rows) = await Customer(500, 0, 2026);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var paid = await M12.Read<RegularPaymentView>(await RegularPaymentTests.Pay(client, account, 500, August29, "Cash", month: 3), HttpStatusCode.Created);
        await M12.Read<RegularMonthEditView>(await Edit(client, rows[2026], 3, 500, 200), HttpStatusCode.Created);
        await Refused(await client.PostAsJsonAsync($"/api/billing/payments/{paid.Id}/reverse", new RegularPaymentReverseInput("Oops")), "was edited after this payment");
    }

    [InternalSqlFact]
    public async Task EntriesListPaymentsAndEditsWithTheirMode()
    {
        var (account, rows) = await Customer(500, 0, 2026);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        await M12.Read<RegularPaymentView>(await RegularPaymentTests.Pay(client, account, 300, August29, "Cash", month: 1), HttpStatusCode.Created);
        var mpesa = await M12.Read<RegularPaymentView>(await RegularPaymentTests.Pay(client, account, 400, August29, month: 2), HttpStatusCode.Created);
        var reversed = await M12.Read<RegularPaymentView>(await RegularPaymentTests.Pay(client, account, 999, August29, "Cash", month: 4), HttpStatusCode.Created);
        await M12.Read<RegularPaymentView>(await client.PostAsJsonAsync($"/api/billing/payments/{reversed.Id}/reverse", new RegularPaymentReverseInput("Duplicate")));
        var edit = await M12.Read<RegularMonthEditView>(await Edit(client, rows[2026], 3, 0, 250), HttpStatusCode.Created);

        var page = await M12.Read<PaymentEntryPage>(await client.GetAsync($"/api/billing/entries?search={account}"));
        Assert.Equal(4, page.Total);
        Assert.Contains(page.Items, e => e is { Kind: "Payment", Month: 2, Year: 2026, Amount: 400m, Mode: "M-Pesa", Reversed: false } && e.Id == mpesa.Id && e.Reference == mpesa.Reference);
        Assert.Contains(page.Items, e => e is { Kind: "Edit", Month: 3, Amount: 250m, Before: 0m, After: 250m, Mode: "Cash", Note: "Desk correction" } && e.Id == edit.Id);
        Assert.Contains(page.Items, e => e is { Kind: "Payment", Month: 4, Reversed: true });
        Assert.Equal(950m, page.TotalAmount);
        Assert.Equal([("Cash", 2, 550m), ("M-Pesa", 1, 400m)], page.ByMode.OrderBy(m => m.Mode).Select(m => (m.Mode, m.Count, m.Amount)));

        Assert.Equal(mpesa.Id, Assert.Single((await M12.Read<PaymentEntryPage>(await client.GetAsync($"/api/billing/entries?search={account}&mode=M-Pesa"))).Items).Id);
        Assert.Equal(edit.Id, Assert.Single((await M12.Read<PaymentEntryPage>(await client.GetAsync($"/api/billing/entries?search={account}&kind=Edit"))).Items).Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/billing/entries?mode=Cheque")).StatusCode);
    }

    [InternalSqlFact]
    public async Task OneCustomersHistoryListsTheirPaymentsAndMonthChangesOnly()
    {
        var (first, rows) = await Customer(500, 0, 2026);
        var (second, _) = await Customer(500, 0, 2026);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var paid = await M12.Read<RegularPaymentView>(await RegularPaymentTests.Pay(client, first, 400, August29, month: 2), HttpStatusCode.Created);
        var edit = await M12.Read<RegularMonthEditView>(await Edit(client, rows[2026], 3, 0, 250, "Paid"), HttpStatusCode.Created);
        await M12.Read<RegularPaymentView>(await RegularPaymentTests.Pay(client, second, 300, August29, "Cash", month: 1), HttpStatusCode.Created);

        var history = await M12.Read<PaymentEntryPage>(await client.GetAsync($"/api/billing/entries?account={first}&take=100"));
        Assert.Equal(2, history.Total);
        Assert.Equal(650m, history.TotalAmount);
        Assert.Equal([("Edit", edit.Id), ("Payment", paid.Id)], history.Items.Select(e => (e.Kind, e.Id)).OrderBy(e => e.Kind));
        Assert.All(history.Items, e => Assert.Equal(first, e.Account));
    }

    [InternalSqlFact]
    public async Task MonthlyJudgesMonthsByTheRunningBalanceAndSortsByEstateHouseName()
    {
        const int y = 2025;
        var estate = await M13.Estate(databases.TenantA);
        var lump = await M13.Customer(databases.TenantA, estate, 300);   // pays 900 in May for May-July
        var year = await M13.Customer(databases.TenantA, estate, 300, period: 12); // pays the whole year in January
        var skip = await M13.Customer(databases.TenantA, estate, 300);   // skips June, pays 100 in July
        var blank = await M13.Customer(databases.TenantA, estate, 300);  // no house number, paid up
        await M13.Row(databases.TenantA, lump, y, 300, bf: 0, received: 300);
        await M13.Row(databases.TenantA, year, y, 300, bf: 0, received: 3600);
        await M13.Row(databases.TenantA, skip, y, 300, bf: 0, received: 300);
        await M13.Row(databases.TenantA, blank, y, 300, bf: 0, received: 3600);
        await using (var db = new SqlConnection(databases.TenantA))
        {
            await db.ExecuteAsync("UPDATE dbo.balance SET february=300,march=300,april=300,may=900,august=300,september=300,october=300,november=300,december=300 WHERE account=@lump AND [year]=@y", new { lump, y });
            await db.ExecuteAsync("UPDATE dbo.balance SET february=300,march=300,april=300,may=300,july=100,august=300,september=300,october=300,november=300,december=300 WHERE account=@skip AND [year]=@y", new { skip, y });
            await db.ExecuteAsync("UPDATE dbo.customer SET gate_house_no=CASE account WHEN @lump THEN 'B10' WHEN @year THEN 'B2' WHEN @skip THEN 'A5' ELSE '' END WHERE account IN (@lump,@year,@skip,@blank)", new { lump, year, skip, blank });
        }
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;

        var page = await M12.Read<BillingMonthlyPage>(await client.GetAsync($"/api/billing/monthly?year={y}&estateId={estate}&take=50"));
        Assert.Equal([skip, year, lump, blank], page.Items.Select(r => r.Account));
        var rows = page.Items.ToDictionary(r => r.Account);
        Assert.Equal((0, 0, 0m), (rows[lump].Gaps, rows[lump].Short, rows[lump].Balance));
        Assert.Equal(["paid", "paid", "paid", "paid", "paid", "covered", "covered", "paid", "paid", "paid", "paid", "paid"], rows[lump].States);
        Assert.Equal((0, 0m), (rows[year].Gaps, rows[year].Balance));
        Assert.Equal("paid", rows[year].States[0]);
        Assert.All(rows[year].States.Skip(1), s => Assert.Equal("covered", s));
        Assert.Equal((1, 1, 500m), (rows[skip].Gaps, rows[skip].Short, rows[skip].Balance));
        Assert.Equal(("skipped", "short", "paid"), (rows[skip].States[5], rows[skip].States[6], rows[skip].States[7]));
        Assert.Equal(1, page.CustomersWithGaps);
        Assert.Equal(12, rows[year].PaymentPeriod);

        Assert.Equal([skip], (await M12.Read<BillingMonthlyPage>(await client.GetAsync($"/api/billing/monthly?year={y}&estateId={estate}&balance=owing"))).Items.Select(r => r.Account));
        Assert.Equal(3, (await M12.Read<BillingMonthlyPage>(await client.GetAsync($"/api/billing/monthly?year={y}&estateId={estate}&balance=clear"))).Total);
        Assert.Equal([year], (await M12.Read<BillingMonthlyPage>(await client.GetAsync($"/api/billing/monthly?year={y}&estateId={estate}&period=12"))).Items.Select(r => r.Account));
        Assert.Equal(4, (await M12.Read<BillingMonthlyPage>(await client.GetAsync($"/api/billing/monthly?year={y}&estateId={estate}&take=1&all=true"))).Items.Count);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/billing/monthly?year={y}&balance=some")).StatusCode);
    }
}
