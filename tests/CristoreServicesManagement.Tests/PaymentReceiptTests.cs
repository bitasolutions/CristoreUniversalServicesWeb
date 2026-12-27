using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CristoreServicesManagement.Api.Messaging;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using static CristoreServicesManagement.Tests.AutoMatchTests;

namespace CristoreServicesManagement.Tests;

// M24: one SMS receipt per matched M-Pesa payment (automatic or manual), and a thank-you for unmatched Buy Goods payments.
[Collection("Internal tenant SQL")]
public sealed class PaymentReceiptTests(IsolatedTenantDatabases databases)
{
    private sealed class Gateway : HttpMessageHandler
    {
        public List<string> Payloads { get; } = [];
        public bool Unreachable { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Unreachable) throw new HttpRequestException("Synthetic network failure");
            var json = await request.Content!.ReadAsStringAsync(ct);
            lock (Payloads) Payloads.Add(json);
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"responses":[{"response-code":200,"response-description":"Success"}]}""") };
        }
    }

    private const string ReceiptText = "Dear <Customer Name>, KSh <Paid> received for <Month>, code <Code>. Balance <Bal>.";
    private const string ThanksText = "Dear <Customer Name>, KSh <Paid> received, code <Code>. Thank you.";

    private sealed record R(S S, Gateway Gateway) : IAsyncDisposable
    {
        public Task<int> Send() => S.Host.Services.GetRequiredService<ReceiptQueue>().DrainTenant(S.TenantId, CancellationToken.None);
        public List<(string Mobile, string Message)> Sent() =>
            Gateway.Payloads.Select(p => JsonDocument.Parse(p).RootElement).Select(e => (e.GetProperty("mobile").GetString()!, e.GetProperty("message").GetString()!)).ToList();
        public ValueTask DisposeAsync() => S.DisposeAsync();
    }

    private async Task<R> Begin(bool paybill = true, bool autoMatch = true, bool receipts = true, bool thanksTemplate = false, bool? manual = null)
    {
        var gateway = new Gateway();
        var s = await Start(databases, paybill, autoMatch, sms: gateway);
        await using var db = new SqlConnection(s.Tenant);
        var key = new DesktopSecretProtector(TenantApiHost.SyntheticCipherKey, TenantApiHost.SyntheticCipherIv).Protect("synthetic-receipt-key");
        await db.ExecuteAsync("""
            DELETE dbo.tblsmssettings; INSERT dbo.tblsmssettings(apiaddress,apikey,senderid,partnerid) VALUES('https://sms.example.test/send',@key,'SENDER','1234');
            UPDATE dbo.company_details SET name='SYNTHETIC CO',contact='0700000000',UseSmsGatewayApp=0,SendPaymentReceipt=@receipts,ManualMatchReceipt=@manual;
            DELETE dbo.TblSms WHERE messagetitle IN (@receipt,@thanks);
            INSERT dbo.TblSms(templatetype,messagetitle,template) VALUES('Sms',@receipt,@ReceiptText);
            """, new { key, receipts, manual = manual ?? receipts, receipt = MessageTemplateRules.PaymentReceiptTitle, thanks = MessageTemplateRules.PaymentReceivedTitle, ReceiptText });
        if (thanksTemplate)
            await db.ExecuteAsync("INSERT dbo.TblSms(templatetype,messagetitle,template) VALUES('Sms',@thanks,@ThanksText)",
                new { thanks = MessageTemplateRules.PaymentReceivedTitle, ThanksText });
        return new(s, gateway);
    }

    private static string Mobile(string phone) => "254" + phone[1..];

    private async Task<string?> QueueStatus(string code)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return await db.ExecuteScalarAsync<string?>("SELECT q.status FROM dbo.payment_receipt_queue q JOIN dbo.mpesa_details m ON m.idvouchermpesa=q.mpesaid WHERE m.transaction_number=@code", new { code });
    }

    [InternalSqlFact]
    public async Task AutoMatchSendsOneReceiptToTheCustomer()
    {
        await using var r = await Begin();
        var code = Code();
        // Paid from another phone: a Paybill receipt goes to the matched customer.
        await r.S.Pay(Body(code, r.S.SysNo, Msisdn(NewPhone()), amount: "100.00"));
        await r.S.Drain();
        await r.Send();
        var (mobile, message) = Assert.Single(r.Sent());
        Assert.Equal(Mobile(r.S.Phone), mobile);
        Assert.Equal($"Dear BILLING, KSh 100.00 received for February, code {code}. Balance 100.00.", message);
        Assert.Equal("sent", await QueueStatus(code));
        var log = await LastLog(r.S.Tenant, "receipt");
        Assert.Equal("done", log.Status);
        await r.S.Drain();
        await r.Send();
        Assert.Single(r.Sent());
    }

    [InternalSqlFact]
    public async Task ManualMatchSendsAReceipt()
    {
        await using var r = await Begin(autoMatch: false);
        var code = Code();
        int id;
        await using (var db = new SqlConnection(r.S.Tenant))
            id = await db.QuerySingleAsync<int>("INSERT dbo.mpesa_details(transaction_number,customer_name,entry_date,amount,status,FromApi) OUTPUT inserted.idvouchermpesa VALUES(@code,'JANE DOE','20320315',100,0,0)", new { code });
        var matched = await r.S.Client.PostAsJsonAsync($"/api/mpesa/payments/{id}/match", new MpesaMatchInput(r.S.Account, 2032, 3, new DateTime(2032, 3, 15), code, 100, 0));
        Assert.Equal(HttpStatusCode.Created, matched.StatusCode);
        await r.Send();
        var (mobile, message) = Assert.Single(r.Sent());
        Assert.Equal(Mobile(r.S.Phone), mobile);
        Assert.Contains("received for March", message);
    }

    [InternalSqlFact]
    public async Task ReceiptOffSendsNothing()
    {
        await using var r = await Begin(receipts: false);
        var code = Code();
        await r.S.Pay(Body(code, r.S.SysNo, null, amount: "100.00"));
        await r.S.Drain();
        await r.Send();
        Assert.Equal(1, (await Result(r.S.Tenant, code)).Status);
        Assert.Null(await QueueStatus(code));
        Assert.Empty(r.Sent());
    }

    [InternalSqlFact]
    public async Task SmsNotAllowedIsSkipped()
    {
        await using var r = await Begin();
        await using (var db = new SqlConnection(r.S.Tenant))
            await db.ExecuteAsync("UPDATE dbo.customer SET smsallowed=0 WHERE account=@Account", new { r.S.Account });
        var code = Code();
        await r.S.Pay(Body(code, r.S.SysNo, null, amount: "100.00"));
        await r.S.Drain();
        await r.Send();
        Assert.Empty(r.Sent());
        Assert.Equal("skipped", await QueueStatus(code));
        Assert.Equal(("skipped", "SMS is not allowed for this customer."), await LastLog(r.S.Tenant, "receipt"));
    }

    [InternalSqlFact]
    public async Task MissingTemplateIsSkipped()
    {
        await using var r = await Begin();
        await using (var db = new SqlConnection(r.S.Tenant))
            await db.ExecuteAsync("DELETE dbo.TblSms WHERE messagetitle=@t", new { t = MessageTemplateRules.PaymentReceiptTitle });
        var code = Code();
        await r.S.Pay(Body(code, r.S.SysNo, null, amount: "100.00"));
        await r.S.Drain();
        await r.Send();
        Assert.Empty(r.Sent());
        Assert.Equal(1, (await Result(r.S.Tenant, code)).Status);
        Assert.Equal(("skipped", "Create an SMS template titled PAYMENT RECEIPT."), await LastLog(r.S.Tenant, "receipt"));
    }

    [InternalSqlFact]
    public async Task BuyGoodsUnmatchedGetsThanks()
    {
        await using var r = await Begin(paybill: false, thanksTemplate: true);
        var code = Code();
        var payer = NewPhone();
        await r.S.Pay(Body(code, "", Msisdn(payer), first: "NOBODY", last: "KNOWN", amount: "250.00"));
        await r.S.Drain();
        await r.Send();
        var (mobile, message) = Assert.Single(r.Sent());
        Assert.Equal((Mobile(payer), $"Dear NOBODY, KSh 250.00 received, code {code}. Thank you."), (mobile, message));

        // Matching it by hand later sends no second message.
        await using (var db = new SqlConnection(r.S.Tenant))
        {
            var id = await db.QuerySingleAsync<int>("SELECT idvouchermpesa FROM dbo.mpesa_details WHERE transaction_number=@code", new { code });
            var matched = await r.S.Client.PostAsJsonAsync($"/api/mpesa/payments/{id}/match", new MpesaMatchInput(r.S.Account, 2032, 2, new DateTime(2032, 3, 15), code, 250, 0));
            Assert.Equal(HttpStatusCode.Created, matched.StatusCode);
        }
        await r.Send();
        Assert.Single(r.Sent());

        // Auto matching off: an unmatched Buy Goods payment is still thanked.
        await using (var db = new SqlConnection(r.S.Tenant))
            await db.ExecuteAsync("UPDATE dbo.company_details SET AutoMatch=0");
        var off = Code();
        await r.S.Pay(Body(off, "", Msisdn(payer), first: "NOBODY", last: "KNOWN", amount: "50.00"));
        await r.S.Drain();
        await r.Send();
        Assert.Equal(2, r.Sent().Count);
    }

    [InternalSqlFact]
    public async Task RefusedPostQueuesNoReceiptButThanks()
    {
        await using var r = await Begin(paybill: false, thanksTemplate: true);
        var name = "YAN" + Random.Shared.Next(1000, 9999);
        await r.S.Payer(mpesaName: name + " QUUX");
        var code = Code();
        await using var db = new SqlConnection(r.S.Tenant);
        // The code is already used by a desktop payment, so posting is refused inside the match transaction.
        await db.ExecuteAsync("INSERT dbo.paidtoday([date],amount,payment_id,username,entrydate,paidmode,customer,paidmonth,transactionno) VALUES('20320301',100,'DESK1','desk','20320301','M-Pesa','X','january',@code)", new { code });
        await r.S.Pay(Body(code, "", Msisdn(NewPhone()), first: name, last: "QUUX", amount: "100.00"));
        await r.S.Drain();
        Assert.Equal(0, (await Result(r.S.Tenant, code)).Status);
        Assert.Equal(("skipped", "This transaction number is already recorded."), await LastLog(r.S.Tenant));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.mpesa_billing_payment b JOIN dbo.mpesa_details m ON m.idvouchermpesa=b.mpesaid WHERE m.transaction_number=@code", new { code }));
        Assert.Equal("thanks", await db.ExecuteScalarAsync<string>(
            "SELECT q.kind FROM dbo.payment_receipt_queue q JOIN dbo.mpesa_details m ON m.idvouchermpesa=q.mpesaid WHERE m.transaction_number=@code", new { code }));
        await db.ExecuteAsync("DELETE dbo.paidtoday WHERE transactionno=@code", new { code });
    }

    [InternalSqlFact]
    public async Task GatewayDownMarksFailed()
    {
        await using var r = await Begin();
        r.Gateway.Unreachable = true;
        var code = Code();
        await r.S.Pay(Body(code, r.S.SysNo, null, amount: "100.00"));
        await r.S.Drain();
        await r.Send();
        Assert.Equal("failed", await QueueStatus(code));
        Assert.Equal("failed", (await LastLog(r.S.Tenant, "receipt")).Status);
        Assert.Equal(1, (await Result(r.S.Tenant, code)).Status);
        // Not retried; the next receipt still goes out.
        r.Gateway.Unreachable = false;
        var next = Code();
        await r.S.Pay(Body(next, r.S.SysNo, null, amount: "100.00"));
        await r.S.Drain();
        await r.Send();
        Assert.Equal("failed", await QueueStatus(code));
        Assert.Equal("sent", await QueueStatus(next));
        Assert.Single(r.Sent());
    }

    // Owner, 27 Dec 2026: receipts on manual matching (manual match and Match several) have their own switch, and the
    // screen is told where the receipt is going or why it is not sent.
    private static async Task<int> Unmatched(string tenant, string code, decimal amount, string? tel = null)
    {
        await using var db = new SqlConnection(tenant);
        return await db.QuerySingleAsync<int>("""
            INSERT dbo.mpesa_details(transaction_number,customer_name,entry_date,amount,status,FromApi,tel,transaction_date)
            OUTPUT inserted.idvouchermpesa VALUES(@code,'JANE DOE','20320315',@amount,0,0,@tel,'2032-03-15')
            """, new { code, amount, tel });
    }

    private static async Task<RegularPaymentView> MatchByHand(S s, int id, string code, int month = 3)
    {
        var response = await s.Client.PostAsJsonAsync($"/api/mpesa/payments/{id}/match", new MpesaMatchInput(s.Account, 2032, month, new DateTime(2032, 3, 15), code, 100, 0));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RegularPaymentView>())!;
    }

    [InternalSqlFact]
    public async Task ManualMatchFollowsItsOwnReceiptSwitch()
    {
        await using var r = await Begin(autoMatch: false, receipts: true, manual: false);
        var code = Code();
        var paid = await MatchByHand(r.S, await Unmatched(r.S.Tenant, code, 100), code);
        Assert.Null(paid.Receipt);
        Assert.Null(await QueueStatus(code));
    }

    [InternalSqlFact]
    public async Task ManualMatchSaysWhereTheReceiptGoes()
    {
        await using var r = await Begin(autoMatch: false, receipts: false, manual: true);
        var code = Code();
        var paid = await MatchByHand(r.S, await Unmatched(r.S.Tenant, code, 100), code);
        Assert.Equal(new ReceiptNotice(true, r.S.Phone, null), paid.Receipt);
        Assert.Equal("pending", await QueueStatus(code));
    }

    [InternalSqlFact]
    public async Task ManualMatchSaysWhyNoReceiptIsSent()
    {
        await using var r = await Begin(autoMatch: false, receipts: false, manual: true);
        await using (var db = new SqlConnection(r.S.Tenant)) await db.ExecuteAsync("UPDATE dbo.customer SET smsallowed=0 WHERE account=@Account", new { r.S.Account });
        var code = Code();
        var paid = await MatchByHand(r.S, await Unmatched(r.S.Tenant, code, 100), code);
        Assert.Equal(new ReceiptNotice(false, null, "SMS is not allowed for this customer."), paid.Receipt);
    }

    [InternalSqlFact]
    public async Task AutomaticMatchIgnoresTheManualSwitch()
    {
        await using var r = await Begin(receipts: false, manual: true);
        var code = Code();
        await r.S.Pay(Body(code, r.S.SysNo, null, amount: "100.00"));
        await r.S.Drain();
        Assert.Equal(1, (await Result(r.S.Tenant, code)).Status);
        Assert.Null(await QueueStatus(code));
    }

    [InternalSqlFact]
    public async Task MatchSeveralCountsTheReceipts()
    {
        await using var r = await Begin(autoMatch: false, receipts: false, manual: true);
        var sys = $"TSTQ{Random.Shared.Next(100000, 999999)}";
        var otherPhone = NewPhone();
        await r.S.Payer(sys, phone: otherPhone);
        string other;
        await using (var db = new SqlConnection(r.S.Tenant))
        {
            await db.ExecuteAsync("UPDATE dbo.customer SET smsallowed=0 WHERE SystemAccountNo=@sys", new { sys });
            other = await db.QuerySingleAsync<string>("SELECT account FROM dbo.customer WHERE SystemAccountNo=@sys", new { sys });
        }
        var (a, b) = (Code(), Code());
        var ida = await Unmatched(r.S.Tenant, a, 100, r.S.Phone);
        var idb = await Unmatched(r.S.Tenant, b, 100, otherPhone);
        var response = await r.S.Client.PostAsJsonAsync("/api/mpesa/payments/bulk-match", new BulkMatchRequest([
            new BulkMatchItem(ida, r.S.Account, null, a, 100, 0), new BulkMatchItem(idb, other, null, b, 100, 0)]));
        var result = (await response.Content.ReadFromJsonAsync<BulkMatchResult>())!;
        Assert.True(result.Matched == 2, string.Join("; ", result.Skipped.Select(x => x.Reason)));
        Assert.Equal(1, result.Receipts!.Sending);
        var notSent = Assert.Single(result.Receipts.NotSent);
        Assert.Equal((idb, b, "SMS is not allowed for this customer."), (notSent.Id, notSent.TransactionNumber, notSent.Reason));
    }
}
