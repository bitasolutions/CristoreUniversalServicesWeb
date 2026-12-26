using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Tests.AutoMatchTests;

namespace CristoreServicesManagement.Tests;

// M26 addition (owner, 26 December 2026): simulated payments saved for real in Development, every SMS for them sent to the number
// the owner enters, followed by a status call and undone with "Undo simulated payments".
[Collection("Internal tenant SQL")]
public sealed class SimulatorRealSaveTests(IsolatedTenantDatabases databases)
{
    private const string SmsTo = "0711000222";
    private const string Redirected = "254711000222";
    private const string ReceiptText = "Dear <Customer Name>, KSh <Paid> received for <Month>, code <Code>. Balance <Bal>.";

    private async Task<S> Begin(bool autoMatch = true)
    {
        var s = await Start(databases, paybill: true, autoMatch: autoMatch);
        await using var db = new SqlConnection(s.Tenant);
        await db.ExecuteAsync("""
            UPDATE dbo.company_details SET name='SYNTHETIC CO',contact='0700000000',SendPaymentReceipt=1;
            DELETE dbo.TblSms WHERE messagetitle=@receipt;
            INSERT dbo.TblSms(templatetype,messagetitle,template) VALUES('Sms',@receipt,@ReceiptText);
            UPDATE dbo.simulated_payment SET undoneutc=SYSUTCDATETIME() WHERE undoneutc IS NULL;
            """, new { receipt = MessageTemplateRules.PaymentReceiptTitle, ReceiptText });
        return s;
    }

    private static async Task<string> Queue(S s, string? account, string? phone = null, string? smsTo = SmsTo)
    {
        var response = await s.Client.PostAsJsonAsync("/api/automation/simulate/real-run/payment",
            new SimulatedPaymentInput(null, 1500m, phone, "JANE DOE", account, new DateTime(2032, 3, 10, 9, 30, 0), false, false, smsTo));
        return (await M12.Read<TestPaymentQueued>(response)).TransactionId;
    }

    private static async Task<T> Scalar<T>(string tenant, string sql, object? args = null) { await using var db = new SqlConnection(tenant); return (await db.ExecuteScalarAsync<T>(sql, args))!; }

    [InternalSqlFact]
    public async Task RealPaymentSmsGoesToEnteredNumber()
    {
        await using var s = await Begin();
        var simulated = await Queue(s, s.SysNo);
        var real = Code();
        await s.Pay(Body(real, s.SysNo, Msisdn(s.Phone)));
        await s.Drain();
        Assert.Equal(Redirected, await Scalar<string>(s.Tenant, "SELECT phone FROM dbo.payment_receipt_queue WHERE transactionid=@simulated", new { simulated }));
        Assert.Contains(simulated, await Scalar<string>(s.Tenant, "SELECT message FROM dbo.payment_receipt_queue WHERE transactionid=@simulated", new { simulated }));
        // A real payment's receipt still goes to the customer.
        Assert.Equal(SettingsRules.KenyanMobile(s.Phone), await Scalar<string>(s.Tenant, "SELECT phone FROM dbo.payment_receipt_queue WHERE transactionid=@real", new { real }));
    }

    [InternalSqlFact]
    public async Task RealRunNeedsSmsNumber()
    {
        await using var s = await Begin();
        var inbox = await Scalar<int>(s.Tenant, "SELECT COUNT(*) FROM dbo.payment_inbox");
        foreach (var smsTo in new string?[] { null, " ", "12345" })
        {
            var response = await s.Client.PostAsJsonAsync("/api/automation/simulate/real-run/payment",
                new SimulatedPaymentInput(null, 1500m, null, null, s.SysNo, null, false, false, smsTo));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("Enter the number to send the SMS to.", await response.Content.ReadAsStringAsync());
            var scenarios = await s.Client.PostAsJsonAsync("/api/automation/simulate/real-run/scenarios", new ScenarioInput("paybill", false, false, smsTo));
            Assert.Equal(HttpStatusCode.BadRequest, scenarios.StatusCode);
        }
        Assert.Equal(inbox, await Scalar<int>(s.Tenant, "SELECT COUNT(*) FROM dbo.payment_inbox"));
    }

