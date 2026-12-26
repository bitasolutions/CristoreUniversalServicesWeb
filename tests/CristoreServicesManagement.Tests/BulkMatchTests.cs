using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

/// <summary>M28 "Match several": preview proposes one customer per unmatched M-Pesa payment; post matches the ticked ones.</summary>
[Collection("Internal tenant SQL")]
public sealed class BulkMatchTests(IsolatedTenantDatabases databases)
{
    private sealed class Clock : TimeProvider
    {
        // 20 March 2033, 10:00 EAT: a year no other test writes to.
        public override DateTimeOffset GetUtcNow() => new(2033, 3, 20, 7, 0, 0, TimeSpan.Zero);
    }

    private const int Year = 2033;
    private static string Nine() => "7" + Random.Shared.Next(0, 100_000_000).ToString("D8");

    private sealed record Ctx(TenantApiHost Host, HttpClient Client, string Marker) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }

    private async Task<Ctx> Start(string role = "admin", params string[] permissions)
    {
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("UPDATE dbo.company_details SET AutoMatch=0, SendPaymentReceipt=1");
        var host = new TenantApiHost(databases) { Clock = new Clock() };
        var user = await host.Seed(role);
        await using (var db = new SqlConnection(databases.TenantA))
            foreach (var permission in permissions)
                await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,@permission)", new { user.Id, permission });
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return new(host, client, "BULK" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant());
    }

    /// <summary>A customer with this phone, billed in 2033 from January with nothing paid.</summary>
    private async Task<string> Customer(string phone, bool asSecondTel = false)
    {
        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 300);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync(asSecondTel ? "UPDATE dbo.customer SET contact2=@phone, mpesaname=NULL WHERE account=@account" : "UPDATE dbo.customer SET contact1=@phone, mpesaname=NULL WHERE account=@account", new { phone, account });
        await M13.Row(databases.TenantA, account, Year, 300, 0, 0);
        return account;
    }

    /// <summary>An unmatched SMS payment whose name is the test marker (so the preview search finds only this test's rows).</summary>
    private async Task<(int Id, string Code)> Payment(string marker, string tel, decimal amount = 300)
    {
        var code = "B" + Guid.NewGuid().ToString("N")[..9].ToUpperInvariant();
        await using var db = new SqlConnection(databases.TenantA);
        var id = await db.QuerySingleAsync<int>("""
            INSERT dbo.mpesa_details(transaction_number,customer_name,entry_date,transaction_date,amount,status,tel,FromApi)
            OUTPUT inserted.idvouchermpesa VALUES(@code,@marker,'20330310','2033-03-10',@amount,0,@tel,0)
            """, new { code, marker, amount, tel });
        return (id, code);
    }

    private static async Task<List<BulkMatchRow>> Preview(Ctx x, int? month = null) =>
        await M12.Read<List<BulkMatchRow>>(await x.Client.PostAsJsonAsync("/api/mpesa/payments/bulk-match/preview",
            new BulkMatchQuery(new DateTime(Year, 3, 1), new DateTime(Year, 3, 31), x.Marker, month)));

    private static BulkMatchItem Item(BulkMatchRow r, int? month = null) =>
        new(r.Id, r.Account!, month, r.TransactionNumber, r.Amount!.Value, r.MatchRevision);

    private static Task<HttpResponseMessage> Post(Ctx x, params BulkMatchItem[] items) =>
        x.Client.PostAsJsonAsync("/api/mpesa/payments/bulk-match", new BulkMatchRequest(items));

    private async Task<List<(int Month, string Account)>> Posted(params string[] codes)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return (await db.QueryAsync<(int, string)>("""
            SELECT CONVERT(int, p.paidmonth), p.account FROM dbo.mpesa_details m JOIN dbo.mpesa_billing_payment b ON b.mpesaid=m.idvouchermpesa JOIN dbo.regular_payment p ON p.id=b.paymentid
            WHERE m.transaction_number IN @codes AND NOT EXISTS (SELECT 1 FROM dbo.regular_payment_reversal r WHERE r.paymentid=p.id) ORDER BY CONVERT(int, p.paidmonth)
            """, new { codes })).AsList();
    }

    [InternalSqlFact]
    public async Task PreviewProposesOnlySingleCustomerMatches()
    {
        await using var x = await Start();
        var (single, shared) = (Nine(), "0" + Nine());
        var account = await Customer(single);                // stored without the leading 0
        await Customer(shared); await Customer(shared, asSecondTel: true); // a legacy shared number
        var p1 = await Payment(x.Marker, "0" + single);
        var p2 = await Payment(x.Marker, shared);
        var p3 = await Payment(x.Marker, "0" + Nine());
        var rows = await Preview(x);
        var r1 = rows.Single(r => r.Id == p1.Id);
        Assert.Equal((true, account, (int?)1, "by phone"), (r1.Ready, r1.Account, r1.Month, r1.Reason));
        Assert.Equal((false, "2 candidates"), rows.Single(r => r.Id == p2.Id) is var r2 ? (r2.Ready, r2.Reason) : default);
        Assert.Equal((false, "No match"), rows.Single(r => r.Id == p3.Id) is var r3 ? (r3.Ready, r3.Reason) : default);
    }

    [InternalSqlFact]
    public async Task PostMatchesTickedPaymentsToFirstUnpaidMonthAndQueuesOneReceiptEach()
    {
        await using var x = await Start();
        var phone = "0" + Nine();
        var account = await Customer(phone);
        var p = await Payment(x.Marker, phone);
        var row = (await Preview(x)).Single(r => r.Id == p.Id);
        var result = await M12.Read<BulkMatchResult>(await Post(x, Item(row)));
        Assert.Equal((1, 0), (result.Matched, result.Skipped.Count));
        Assert.Equal([(1, account)], await Posted(p.Code));
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT status FROM dbo.mpesa_details WHERE idvouchermpesa=@Id", new { p.Id }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.payment_receipt_queue WHERE mpesaid=@Id", new { p.Id }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.automation_log WHERE kind='match' AND status='done' AND reference=@Code", new { p.Code }));
    }

    [InternalSqlFact]
    public async Task ChosenMonthPostsAllToThatMonth()
    {
        await using var x = await Start();
        var (a, b) = ("0" + Nine(), "0" + Nine());
        await Customer(a); await Customer(b);
        var pa = await Payment(x.Marker, a); var pb = await Payment(x.Marker, b);
        var rows = await Preview(x, month: 3);
        Assert.All(rows, r => Assert.Equal(3, r.Month));
        var result = await M12.Read<BulkMatchResult>(await Post(x, rows.Select(r => Item(r, 3)).ToArray()));
        Assert.Equal(2, result.Matched);
        Assert.All(await Posted(pa.Code, pb.Code), p => Assert.Equal(3, p.Month));
    }

    [InternalSqlFact]
    public async Task FirstUnpaidModeSpreadsTwoPaymentsOverTwoMonths()
    {
        await using var x = await Start();
        var phone = "0" + Nine();
        await Customer(phone);
        var p1 = await Payment(x.Marker, phone); var p2 = await Payment(x.Marker, phone);
        var rows = await Preview(x);
        Assert.Equal(new int?[] { 1, 2 }, rows.OrderBy(r => r.Id).Select(r => r.Month));
        var result = await M12.Read<BulkMatchResult>(await Post(x, rows.Select(r => Item(r)).ToArray()));
        Assert.Equal(2, result.Matched);
        Assert.Equal(new[] { 1, 2 }, (await Posted(p1.Code, p2.Code)).Select(p => p.Month));
    }

    [InternalSqlFact]
    public async Task PostSkipsPaymentsMatchedSincePreview()
    {
        await using var x = await Start();
        var phone = "0" + Nine();
        var account = await Customer(phone);
        var p = await Payment(x.Marker, phone);
        var row = (await Preview(x)).Single(r => r.Id == p.Id);
        Assert.Equal(HttpStatusCode.Created, (await x.Client.PostAsJsonAsync($"/api/mpesa/payments/{p.Id}/match", new MpesaMatchInput(account, Year, 2,
            new DateTime(Year, 3, 10), p.Code, 300, 0))).StatusCode);
        var result = await M12.Read<BulkMatchResult>(await Post(x, Item(row)));
        Assert.Equal(0, result.Matched);
        Assert.Equal("Already matched", Assert.Single(result.Skipped).Reason);
        Assert.Single(await Posted(p.Code));
    }

    [InternalSqlFact]
    public async Task PostRechecksTheCustomer()
    {
        await using var x = await Start();
        var phone = "0" + Nine();
        await Customer(phone);
        var p = await Payment(x.Marker, phone);
        var row = (await Preview(x)).Single(r => r.Id == p.Id);
        await Customer(phone[1..], asSecondTel: true); // another customer now has the same number
        var result = await M12.Read<BulkMatchResult>(await Post(x, Item(row)));
        Assert.Equal(0, result.Matched);
        Assert.Equal("The customer match changed; match it by hand", Assert.Single(result.Skipped).Reason);
        Assert.Empty(await Posted(p.Code));
    }

    [InternalSqlFact]
    public async Task MoreThan200ItemsIsRefused()
    {
        await using var x = await Start();
        var items = Enumerable.Range(1, 201).Select(i => new BulkMatchItem(i, "X", null, "T" + i, 1, 0)).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(x, items)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(x)).StatusCode);
    }

    [InternalSqlFact]
    public async Task BulkMatchNeedsBillingPaymentsPermission()
    {
        await using var x = await Start(IsolatedTenantDatabases.NoPermissionRole, "mpesa.read", "billing.read");
        Assert.Equal(HttpStatusCode.Forbidden, (await x.Client.PostAsJsonAsync("/api/mpesa/payments/bulk-match/preview",
            new BulkMatchQuery(null, null, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(x, new BulkMatchItem(1, "X", null, "T", 1, 0))).StatusCode);
    }
}
