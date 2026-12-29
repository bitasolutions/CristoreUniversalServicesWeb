using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Api.Payments;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace CristoreServicesManagement.Tests;

// M24: API payments that belong to exactly one customer are posted to the first unpaid month of the current year.
[Collection("Internal tenant SQL")]
public sealed class AutoMatchTests(IsolatedTenantDatabases databases)
{
    [InternalSqlFact]
    public async Task MigrationAddsAutoMatchObjects()
    {
        await using var db = new SqlConnection(databases.TenantA);
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.company_details','AutoMatch')"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.payment_inbox','matchstate')"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.payment_inbox','matchedutc')"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT OBJECT_ID('dbo.payment_receipt_queue','U')"));
    }

    [InternalSqlFact]
    public async Task AutoMatchSettingRoundTrips()
    {
        await M22.Clear(databases.TenantA);
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("DELETE dbo.tblMpesaApiAuth; INSERT dbo.tblMpesaApiAuth(Shortcode, HoCode) VALUES('600100', '500100'); UPDATE dbo.company_details SET AutoMatch=0;");
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            var before = await M12.Read<PaymentLinkSettingsView>(await client.GetAsync("/api/settings/payment-links"));
            Assert.False(before.AutoMatch);
            var on = await M12.Read<PaymentLinkSettingsView>(await client.PutAsJsonAsync("/api/settings/payment-links",
                new PaymentLinkSettingsUpdate(before.Version, true, null, false, null, null, null, AutoMatch: true)));
            Assert.True(on.AutoMatch);
            Assert.NotEqual(before.Version, on.Version);
            Assert.True((await M12.Read<PaymentLinkSettingsView>(await client.GetAsync("/api/settings/payment-links"))).AutoMatch);
            // An older browser copy without the field keeps the stored value.
            var kept = await M12.Read<PaymentLinkSettingsView>(await client.PutAsJsonAsync("/api/settings/payment-links",
                new PaymentLinkSettingsUpdate(on.Version, true, null, false, null, null, null)));
            Assert.True(kept.AutoMatch);
        }
    }

    private sealed class Clock : TimeProvider
    {
        // 15 March 2032, 10:00 EAT: a year no other test writes to.
        public override DateTimeOffset GetUtcNow() => new(2032, 3, 15, 7, 0, 0, TimeSpan.Zero);
    }

    internal sealed record S(TenantApiHost Host, HttpClient Client, string Tenant, Guid TenantId, string Secret, int Estate, string Account, string SysNo, string IdNo, string Phone) : IAsyncDisposable
    {
        public Task<HttpResponseMessage> Pay(string body) => M22.Post(Client, $"/api/pay/tenant-a/{Secret}/c2b/confirm", body);
        public Task<int> Drain() => Host.Services.GetRequiredService<PaymentInboxQueue>().DrainTenant(TenantId, CancellationToken.None);

        /// <summary>Stores pending inbox rows without running matching (the step between intake and matching).</summary>
        public async Task StoreOnly()
        {
            using var scope = Host.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ITenantContextResolver>().ResolveByIdAsync(TenantId, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IPaymentIntakeStore>().ProcessPending(100, CancellationToken.None);
        }

        public async Task<int> Payer(string? sysNo = null, string? idNo = null, string? phone = null, string? mpesaName = null, decimal januaryPaid = 100)
        {
            var account = await M13.Customer(Tenant, Estate, 100);
            await using var db = new SqlConnection(Tenant);
            await db.ExecuteAsync("UPDATE dbo.customer SET SystemAccountNo=@sysNo, IdNo=@idNo, mpesaname=@mpesaName, contact1=ISNULL(@phone, contact1), smsallowed=1 WHERE account=@account",
                new { sysNo, idNo, phone, mpesaName, account });
            await M13.Row(Tenant, account, 2032, 100, 0, januaryPaid);
            return await db.QuerySingleAsync<int>("SELECT idcustomer FROM dbo.customer WHERE account=@account", new { account });
        }

        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }

    internal static string Body(string id, string bill, string? msisdn, string time = "20320310093015", string first = "JANE", string last = "DOE", string amount = "1500.00") => $$"""
        {"TransactionType":"Pay Bill","TransID":"{{id}}","TransTime":"{{time}}","TransAmount":"{{amount}}","BusinessShortCode":"600100",
         "BillRefNumber":"{{bill}}","MSISDN":"{{msisdn ?? ""}}","FirstName":"{{first}}","MiddleName":"","LastName":"{{last}}"}
        """;

    internal static string NewPhone() => "07" + Random.Shared.Next(10000000, 99999999);
    internal static string Code() => "TST" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
    internal static string Msisdn(string phone) => "254" + phone[1..];

    internal static async Task Reset(string tenant)
    {
        await M22.Clear(tenant);
        await using var db = new SqlConnection(tenant);
        await db.ExecuteAsync("""
            DELETE dbo.payment_receipt_queue; DELETE dbo.automation_log WHERE kind IN ('match','receipt');
            UPDATE dbo.customer SET IdNo=NULL WHERE IdNo LIKE 'TSTI%'; UPDATE dbo.company_details SET AutoMatch=0, SendPaymentReceipt=0;
            """);
    }

    internal static async Task<S> Start(IsolatedTenantDatabases databases, bool paybill = true, bool autoMatch = true, decimal januaryPaid = 100, HttpMessageHandler? sms = null,
        IReadOnlyDictionary<string, string>? settings = null, HttpMessageHandler? mpesa = null)
    {
        var tenant = databases.TenantA;
        await Reset(tenant);
        await using (var db = new SqlConnection(tenant))
            await db.ExecuteAsync("""
                DELETE dbo.tblMpesaApiAuth; INSERT dbo.tblMpesaApiAuth(Shortcode, HoCode, IsPaybill) VALUES('600100', '500100', @paybill);
                UPDATE dbo.company_details SET AutoMatch=@autoMatch;
                """, new { paybill, autoMatch });
        var secret = await M22.SetLink(tenant);
        var host = new TenantApiHost(databases) { Clock = new Clock(), SmsGateway = sms, MpesaGateway = mpesa, Settings = settings ?? new Dictionary<string, string>() };
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        var estate = await M13.Estate(tenant);
        var n = Random.Shared.Next(100000, 999999);
        var s = new S(host, client, tenant, databases.TenantAId, secret, estate, "", $"TSTQ{n}", $"TSTI{n}", NewPhone());
        await s.Payer(s.SysNo, s.IdNo, s.Phone, januaryPaid: januaryPaid);
        await using (var db = new SqlConnection(tenant))
            return s with { Account = await db.QuerySingleAsync<string>("SELECT account FROM dbo.customer WHERE SystemAccountNo=@SysNo", new { s.SysNo }) };
    }

    internal sealed record Posted(int? Status, int? Month, int? Year, DateTime? Date, string? Username, string? Account);

    internal static async Task<Posted> Result(string tenant, string code)
    {
        await using var db = new SqlConnection(tenant);
        return await db.QuerySingleAsync<Posted>("""
            SELECT m.status AS Status, CONVERT(int, p.paidmonth) AS Month, p.[year] AS [Year], p.[date] AS [Date], p.username AS Username, p.account AS Account
            FROM dbo.mpesa_details m LEFT JOIN dbo.mpesa_billing_payment b ON b.mpesaid=m.idvouchermpesa LEFT JOIN dbo.regular_payment p ON p.id=b.paymentid
            WHERE m.transaction_number=@code
            """, new { code });
    }

    internal static async Task<(string Status, string Message)> LastLog(string tenant, string kind = "match")
    {
        await using var db = new SqlConnection(tenant);
        return await db.QuerySingleAsync<(string, string)>("SELECT TOP (1) status, message FROM dbo.automation_log WHERE kind=@kind ORDER BY id DESC", new { kind });
    }

    [InternalSqlFact]
    public async Task PaybillMatchesBySystemAccountNumber()
    {
        await using var s = await Start(databases);
        var code = Code();
        // Typed in lower case with a space: k 12 → K12.
        Assert.Equal(HttpStatusCode.OK, (await s.Pay(Body(code, s.SysNo.ToLowerInvariant().Insert(4, " "), null))).StatusCode);
        await s.Drain();
        var r = await Result(s.Tenant, code);
        Assert.Equal((1, 2, 2032, "auto", s.Account), (r.Status, r.Month, r.Year, r.Username, r.Account));
        Assert.Equal(new DateTime(2032, 3, 10), r.Date);
        var log = await LastLog(s.Tenant);
        Assert.Equal("done", log.Status);
        Assert.Contains($"Matched to {s.Account}", log.Message);
        Assert.Contains("February 2032 by system account number", log.Message);
        // Tried once: another pass changes nothing.
        await s.Drain();
        await using var db = new SqlConnection(s.Tenant);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.regular_payment WHERE account=@Account", new { s.Account }));
        Assert.Equal("done", await db.ExecuteScalarAsync<string>("SELECT matchstate FROM dbo.payment_inbox WHERE transactionid=@code", new { code }));
    }

    [InternalSqlFact]
    public async Task AnExpiredLicenceStoresPaymentsButPausesMatching()
    {
        await using var s = await Start(databases);
        // The test clock is 15 Mar 2032; a licence that ended on 1 Mar has expired.
        await TestLicence.Set(databases.Master, s.TenantId, new DateTime(2032, 3, 1));
        try
        {
            var code = Code();
            Assert.Equal(HttpStatusCode.OK, (await s.Pay(Body(code, s.SysNo, null))).StatusCode);
            await s.Drain();
            var stored = await Result(s.Tenant, code);
            Assert.NotEqual(1, stored.Status);
            Assert.Null(stored.Account);

            await TestLicence.Set(databases.Master, s.TenantId, new DateTime(2032, 4, 1));
            await s.Drain();
            Assert.Equal((1, s.Account), ((await Result(s.Tenant, code)).Status, (await Result(s.Tenant, code)).Account));
        }
        finally { await TestLicence.Set(databases.Master, s.TenantId, null); }
    }

    [InternalSqlFact]
    public async Task PaybillFallsBackToIdThenPhone()
    {
        await using var s = await Start(databases);
        var byId = Code();
        await s.Pay(Body(byId, s.IdNo.ToLowerInvariant(), null));
        await s.Drain();
        Assert.Equal(1, (await Result(s.Tenant, byId)).Status);
        Assert.Contains("by ID number", (await LastLog(s.Tenant)).Message);

        var byPhone = Code();
        await s.Pay(Body(byPhone, "UNKNOWN1", Msisdn(s.Phone)));
        await s.Drain();
        var r = await Result(s.Tenant, byPhone);
        Assert.Equal((1, 3, s.Account), (r.Status, r.Month, r.Account));
        Assert.Contains("March 2032 by phone", (await LastLog(s.Tenant)).Message);
    }

    [InternalSqlFact]
    public async Task SystemNumberStepWinsOverId()
    {
        await using var s = await Start(databases);
        // Another customer's ID number equals this customer's system account number.
        await s.Payer(idNo: s.SysNo);
        var code = Code();
        await s.Pay(Body(code, s.SysNo, null));
        await s.Drain();
        Assert.Equal(s.Account, (await Result(s.Tenant, code)).Account);
    }

    [InternalSqlFact]
    public async Task SeveralCandidatesAreLeft()
    {
        await using var s = await Start(databases);
        // contact1 is unique, so the second customer has the number as contact2.
        var other = await s.Payer();
        await using (var db = new SqlConnection(s.Tenant))
            await db.ExecuteAsync("UPDATE dbo.customer SET contact2=@Phone WHERE idcustomer=@other", new { s.Phone, other });
        var code = Code();
        await s.Pay(Body(code, "NOBODY", Msisdn(s.Phone)));
        await s.Drain();
        Assert.Equal(0, (await Result(s.Tenant, code)).Status);
        Assert.Equal(("skipped", "2 candidates"), await LastLog(s.Tenant));
    }

    [InternalSqlFact]
    public async Task BuyGoodsUsesNameAndPhone()
    {
        await using var s = await Start(databases, paybill: false);
        var name = "ZED" + Random.Shared.Next(1000, 9999);
        var id = await s.Payer(mpesaName: name + " QUUX");
        var code = Code();
        // Buy Goods ignores the account typed, even a system number.
        await s.Pay(Body(code, s.SysNo, null, first: name, last: "QUUX"));
        await s.Drain();
        await using var db = new SqlConnection(s.Tenant);
        Assert.Equal(await db.QuerySingleAsync<string>("SELECT account FROM dbo.customer WHERE idcustomer=@id", new { id }), (await Result(s.Tenant, code)).Account);
        Assert.Contains("by M-Pesa name", (await LastLog(s.Tenant)).Message);

        var none = Code();
        await s.Pay(Body(none, "", null, first: "NOBODY", last: "KNOWN"));
        await s.Drain();
        Assert.Equal(("skipped", "No match"), await LastLog(s.Tenant));
    }

    [InternalSqlFact]
    public async Task NoOpenMonthIsLeft()
    {
        await using var s = await Start(databases);
        await using (var db = new SqlConnection(s.Tenant))
            await db.ExecuteAsync("""
                UPDATE dbo.balance SET january=100,february=100,march=100,april=100,may=100,june=100,july=100,august=100,september=100,october=100,november=100,december=100
                WHERE account=@Account AND [year]=2032
                """, new { s.Account });
        var full = Code();
        await s.Pay(Body(full, s.SysNo, null));
        await s.Drain();
        Assert.Equal(0, (await Result(s.Tenant, full)).Status);
        Assert.Equal(("skipped", "No unpaid billed month in 2032"), await LastLog(s.Tenant));

        await using (var db = new SqlConnection(s.Tenant))
            await db.ExecuteAsync("DELETE dbo.balance WHERE account=@Account AND [year]=2032", new { s.Account });
        var unbilled = Code();
        await s.Pay(Body(unbilled, s.SysNo, null));
        await s.Drain();
        Assert.Equal(("skipped", "No 2032 billing"), await LastLog(s.Tenant));
    }

    [InternalSqlFact]
    public async Task OffMeansNotMatched()
    {
        await using var s = await Start(databases, autoMatch: false);
        var code = Code();
        await s.Pay(Body(code, s.SysNo, null));
        await s.Drain();
        await using var db = new SqlConnection(s.Tenant);
        Assert.Equal("off", await db.ExecuteScalarAsync<string>("SELECT matchstate FROM dbo.payment_inbox WHERE transactionid=@code", new { code }));
        // Switching it on later does not match payments that arrived while it was off.
        await db.ExecuteAsync("UPDATE dbo.company_details SET AutoMatch=1");
        await s.Drain();
        Assert.Equal(0, (await Result(s.Tenant, code)).Status);

        // Stored while on, switched off before matching ran.
        var later = Code();
        await s.Pay(Body(later, s.SysNo, null));
        await s.StoreOnly();
        Assert.Equal("pending", await db.ExecuteScalarAsync<string>("SELECT matchstate FROM dbo.payment_inbox WHERE transactionid=@later", new { later }));
        await db.ExecuteAsync("UPDATE dbo.company_details SET AutoMatch=0");
        await s.Drain();
        Assert.Equal(0, (await Result(s.Tenant, later)).Status);
        Assert.Equal(("skipped", "Auto matching is off"), await LastLog(s.Tenant));
    }

    [InternalSqlFact]
    public async Task LastYearPaymentPostsToday()
    {
        await using var s = await Start(databases);
        var code = Code();
        await s.Pay(Body(code, s.SysNo, null, time: "20311231235900"));
        await s.Drain();
        var r = await Result(s.Tenant, code);
        Assert.Equal((1, 2032, new DateTime(2032, 3, 15)), (r.Status, r.Year, r.Date));
    }

    [InternalSqlFact]
    public async Task OnceNextYearIsGeneratedAutoMatchingPostsToIt()
    {
        await using var s = await Start(databases);
        await M13.Row(s.Tenant, s.Account, 2033, 100, 0, 0);
        var code = Code();
        await s.Pay(Body(code, s.SysNo, null));
        await s.Drain();
        var r = await Result(s.Tenant, code);
        Assert.Equal((1, 1, 2033), (r.Status, r.Month, r.Year));
        Assert.Contains("January 2033", (await LastLog(s.Tenant)).Message);
    }

    [InternalSqlFact]
    public async Task ManualMatchAfterAutoIsRefused()
    {
        await using var s = await Start(databases);
        var code = Code();
        await s.Pay(Body(code, s.SysNo, null));
        await s.Drain();
        await using var db = new SqlConnection(s.Tenant);
        var id = await db.QuerySingleAsync<int>("SELECT idvouchermpesa FROM dbo.mpesa_details WHERE transaction_number=@code", new { code });
        var manual = await s.Client.PostAsJsonAsync($"/api/mpesa/payments/{id}/match", new MpesaMatchInput(s.Account, 2032, 3, new DateTime(2032, 3, 15), code, 1500, 0));
        Assert.Equal(HttpStatusCode.Conflict, manual.StatusCode);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.regular_payment WHERE account=@Account", new { s.Account }));
    }

    [InternalSqlFact]
    public async Task UnexpectedErrorDoesNotStopOtherPayments()
    {
        await using var s = await Start(databases);
        await using var db = new SqlConnection(s.Tenant);
        // A database error on one payment (synthetic trigger in the isolated test database only).
        await db.ExecuteAsync("""
            CREATE TRIGGER dbo.TST_fail_match ON dbo.mpesa_billing_payment AFTER INSERT AS
            IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.mpesa_details m ON m.idvouchermpesa = i.mpesaid WHERE m.transaction_number LIKE 'TSTFAIL%')
                THROW 50001, 'Synthetic failure', 1;
            """);
        try
        {
            var bad = "TSTFAIL" + Random.Shared.Next(100, 999);
            var good = Code();
            await s.Pay(Body(bad, s.SysNo, null));
            await s.Pay(Body(good, s.SysNo, null));
            await s.Drain();
            Assert.Equal(0, (await Result(s.Tenant, bad)).Status);
            Assert.Equal("skipped", await db.ExecuteScalarAsync<string>("SELECT matchstate FROM dbo.payment_inbox WHERE transactionid=@bad", new { bad }));
            var log = await db.QuerySingleAsync<(string Status, string Message)>(
                "SELECT TOP (1) status, message FROM dbo.automation_log WHERE kind='match' AND reference=@bad ORDER BY id DESC", new { bad });
            Assert.Equal("failed", log.Status);
            Assert.Contains("Synthetic failure", log.Message);
            Assert.Equal(1, (await Result(s.Tenant, good)).Status);
        }
        finally { await db.ExecuteAsync("DROP TRIGGER dbo.TST_fail_match"); }
    }

    [InternalSqlFact]
    public async Task SmsPaymentsAreNotMatched()
    {
        await using var s = await Start(databases);
        var code = Code();
        await using (var db = new SqlConnection(s.Tenant))
            await db.ExecuteAsync("INSERT dbo.mpesa_details(transaction_number,customer_name,entry_date,amount,status,tel,BillRefNumber,FromApi) VALUES(@code,'JANE DOE','20320315',1500,0,@Phone,@SysNo,0)",
                new { code, s.Phone, s.SysNo });
        await s.Drain();
        Assert.Equal(0, (await Result(s.Tenant, code)).Status);
    }
}