    [InternalSqlFact]
    public async Task RealScenariosQueueFiveAndReportStatus()
    {
        await using var s = await Begin();
        for (var i = 0; i < 4; i++) await s.Payer($"TSTR{Random.Shared.Next(100000, 999999)}", null, NewPhone(), null, januaryPaid: 0);
        var run = await M12.Read<ScenarioQueued>(await s.Client.PostAsJsonAsync("/api/automation/simulate/real-run/scenarios", new ScenarioInput("paybill", true, true, SmsTo)));
        Assert.Equal(["Exact", "More", "Less", "Another way", "No match"], run.Items.Select(i => i.Case));
        Assert.All(run.Items, i => Assert.Matches("^SIM[A-Z0-9]{7}$", i.TransactionId));
        Assert.All(run.Items, i => Assert.Equal(SmsTo, i.Input.SmsTo));
        Assert.Equal(5, await Scalar<int>(s.Tenant, "SELECT COUNT(*) FROM dbo.simulated_payment WHERE transactionid IN @ids AND smsphone=@Redirected AND scenario IS NOT NULL",
            new { ids = run.Items.Select(i => i.TransactionId).ToArray(), Redirected }));
        await s.Drain();
        var ids = string.Join(',', run.Items.Select(i => i.TransactionId));
        var status = await M12.Read<List<SimulatedPaymentStatus>>(await s.Client.GetAsync($"/api/automation/simulate/real-run/status?ids={ids}"));
        Assert.Equal(run.Items.Select(i => i.TransactionId), status.Select(x => x.TransactionId));
        var exact = status[0];
        Assert.Equal("matched", exact.Stage);
        Assert.Equal(run.Items[0].Account, exact.Account);
        Assert.Equal(2032, exact.Year);
        Assert.Equal("pending", exact.ReceiptStatus);
        Assert.Equal(Redirected, exact.ReceiptPhone);
        Assert.Equal("unmatched", status[4].Stage);
        Assert.NotNull(status[4].LastLog);
    }

    [InternalSqlFact]
    public async Task UndoReversesAndDeletes()
    {
        await using var s = await Begin();
        var matched = await Queue(s, s.SysNo);
        var unmatched = await Queue(s, "NOBODY" + Random.Shared.Next(1000, 9999), Msisdn(NewPhone()));
        await s.Drain();
        Assert.Equal(1, (await Result(s.Tenant, matched)).Status);

        var undo = await M12.Read<UndoResult>(await s.Client.PostAsync("/api/automation/simulate/real-run/undo", null));
        Assert.Equal(2, undo.Undone);
        Assert.Empty(undo.Failed);
        Assert.Equal(0, undo.Pending);
        Assert.Equal(0, await Scalar<int>(s.Tenant, "SELECT COUNT(*) FROM dbo.mpesa_details WHERE transaction_number IN (@matched,@unmatched)", new { matched, unmatched }));
        Assert.Equal(2, await Scalar<int>(s.Tenant, "SELECT COUNT(*) FROM dbo.mpesa_details_deleted WHERE transaction_number IN (@matched,@unmatched)", new { matched, unmatched }));
        Assert.Equal(1, await Scalar<int>(s.Tenant, """
            SELECT COUNT(*) FROM dbo.regular_payment p JOIN dbo.regular_payment_reversal r ON r.paymentid=p.id
            WHERE p.reference=@matched AND r.reason='Simulated payment undone'
            """, new { matched }));
        Assert.Equal(2, await Scalar<int>(s.Tenant, "SELECT COUNT(*) FROM dbo.simulated_payment WHERE transactionid IN (@matched,@unmatched) AND undoneutc IS NOT NULL", new { matched, unmatched }));

        var again = await M12.Read<UndoResult>(await s.Client.PostAsync("/api/automation/simulate/real-run/undo", null));
        Assert.Equal((0, 0), (again.Undone, again.Failed.Count));
    }
}
