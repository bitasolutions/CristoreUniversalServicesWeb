using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Tests.AutoMatchTests;

namespace CristoreServicesManagement.Tests;

// M26: the automation simulator rehearses intake, matching and receipts in a transaction that is always rolled back.
[Collection("Internal tenant SQL")]
public sealed partial class AutomationSimulatorTests(IsolatedTenantDatabases databases)
{
    private const string ReceiptText = "Dear <Customer Name>, KSh <Paid> received for <Month>, code <Code>. Balance <Bal>.";
    private const string ThanksText = "Dear <Customer Name>, KSh <Paid> received, code <Code>. Thank you.";
    private const string Url = "/api/automation/simulate/payment";

    private async Task<S> Begin(bool paybill = true, bool autoMatch = true, bool receipts = true, bool thanks = false)
    {
        var s = await Start(databases, paybill, autoMatch);
        await using var db = new SqlConnection(s.Tenant);
        await db.ExecuteAsync("""
            UPDATE dbo.company_details SET name='SYNTHETIC CO',contact='0700000000',SendPaymentReceipt=@receipts;
            DELETE dbo.TblSms WHERE messagetitle IN (@receipt,@thanksTitle);
            INSERT dbo.TblSms(templatetype,messagetitle,template) VALUES('Sms',@receipt,@ReceiptText);
            """, new { receipts, receipt = MessageTemplateRules.PaymentReceiptTitle, thanksTitle = MessageTemplateRules.PaymentReceivedTitle, ReceiptText });
        if (thanks)
            await db.ExecuteAsync("INSERT dbo.TblSms(templatetype,messagetitle,template) VALUES('Sms',@t,@ThanksText)",
                new { t = MessageTemplateRules.PaymentReceivedTitle, ThanksText });
        return s;
    }

    private static async Task<string> Snapshot(string tenant)
    {
        await using var db = new SqlConnection(tenant);
        return await db.QuerySingleAsync<string>("""
            SELECT CONCAT((SELECT COUNT(*) FROM dbo.payment_inbox), '|', (SELECT COUNT(*) FROM dbo.mpesa_details), '|',
                (SELECT COUNT(*) FROM dbo.regular_payment), '|', (SELECT COUNT(*) FROM dbo.payment_receipt_queue), '|',
                (SELECT COUNT(*) FROM dbo.automation_log), '|', (SELECT COUNT(*) FROM app.AuditEvents), '|',
                (SELECT TOP (1) CONCAT(AutoMatch, SendPaymentReceipt) FROM dbo.company_details ORDER BY idcompany), '|',
                (SELECT TOP (1) IsPaybill FROM dbo.tblMpesaApiAuth ORDER BY Id), '|',
                (SELECT SUM(ISNULL(january,0)+ISNULL(february,0)+ISNULL(march,0)) FROM dbo.balance))
            """);
    }

    private static SimulatedPaymentInput Input(string? phone = null, string? name = null, string? account = null, string? mode = null,
        bool asIfAutoMatch = false, bool asIfReceipts = false) =>
        new(mode, 1500m, phone, name, account, new DateTime(2032, 3, 10, 9, 30, 15), asIfAutoMatch, asIfReceipts);

    private static async Task<PaymentSimulation> Preview(S s, SimulatedPaymentInput input)
    {
        var response = await s.Client.PostAsJsonAsync(Url, input);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await M12.Read<PaymentSimulation>(response);
    }

    private static string Step(PaymentSimulation p, string key) => p.Steps.Single(x => x.Key == key).State;

    [GeneratedRegex("^SIM[A-Z0-9]{7}$")] private static partial Regex SimId();

    [InternalSqlFact]
    public async Task PreviewLeavesNothing()
    {
        await using var s = await Begin();
        var before = await Snapshot(s.Tenant);
        var p = await Preview(s, Input(account: s.SysNo));
        Assert.Equal(before, await Snapshot(s.Tenant));
        Assert.Matches(SimId(), p.TransactionId);
        Assert.Equal(["done", "done", "done", "done"], new[] { "received", "matched", "posted", "acknowledgement" }.Select(k => Step(p, k)));
        Assert.Equal(s.Account, p.Posting!.Account);
        Assert.Equal("system account number", p.MatchReason);
        Assert.NotEqual(p.Posting.OwedBefore, p.Posting.OwedAfter);
    }

    private sealed record Case(string Name, bool Paybill, Func<S, Task<(string Body, SimulatedPaymentInput Input)>> Setup);

