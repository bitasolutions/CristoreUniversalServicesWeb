using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

[Collection("Internal tenant SQL")]
public sealed class MpesaMatchingTests(IsolatedTenantDatabases databases)
{
    private sealed record Receipt(int Id, string Code, decimal Amount, int MatchRevision = 0);

    private async Task<(string Account, Receipt Receipt)> Seed(decimal amount = 900, int status = 0)
    {
        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 300);
        await M13.Row(databases.TenantA, account, 2026, 300, 1000, 0);
        await M13.Row(databases.TenantA, account, 2027, 300, 1000, 0);
        var code = "M" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        await using var db = new SqlConnection(databases.TenantA);
        var id = await db.QuerySingleAsync<int>("""
            INSERT dbo.mpesa_details(transaction_number,customer_name,entry_date,amount,status,tel)
            OUTPUT inserted.idvouchermpesa
            SELECT @code,name,@date,@amount,@status,contact1 FROM dbo.customer WHERE account=@account
            """, new { code, date = new DateTime(2026, 8, 29), amount, status, account });
        return (account, new(id, code, amount));
    }

    private static Task<HttpResponseMessage> Match(HttpClient client, Receipt receipt, string account, int month = 8, decimal? expectedAmount = null) =>
        client.PostAsJsonAsync($"/api/mpesa/payments/{receipt.Id}/match", new {
            account, year = 2026, month, date = "2026-08-29", expectedTransactionNumber = receipt.Code, expectedAmount = expectedAmount ?? receipt.Amount, expectedMatchRevision = receipt.MatchRevision
        });

    [InternalSqlFact]
    public async Task MatchingPostsTheAuthoritativeReceiptAndAllBillingEffectsExactlyOnce()
    {
        var (account, receipt) = await Seed();
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var payment = await M12.Read<RegularPaymentView>(await Match(client, receipt, account), HttpStatusCode.Created);
        Assert.Equal((account, 900m, "M-Pesa", receipt.Code, 2026, 8), (payment.Account, payment.Amount, payment.Mode, payment.Reference, payment.Year, payment.Month));
        Assert.Contains(payment.Effects, e => e is { Table: "money_movement", After: 900m });
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal((900m, 100m), await db.QuerySingleAsync<(decimal, decimal)>("SELECT (SELECT august FROM dbo.balance WHERE account=@account AND [year]=2026),(SELECT bf FROM dbo.balance WHERE account=@account AND [year]=2027)", new { account }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT status FROM dbo.mpesa_details WHERE idvouchermpesa=@Id", receipt));
        Assert.Equal(payment.Id, await db.ExecuteScalarAsync<int>("SELECT paymentid FROM dbo.mpesa_billing_payment WHERE mpesaid=@Id", receipt));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE Action='MpesaPaymentMatched' AND EntityId=@Id", receipt));
        Assert.Equal(HttpStatusCode.Conflict, (await Match(client, receipt, account, 9)).StatusCode);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.paidtoday WHERE transactionno=@Code", receipt));
    }

    [InternalSqlFact]
    public async Task ChangedMatchedMissingAndFractionalReceiptsDoNotPostAnything()
    {
        var (account, receipt) = await Seed();
        var (_, matched) = await Seed(status: 1);
        var (fractionAccount, fraction) = await Seed(500.50m);
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.Conflict, (await Match(client, receipt, account, expectedAmount: 999)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Match(client, receipt with { Code = "CHANGED" }, account)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Match(client, matched, account)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Match(client, receipt with { Id = int.MaxValue }, account)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Match(client, fraction, fractionAccount)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Match(client, receipt, account, 13)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Match(client, receipt, "UNKNOWN")).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.regular_payment WHERE reference IN @codes", new { codes = new[] { receipt.Code, matched.Code, fraction.Code } }));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT status FROM dbo.mpesa_details WHERE idvouchermpesa=@Id", receipt));
    }

    [InternalSqlFact]
    public async Task ExistingDesktopPostingAndClosedMonthsAreRefusedWithoutMarkingTheReceipt()
    {
        var (account, receipt) = await Seed();
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("INSERT dbo.paidtoday([date],transactionno,amount,customer,payment_id,username) VALUES('20260829',@Code,900,@account,'','desktop-test')", new { receipt.Code, account });
        Assert.Equal(HttpStatusCode.BadRequest, (await Match(client, receipt, account)).StatusCode);
        var (otherAccount, other) = await Seed();
        await db.ExecuteAsync("UPDATE dbo.balance SET august=300 WHERE account=@account AND [year]=2026", new { account = otherAccount });
        Assert.Equal(HttpStatusCode.BadRequest, (await Match(client, other, otherAccount)).StatusCode);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.mpesa_details WHERE idvouchermpesa IN @ids AND status=1", new { ids = new[] { receipt.Id, other.Id } }));
    }

    [InternalSqlFact]
    public async Task ConcurrentMatchingCannotPostTheSameReceiptTwice()
    {
        var (account, receipt) = await Seed();
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var results = await Task.WhenAll(Match(client, receipt, account), Match(client, receipt, account, 9));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.regular_payment WHERE reference=@Code", receipt));
    }

    [InternalSqlFact]
    public async Task FailureAfterPostingRollsBackThePaymentIncomeAuditAndReceiptStatus()
    {
        var (account, receipt) = await Seed();
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        // Fail the provenance write after all M13 writes. This catches a second connection/transaction or premature commit.
        await db.ExecuteAsync($"""
            CREATE TRIGGER dbo.M14SyntheticFailure ON dbo.mpesa_billing_payment AFTER INSERT AS
            BEGIN IF EXISTS(SELECT 1 FROM inserted WHERE mpesaid={receipt.Id}) THROW 51014, 'Synthetic test failure', 1; END
            """);
        try
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await Match(client, receipt, account)).StatusCode);
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.regular_payment WHERE reference=@Code", receipt));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.paidtoday WHERE transactionno=@Code", receipt));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.customer_statement WHERE memo=@Code", receipt));
            Assert.Equal(0m, await db.ExecuteScalarAsync<decimal>("SELECT august FROM dbo.balance WHERE account=@account AND [year]=2026", new { account }));
            Assert.Equal(1000m, await db.ExecuteScalarAsync<decimal>("SELECT bf FROM dbo.balance WHERE account=@account AND [year]=2027", new { account }));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT status FROM dbo.mpesa_details WHERE idvouchermpesa=@Id", receipt));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.money_movement WHERE description LIKE @pattern", new { pattern = "%" + account + "%" }));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE Action IN ('RegularPaymentReceived','MpesaPaymentMatched') AND Details LIKE @pattern", new { pattern = "%" + receipt.Code + "%" }));
        }
        finally { await db.ExecuteAsync("DROP TRIGGER dbo.M14SyntheticFailure"); }
    }

    [InternalSqlFact]
    public async Task ReversalUnmatchesAndRematchingPreservesBothPaymentHistories()
    {
        var (account, receipt) = await Seed();
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var first = await M12.Read<RegularPaymentView>(await Match(client, receipt, account), HttpStatusCode.Created);
        await M12.Read<RegularPaymentView>(await client.PostAsJsonAsync($"/api/billing/payments/{first.Id}/reverse", new RegularPaymentReverseInput("Wrong customer")));
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT status FROM dbo.mpesa_details WHERE idvouchermpesa=@Id", receipt));
        // A dialog opened before matching/reversal must refresh before it can post again.
        Assert.Equal(HttpStatusCode.Conflict, (await Match(client, receipt, account)).StatusCode);
        var refreshed = await M12.Read<MpesaPaymentPage>(await client.GetAsync($"/api/mpesa/payments?search={receipt.Code}"));
        Assert.Single(refreshed.Items);
        var second = await M12.Read<RegularPaymentView>(await Match(client, receipt with { MatchRevision = first.Id }, account), HttpStatusCode.Created);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.mpesa_billing_payment WHERE mpesaid=@Id", receipt));
        Assert.True((await M12.Read<RegularPaymentView>(await client.GetAsync($"/api/billing/payments/{first.Id}"))).Reversed);
        Assert.Equal(900m, await db.ExecuteScalarAsync<decimal>("SELECT SUM(amount) FROM dbo.money_movement WHERE sourcekind='CustomerPayment' AND sourceid IN @ids", new { ids = new[] { first.Id, second.Id } }));
    }

    [InternalSqlFact]
    public async Task CandidatesIncludeAmbiguousExactNamesAndPhonesWithoutPosting()
    {
        var (account, receipt) = await Seed();
        var estate = await M13.Estate(databases.TenantA);
        var other = await M13.Customer(databases.TenantA, estate, 300);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("UPDATE dbo.customer SET mpesaname=(SELECT customer_name FROM dbo.mpesa_details WHERE idvouchermpesa=@Id) WHERE account=@other", new { receipt.Id, other });
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var candidates = await M12.Read<JsonElement[]>(await client.GetAsync($"/api/mpesa/payments/{receipt.Id}/candidates"));
        Assert.Equal(new[] { account, other }.Order(), candidates.Select(c => c.GetProperty("account").GetString()).Order());
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT status FROM dbo.mpesa_details WHERE idvouchermpesa=@Id", receipt));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/mpesa/payments/{int.MaxValue}/candidates")).StatusCode);
    }

    [InternalSqlFact]
    public async Task MatchingRequiresEveryPermissionAndCannotReachAnotherTenant()
    {
        var (account, receipt) = await Seed();
        foreach (var missing in new[] { "mpesa.read", "billing.read", "billing.payments" })
        {
            var permissions = new[] { "mpesa.read", "billing.read", "billing.payments" }.Except([missing]).ToArray();
            var (host, client) = await M12.SignIn(databases, permissions); await using var _h = host; using var _c = client;
            Assert.Equal(HttpStatusCode.Forbidden, (await Match(client, receipt, account)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/mpesa/payments/{receipt.Id}/candidates")).StatusCode);
        }
        await using var tenantHost = new TenantApiHost(databases);
        var user = await tenantHost.Seed("admin", mirror: true);
        using var other = tenantHost.Client(); await tenantHost.Login(other, user, "tenant-b"); await TestHost.Csrf(other);
        Assert.Equal(HttpStatusCode.NotFound, (await Match(other, receipt, account)).StatusCode);
        var (authorizedHost, authorized) = await M12.SignIn(databases, "mpesa.read", "billing.read", "billing.payments"); await using var _ha = authorizedHost; using var _ca = authorized;
        Assert.Equal(HttpStatusCode.Created, (await Match(authorized, receipt, account)).StatusCode);
    }

    private async Task<int> CreditInvoice(HttpClient client)
    {
        var customer = await Customers.Create(databases.TenantA, "Credit");
        await M12.Read<InvoiceView>(await client.PostAsJsonAsync("/api/invoices",
            new InvoiceInput(customer.Id, M12.Today, null, null, [new InvoiceLineInput(null, "Collection", 1, 1800)])), HttpStatusCode.Created);
        return customer.Id;
    }

    private static Task<HttpResponseMessage> InvoicePayment(HttpClient client, int customerId, string code) =>
        client.PostAsJsonAsync("/api/receipts", new ReceiptInput(customerId, M12.Today, 900, "M-Pesa", null, code, null, null));

    [InternalSqlFact]
    public async Task InvoiceReceiptAndMatchingCannotConsumeTheSameCodeAndReversalReleasesIt()
    {
        var (account, receipt) = await Seed();
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customerId = await CreditInvoice(client);
        var invoiceReceipt = await M12.Read<ReceiptView>(await InvoicePayment(client, customerId, receipt.Code), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await Match(client, receipt, account)).StatusCode);
        await M12.Read<ReceiptView>(await client.PostAsJsonAsync($"/api/receipts/{invoiceReceipt.Id}/reverse", new ReceiptReverseInput(invoiceReceipt.Version, "Wrong customer")));
        await M12.Read<RegularPaymentView>(await Match(client, receipt, account), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await InvoicePayment(client, customerId, receipt.Code)).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.customer_receipt WHERE reference=@Code AND reversedutc IS NULL", receipt));
    }

    [InternalSqlFact]
    public async Task ConcurrentInvoiceReceiptAndMatchingPostOnlyOneIncomeForTheCode()
    {
        var (account, receipt) = await Seed();
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var customerId = await CreditInvoice(client);
        var results = await Task.WhenAll(Match(client, receipt, account), InvoicePayment(client, customerId, receipt.Code));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("""
            SELECT (SELECT COUNT(*) FROM dbo.regular_payment WHERE reference=@Code) +
                (SELECT COUNT(*) FROM dbo.customer_receipt WHERE reference=@Code AND reversedutc IS NULL)
            """, receipt));
    }
}
