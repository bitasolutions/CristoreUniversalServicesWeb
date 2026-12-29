using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M13 regular-customer payments: one writer posts the desktop rows (paidtoday, statement Payment line, month column) and the income movement,
// recording every value it touched; a reversal writes the opposite entries.
[Collection("Internal tenant SQL")]
public sealed class RegularPaymentTests(IsolatedTenantDatabases databases)
{
    private static readonly DateTime August29 = new(2026, 8, 29);
    internal static string Code() => "QX" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private async Task<string> CustomerWithRows(params int[] years)
    {
        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 500);
        foreach (var y in years) await M13.Row(databases.TenantA, account, y, 500, bf: 1000, received: 0);
        return account;
    }

    private static async Task<decimal> Balance(HttpClient client, string kind) =>
        (await M12.Read<List<MoneyAccountView>>(await client.GetAsync("/api/money-accounts"))).Single(a => a.Kind == kind).Balance;

    internal static Task<HttpResponseMessage> Pay(HttpClient client, string account, decimal amount, DateTime date, string mode = "M-Pesa", string? reference = null, int? month = null, int? year = null) =>
        client.PostAsJsonAsync("/api/billing/payments", new RegularPaymentInput(account, date, amount, mode, null, reference ?? (mode == "Cash" ? null : Code()), null, year ?? date.Year, month ?? date.Month));

    [InternalSqlFact]
    public async Task PaymentWritesDesktopRowsAndIncome()
    {
        var account = await CustomerWithRows(2026);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var mobileBefore = await Balance(client, "MobileMoney");
        var code = Code();

        var paid = await M12.Read<RegularPaymentView>(await Pay(client, account, 1500, August29, reference: code.ToLowerInvariant()), HttpStatusCode.Created);
        Assert.Equal((2026, 1500m, "M-Pesa", "Mobile money", code), (paid.Year, paid.Amount, paid.Mode, paid.AccountName, paid.Reference));
        Assert.StartsWith("RCT-", paid.Number);

        await using var db = new SqlConnection(databases.TenantA);
        var today = await db.QuerySingleAsync<(DateTime Date, decimal Amount, string PaymentId, string Mode, string Customer, string Month, string Tx)>(
            "SELECT [date], amount, payment_id, paidmode, customer, paidmonth, transactionno FROM dbo.paidtoday WHERE customer=@account", new { account });
        Assert.Equal((August29, 1500m, paid.Number, "Mpesa", account, "august/2026", code), today);
        var line = await db.QuerySingleAsync<(string No, decimal Amount, decimal Paid, string Memo, string Comment, int BillYear)>(
            "SELECT invoice_no, amount, paid, memo, statementcomment, billyear FROM dbo.customer_statement WHERE cust_acc=@account AND statementcomment='Payment'", new { account });
        Assert.Equal(("august/2026", 0m, 1500m, code, "Payment", 2026), line);
        Assert.Equal(1500m, await db.QuerySingleAsync<decimal>("SELECT august FROM dbo.balance WHERE account=@account AND [year]=2026", new { account }));
        Assert.Equal(mobileBefore + 1500, await Balance(client, "MobileMoney"));
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.money_movement WHERE sourcekind='CustomerPayment' AND sourceid=@Id AND amount=1500", new { paid.Id }));

        var view = await M12.Read<RegularPaymentView>(await client.GetAsync($"/api/billing/payments/{paid.Id}"));
        Assert.Contains(view.Effects, e => e is { Table: "paidtoday", Column: "(new row)", Before: null, After: 1500m });
        Assert.Contains(view.Effects, e => e is { Table: "customer_statement", Column: "(new row)", After: 1500m });
        Assert.Contains(view.Effects, e => e is { Table: "balance", Column: "august", Before: 0m, After: 1500m });
        Assert.Contains(view.Effects, e => e is { Table: "money_movement", Column: "(new row)", After: 1500m });
        Assert.All(view.Effects, e => Assert.False(e.Reversal));
        Assert.Contains((await M12.Read<RegularPaymentPage>(await client.GetAsync($"/api/billing/payments?search={account}"))).Items, p => p.Id == paid.Id);
    }

    [InternalSqlFact]
    public async Task AMonthThatAlreadyHasAPaymentIsNotOfferedAgain()
    {
        var account = await CustomerWithRows(2026);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        await M12.Read<RegularPaymentView>(await Pay(client, account, 1500, August29), HttpStatusCode.Created);
        var again = await Pay(client, account, 500, August29.AddDays(-3), "Cash");
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("August 2026 already has a payment", await again.Content.ReadAsStringAsync());
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(1500m, await db.QuerySingleAsync<decimal>("SELECT august FROM dbo.balance WHERE account=@account AND [year]=2026", new { account }));
    }

    [InternalSqlFact]
    public async Task OnceLaterYearsAreGeneratedOnlyTheLatestYearTakesPayments()
    {
        // Owner 29 Dec 2026 (supersedes "a current-year payment adjusts every generated later year"): the latest list takes the payment.
        var account = await CustomerWithRows(2026, 2027, 2028);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        foreach (var year in new[] { 2026, 2027 })
        {
            var refused = await Pay(client, account, 300, August29, month: 12, year: year);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("only be for 2028", await refused.Content.ReadAsStringAsync());
        }
        var paid = await M12.Read<RegularPaymentView>(await Pay(client, account, 300, August29, month: 12, year: 2028), HttpStatusCode.Created);
        Assert.Equal((2028, 12), (paid.Year, paid.Month));
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal([0m, 0m, 300m], (await db.QueryAsync<decimal>("SELECT december FROM dbo.balance WHERE account=@account ORDER BY [year]", new { account })).ToList());
        Assert.All(await db.QueryAsync<decimal>("SELECT bf FROM dbo.balance WHERE account=@account", new { account }), bf => Assert.Equal(1000m, bf));
    }

    [InternalSqlFact]
    public async Task PaymentsAreRefusedWithoutWriting()
    {
        var account = await CustomerWithRows(2026);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var taken = Code();
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("INSERT dbo.paidtoday([date],amount,payment_id,username,paidmode,customer,paidmonth,transactionno) VALUES('2026-08-01',10,'','desk','Mpesa','OTHER','august/2026',@taken)", new { taken });
        const string counts = """
            SELECT (SELECT COUNT(*) FROM dbo.paidtoday), (SELECT COUNT(*) FROM dbo.customer_statement), (SELECT COUNT(*) FROM dbo.money_movement), (SELECT COUNT(*) FROM dbo.regular_payment)
            """;
        var before = await db.QuerySingleAsync<(int, int, int, int)>(counts);

        async Task Refused(HttpResponseMessage r, string text)
        {
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains(text, await r.Content.ReadAsStringAsync());
        }
        await Refused(await Pay(client, account, 500, new DateTime(2025, 6, 1)), "current year");
        var noCurrentYear = await CustomerWithRows(2025);
        await Refused(await Pay(client, noCurrentYear, 500, August29), "Generate 2026 billing first.");
        await Refused(await Pay(client, account, 500.5m, August29), "whole shillings");
        await Refused(await Pay(client, account, 500, DateTime.Today.AddDays(1)), "future");
        await Refused(await Pay(client, account, 500, August29, "Cheque"), "Choose Cash, M-Pesa or Bank transfer.");
        await Refused(await Pay(client, account, 500, August29, reference: taken), "already recorded");
        await Refused(await Pay(client, "NOSUCHACCOUNT", 500, August29), "Choose a customer.");
        Assert.Equal(before, await db.QuerySingleAsync<(int, int, int, int)>(counts));
    }

    [InternalSqlFact]
    public async Task InactiveOrCreditCustomerWithARowCanStillPay()
    {
        var inactive = await CustomerWithRows(2026);
        var credit = await CustomerWithRows(2026);
        await using (var db = new SqlConnection(databases.TenantA))
        {
            await db.ExecuteAsync("UPDATE dbo.customer SET status='Inactive' WHERE account=@inactive", new { inactive });
            await db.ExecuteAsync("UPDATE dbo.customer SET category='Credit' WHERE account=@credit", new { credit });
        }
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.Created, (await Pay(client, inactive, 100, August29)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Pay(client, credit, 100, August29)).StatusCode);
        var found = await M12.Read<List<RegularCustomerView>>(await client.GetAsync($"/api/billing/customers?search={inactive}"));
        Assert.Equal(("Inactive", 2026), (Assert.Single(found).Status, found[0].Year));
    }

    [InternalSqlFact]
    public async Task PaymentsNeedBillingPaymentsAndAreTenantIsolated()
    {
        var account = await CustomerWithRows(2026);
        var (host, client) = await M12.SignIn(databases, "billing.read"); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.Forbidden, (await Pay(client, account, 100, August29)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/billing/payments")).StatusCode);
        var otherId = 900000 + Random.Shared.Next(1, 99999);
        await using (var b = new SqlConnection(databases.TenantB))
            await b.ExecuteAsync("""
                SET IDENTITY_INSERT dbo.regular_payment ON;
                INSERT dbo.regular_payment(id,number,account,[date],[year],amount,mode,accountid,username,recordedutc)
                SELECT @otherId,@n,'X','2026-01-01',2026,1,'Cash',MIN(id),'t',SYSUTCDATETIME() FROM dbo.money_account;
                SET IDENTITY_INSERT dbo.regular_payment OFF;
                """, new { otherId, n = "RCT-B" + Random.Shared.Next(10000, 99999) });
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/billing/payments/{otherId}")).StatusCode);
    }

    private static Task<HttpResponseMessage> Reverse(HttpClient client, int id, string? reason) =>
        client.PostAsJsonAsync($"/api/billing/payments/{id}/reverse", new RegularPaymentReverseInput(reason));

    [InternalSqlFact]
    public async Task ReversalRestoresEveryTouchedValue()
    {
        var account = await CustomerWithRows(2026);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var mobileBefore = await Balance(client, "MobileMoney");
        var paid = await M12.Read<RegularPaymentView>(await Pay(client, account, 300, August29, month: 12), HttpStatusCode.Created);
        // Later years generated after the payment carry it (1000 - 300); reversing must give it back to them.
        foreach (var y in new[] { 2027, 2028 }) await M13.Row(databases.TenantA, account, y, 500, bf: 700, received: 0);
        var reversed = await M12.Read<RegularPaymentView>(await Reverse(client, paid.Id, "Wrong customer"));
        Assert.Equal((true, "Wrong customer"), (reversed.Reversed, reversed.ReverseReason));
        Assert.Contains(reversed.Effects, e => e is { Reversal: true, Table: "balance", Column: "december", Before: 300m, After: 0m });
        Assert.Equal(6, reversed.Effects.Count(e => e.Reversal && e.Table == "balance" && e is { Before: 700m, After: 1000m }));

        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0m, await db.QuerySingleAsync<decimal>("SELECT december FROM dbo.balance WHERE account=@account AND [year]=2026", new { account }));
        Assert.All(await db.QueryAsync<decimal>("SELECT bf + openingbalance + cbalance FROM dbo.balance WHERE account=@account AND [year]>2026", new { account }), v => Assert.Equal(3000m, v));
        Assert.Equal(mobileBefore, await Balance(client, "MobileMoney"));
        Assert.Equal((2, 0m), await db.QuerySingleAsync<(int, decimal)>("SELECT COUNT(*), SUM(amount) FROM dbo.paidtoday WHERE customer=@account", new { account }));
        Assert.Equal((2, 0m), await db.QuerySingleAsync<(int, decimal)>("SELECT COUNT(*), SUM(paid) FROM dbo.customer_statement WHERE cust_acc=@account AND statementcomment='Payment'", new { account }));
        Assert.Equal(0m, await db.QuerySingleAsync<decimal>("SELECT SUM(amount) FROM dbo.money_movement WHERE sourcekind='CustomerPayment' AND sourceid=@Id", new { paid.Id }));
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE Action='RegularPaymentReversed' AND EntityId=@Id", new { paid.Id }));
    }

    [InternalSqlFact]
    public async Task ReversalRules()
    {
        var account = await CustomerWithRows(2026);
        var code = Code();
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var paid = await M12.Read<RegularPaymentView>(await Pay(client, account, 400, August29, reference: code), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reverse(client, paid.Id, " ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Pay(client, account, 400, August29, reference: code)).StatusCode);
        await M12.Read<RegularPaymentView>(await Reverse(client, paid.Id, "Duplicate entry"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Reverse(client, paid.Id, "Again")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Pay(client, account, 400, August29, reference: code)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Reverse(client, 990000 + Random.Shared.Next(1, 9999), "x")).StatusCode);

        var (host2, payer) = await M12.SignIn(databases, "billing.read", "billing.payments"); await using var _h2 = host2; using var _p = payer;
        var other = await M12.Read<RegularPaymentView>(await Pay(payer, account, 100, August29, month: 9), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Forbidden, (await Reverse(payer, other.Id, "No right")).StatusCode);
    }


    [InternalSqlFact]
    public async Task ReversalAlsoCorrectsAYearGeneratedAfterThePayment()
    {
        var account = await CustomerWithRows(2026);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var paid = await M12.Read<RegularPaymentView>(await Pay(client, account, 300, new DateTime(2026, 11, 10)), HttpStatusCode.Created);
        await M12.Read<BillingRunView>(await client.PostAsJsonAsync("/api/billing/runs", new BillingRunInput(2027)), HttpStatusCode.Created);
        await using var db = new SqlConnection(databases.TenantA);
        const string bf = "SELECT bf FROM dbo.balance WHERE account=@account AND [year]=2027";
        Assert.Equal(12 * 500m + 1000m - 300m, await db.QuerySingleAsync<decimal>(bf, new { account }));
        var reversed = await M12.Read<RegularPaymentView>(await Reverse(client, paid.Id, "Wrong customer"));
        Assert.Equal(12 * 500m + 1000m, await db.QuerySingleAsync<decimal>(bf, new { account }));
        Assert.Equal(3, reversed.Effects.Count(e => e.Reversal && e.Table == "balance" && e.Column is "bf" or "openingbalance" or "cbalance"));
    }

    [InternalSqlFact]
    public async Task BillingPayerCanListBankAccountsButNeedsPaymentsToReverse()
    {
        var account = await CustomerWithRows(2026);
        var (host, payer) = await M12.SignIn(databases, "billing.read", "billing.payments"); await using var _h = host; using var _p = payer;
        Assert.Equal(HttpStatusCode.OK, (await payer.GetAsync("/api/money-accounts")).StatusCode);
        var paid = await M12.Read<RegularPaymentView>(await Pay(payer, account, 100, August29), HttpStatusCode.Created);
        var (host2, reverser) = await M12.SignIn(databases, "billing.read", "billing.reverse"); await using var _h2 = host2; using var _r = reverser;
        Assert.Equal(HttpStatusCode.Forbidden, (await Reverse(reverser, paid.Id, "Not allowed")).StatusCode);
    }
}