    private static Case[] Cases() =>
    [
        new("paybill system account", true, s => Task.FromResult((Body(Code(), s.SysNo, null), Input(account: s.SysNo)))),
        new("paybill id number", true, s => Task.FromResult((Body(Code(), s.IdNo, null), Input(account: s.IdNo)))),
        new("paybill phone", true, s => Task.FromResult((Body(Code(), "WHATEVER", Msisdn(s.Phone)), Input(phone: Msisdn(s.Phone), account: "WHATEVER")))),
        new("buygoods name", false, async s =>
        {
            var last = "DOE" + s.Phone;
            await using (var db = new SqlConnection(s.Tenant))
                await db.ExecuteAsync("UPDATE dbo.customer SET mpesaname=@name WHERE account=@Account", new { name = "JANE " + last, s.Account });
            return (Body(Code(), "", null, last: last), Input(name: "JANE " + last));
        }),
        new("buygoods phone", false, s => Task.FromResult((Body(Code(), "", Msisdn(s.Phone), first: "X" + s.Phone, last: ""), Input(phone: Msisdn(s.Phone), name: "X" + s.Phone)))),
        new("two candidates", true, async s =>
        {
            var second = await s.Payer(phone: NewPhone());
            await using (var db = new SqlConnection(s.Tenant))
                await db.ExecuteAsync("UPDATE dbo.customer SET contact2=@Phone WHERE idcustomer=@second", new { s.Phone, second });
            return (Body(Code(), "NOBODY", Msisdn(s.Phone)), Input(phone: Msisdn(s.Phone), account: "NOBODY"));
        }),
        new("no match", true, s =>
        {
            var other = Msisdn(NewPhone());
            return Task.FromResult((Body(Code(), "NOBODY", other), Input(phone: other, account: "NOBODY")));
        }),
    ];

    [InternalSqlFact]
    public async Task PreviewAgreesWithRealJob()
    {
        foreach (var c in Cases())
        {
            await using var s = await Begin(c.Paybill);
            var (body, input) = await c.Setup(s);
            var p = await Preview(s, input);
            var code = Regex.Match(body, "\"TransID\":\"([^\"]+)\"").Groups[1].Value;
            Assert.Equal(HttpStatusCode.OK, (await s.Pay(body)).StatusCode);
            await s.Drain();
            var real = await Result(s.Tenant, code);
            var (_, realMessage) = await LastLog(s.Tenant);
            Assert.True(real.Account == p.Posting?.Account, c.Name);
            Assert.True(real.Month == p.Posting?.Month, c.Name);
            Assert.True(realMessage == p.Log.Single(l => l.Kind == "match").Message, $"{c.Name}: {realMessage} / {p.Log.Single(l => l.Kind == "match").Message}");
            await using var db = new SqlConnection(s.Tenant);
            var realReceipt = await db.QuerySingleOrDefaultAsync<string>("SELECT message FROM dbo.payment_receipt_queue WHERE transactionid=@code AND kind='receipt'", new { code });
            var simReceipt = p.Receipts.SingleOrDefault(r => r.Kind == "receipt")?.Message;
            Assert.True(realReceipt == simReceipt?.Replace(p.TransactionId, code), $"{c.Name}: {realReceipt} / {simReceipt}");
            if (c.Name == "two candidates")
            {
                Assert.Equal(2, p.Candidates.Count);
                Assert.Equal("skipped", Step(p, "matched"));
                Assert.Contains("2 candidates", p.Steps.Single(x => x.Key == "matched").Message);
            }
        }
    }

    [InternalSqlFact]
    public async Task OverridesStayInsidePreview()
    {
        await using var s = await Begin(paybill: true, autoMatch: false, receipts: false);
        await using (var db = new SqlConnection(s.Tenant))
            await db.ExecuteAsync("UPDATE dbo.customer SET mpesaname=@name WHERE account=@Account", new { name = "JANE O" + s.Phone, s.Account });
        var before = await Snapshot(s.Tenant);
        var p = await Preview(s, Input(name: "JANE O" + s.Phone, mode: "buygoods", asIfAutoMatch: true, asIfReceipts: true));
        Assert.False(p.Paybill);
        Assert.Equal("done", Step(p, "matched"));
        Assert.Equal("M-Pesa name", p.MatchReason);
        Assert.Single(p.Receipts, r => r.Kind == "receipt");
        Assert.Equal(before, await Snapshot(s.Tenant));
        await using var check = new SqlConnection(s.Tenant);
        Assert.Equal((false, false, true), await check.QuerySingleAsync<(bool, bool, bool)>(
            "SELECT (SELECT TOP (1) AutoMatch FROM dbo.company_details ORDER BY idcompany), (SELECT TOP (1) SendPaymentReceipt FROM dbo.company_details ORDER BY idcompany), (SELECT TOP (1) IsPaybill FROM dbo.tblMpesaApiAuth ORDER BY Id)"));
    }

    [InternalSqlFact]
    public async Task PreviewAutoMatchOffBuyGoodsShowsThanks()
    {
        await using var s = await Begin(paybill: false, autoMatch: false, thanks: true);
        var p = await Preview(s, Input(phone: Msisdn(s.Phone), name: "SOME PAYER"));
        Assert.Equal("skipped", Step(p, "matched"));
        Assert.Contains("Auto matching is off", p.Steps.Single(x => x.Key == "matched").Message);
        var thanks = Assert.Single(p.Receipts);
        Assert.Equal("thanks", thanks.Kind);
        Assert.Equal($"Dear SOME, KSh 1,500.00 received, code {p.TransactionId}. Thank you.", thanks.Message);
    }

    [InternalSqlFact]
    public async Task RehearsalErrorLeavesNothing()
    {
        await using var s = await Begin();
        await using var db = new SqlConnection(s.Tenant);
        await db.ExecuteAsync("CREATE TRIGGER dbo.tr_sim_fail ON dbo.mpesa_billing_payment AFTER INSERT AS RAISERROR('sim fail',16,1)");
        try
        {
            var before = await Snapshot(s.Tenant);
            var p = await Preview(s, Input(account: s.SysNo));
            var failed = p.Steps.Single(x => x.State == "failed");
            Assert.True(failed.Message.Contains("sim fail"), failed.Message);
            Assert.Equal(before, await Snapshot(s.Tenant));
        }
        finally { await db.ExecuteAsync("DROP TRIGGER dbo.tr_sim_fail"); }
    }

    [InternalSqlFact]
    public async Task PreviewIsAdminOnly()
    {
        await using var s = await Begin();
        var user = await s.Host.Seed("user");
        using var client = s.Host.Client(); await s.Host.Login(client, user); await TestHost.Csrf(client);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Url, Input(account: s.SysNo))).StatusCode);
    }

    [InternalSqlFact]
    public async Task PreviewValidates()
    {
        await using var s = await Begin();
        var zero = await s.Client.PostAsJsonAsync(Url, Input(account: s.SysNo) with { Amount = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        Assert.Contains("Amount must be more than 0.", await zero.Content.ReadAsStringAsync());
        var mode = await s.Client.PostAsJsonAsync(Url, Input(account: s.SysNo, mode: "x"));
        Assert.Equal(HttpStatusCode.BadRequest, mode.StatusCode);
        Assert.Contains("Mode: paybill or buygoods.", await mode.Content.ReadAsStringAsync());
    }

    // Final review #1: the preview takes the billing lock before changing settings rows, in the same order as the real matcher.
    [InternalSqlFact]
    public async Task PreviewTakesBillingLockBeforeSettings()
    {
        await using var s = await Begin(autoMatch: false);
        await using var holder = new SqlConnection(s.Tenant);
        await holder.OpenAsync();
        await using var tx = holder.BeginTransaction();
        await holder.ExecuteAsync("EXEC sys.sp_getapplock @Resource=N'cristore-billing', @LockMode=N'Exclusive', @LockOwner=N'Transaction'", transaction: tx);
        var preview = s.Client.PostAsJsonAsync(Url, Input(account: s.SysNo, asIfAutoMatch: true));
        await Task.Delay(1500);
        // What MatchOne does while it holds the lock: read the settings row.
        var autoMatch = await holder.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT TOP (1) AutoMatch FROM dbo.company_details ORDER BY idcompany", transaction: tx, commandTimeout: 10));
        Assert.False(autoMatch);
        tx.Commit();
        var response = await preview;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("done", Step(await M12.Read<PaymentSimulation>(response), "matched"));
    }

    // Final review #2: rows of other payments written meanwhile are never shown as the simulated payment's.
    [InternalSqlFact]
    public async Task PreviewShowsOnlyItsOwnRows()
    {
        await using var s = await Begin(paybill: false, autoMatch: false, thanks: true);
        await using var db = new SqlConnection(s.Tenant);
        await db.ExecuteAsync("""
            CREATE TRIGGER dbo.tr_sim_other ON dbo.automation_log AFTER INSERT AS
            IF NOT EXISTS (SELECT 1 FROM inserted WHERE reference = 'TSTOTHER')
            BEGIN
                INSERT dbo.automation_log(recordedutc,kind,status,reference,message) VALUES(SYSUTCDATETIME(),'intake','done','TSTOTHER','other payment');
                INSERT dbo.payment_receipt_queue(mpesaid,transactionid,phone,message,kind,status,createdutc) VALUES(0,'TSTOTHER','254700000009','other payment','thanks','pending',SYSUTCDATETIME());
            END
            """);
        try
        {
            var p = await Preview(s, Input(phone: Msisdn(s.Phone), name: "SOME PAYER"));
            Assert.DoesNotContain(p.Log, l => l.Message == "other payment");
            Assert.DoesNotContain(p.Receipts, r => r.Message == "other payment");
            Assert.Equal("thanks", Assert.Single(p.Receipts).Kind);
            Assert.StartsWith("M-Pesa: KSh", p.Steps.Single(x => x.Key == "received").Message);
        }
        finally { await db.ExecuteAsync("DROP TRIGGER dbo.tr_sim_other"); }
    }
}
