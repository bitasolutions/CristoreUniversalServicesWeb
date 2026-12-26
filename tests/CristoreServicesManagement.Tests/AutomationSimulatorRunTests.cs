using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M26: reminder preview, Pull now, and real test runs. The simulator exists only in Development (tests: Simulator:Enabled);
// a real payment needs no allowlist, Run reminders now still needs the database in Simulator:RealRunDatabases.
[Collection("Internal tenant SQL")]
public sealed class AutomationSimulatorRunTests(IsolatedTenantDatabases databases)
{
    private const string Refused = "Run reminders now is only allowed on test databases.";

    private Dictionary<string, string> RealRun(string? database = null) => new()
    {
        ["Simulator:RealRunDatabases:0"] = database ?? new SqlConnectionStringBuilder(databases.TenantA).InitialCatalog.ToUpperInvariant()
    };

    private static async Task<int> Count(string tenant, string sql) { await using var db = new SqlConnection(tenant); return await db.ExecuteScalarAsync<int>(sql); }

    private const string Untouched = "SELECT (SELECT COUNT(*) FROM dbo.sms_reminder_batch) * 1000000 + (SELECT COUNT(*) FROM dbo.monthly_reminder_run) * 1000 + (SELECT COUNT(*) FROM dbo.automation_log)";

    [InternalSqlFact]
    public async Task ReminderPreviewLeavesNothing()
    {
        await using var h = await MonthlyReminderTests.Begin(databases);
        await h.Customer(); await h.Customer(); await h.Customer(paidUp: true);
        var before = await Count(h.Tenant, Untouched);
        var p = await M12.Read<MonthlyReminderPreview>(await h.Client.GetAsync($"/api/automation/simulate/reminders?templateId={h.TemplateId}"));
        Assert.False(p.Enabled);
        Assert.Null(p.BlockedReason);
        Assert.Equal(2, p.Owing);
        Assert.Equal(2, p.Rows.Count);
        Assert.Equal(2, p.Eligible + p.Skipped);
        Assert.All(p.Rows, r => Assert.Equal("Dear BILLING, balance 300.00.", r.Message));
        Assert.Equal(before, await Count(h.Tenant, Untouched));
    }

    [InternalSqlFact]
    public async Task ReminderPreviewWithoutTemplate()
    {
        await using var h = await MonthlyReminderTests.Begin(databases);
        await h.Customer();
        var none = await M12.Read<MonthlyReminderPreview>(await h.Client.GetAsync("/api/automation/simulate/reminders"));
        Assert.Equal("Choose the SMS template for monthly reminders.", none.BlockedReason);
        Assert.Empty(none.Rows);
        var chosen = await M12.Read<MonthlyReminderPreview>(await h.Client.GetAsync($"/api/automation/simulate/reminders?templateId={h.TemplateId}"));
        Assert.Single(chosen.Rows);
    }

    [InternalSqlFact]
    public async Task RemindersRefusedOffAllowlist()
    {
        await using var h = await MonthlyReminderTests.Begin(databases, settings: RealRun("OtherDb"));
        await h.Customer();
        await h.Save(day: 20);
        var response = await h.Client.PostAsync("/api/automation/simulate/real-run/reminders", null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains(Refused, await response.Content.ReadAsStringAsync());
        Assert.Equal(0, await h.Count("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE automatic=1"));
        var status = await M12.Read<RealRunStatus>(await h.Client.GetAsync("/api/automation/simulate/real-run"));
        Assert.True(status.Allowed);
        Assert.False(status.RemindersAllowed);
    }

    [InternalSqlFact]
    public async Task RealRunAllowedWithoutAllowlist()
    {
        await using var s = await AutoMatchTests.Start(databases);
        var status = await M12.Read<RealRunStatus>(await s.Client.GetAsync("/api/automation/simulate/real-run"));
        Assert.True(status.Allowed);
        Assert.False(status.RemindersAllowed);
        var queued = await M12.Read<TestPaymentQueued>(await s.Client.PostAsJsonAsync("/api/automation/simulate/real-run/payment",
            new SimulatedPaymentInput("buygoods", 1500m, null, null, s.SysNo, new DateTime(2032, 3, 10, 9, 30, 0), true, true, "0711000111")));
        Assert.Matches("^SIM[A-Z0-9]{7}$", queued.TransactionId);
        await s.Drain();
        var real = await AutoMatchTests.Result(s.Tenant, queued.TransactionId);
        Assert.Equal((1, s.Account), (real.Status, real.Account));
        Assert.Equal(1, await Count(s.Tenant, $"SELECT COUNT(*) FROM app.AuditEvents WHERE Action='SimulatedPayment' AND Details LIKE '%{queued.TransactionId}%'"));
        Assert.Equal(1, await Count(s.Tenant, $"SELECT COUNT(*) FROM dbo.simulated_payment WHERE transactionid='{queued.TransactionId}' AND smsphone='254711000111'"));
    }

    [InternalSqlFact]
    public async Task SimulatorOffMapsNothing()
    {
        await using var s = await AutoMatchTests.Start(databases, settings: new Dictionary<string, string> { ["Simulator:Enabled"] = "false" });
        var input = new SimulatedPaymentInput(null, 1500m, null, null, s.SysNo, null, false, false, "0711000111");
        var scenario = new ScenarioInput("paybill", false, false, "0711000111");
        foreach (var response in new[]
        {
            await s.Client.GetAsync("/api/automation/simulate/available"),
            await s.Client.PostAsJsonAsync("/api/automation/simulate/payment", input),
            await s.Client.PostAsJsonAsync("/api/automation/simulate/scenarios", scenario),
            await s.Client.GetAsync("/api/automation/simulate/reminders"),
            await s.Client.PostAsync("/api/automation/pull-now", null),
            await s.Client.GetAsync("/api/automation/simulate/real-run"),
            await s.Client.PostAsJsonAsync("/api/automation/simulate/real-run/payment", input),
            await s.Client.PostAsJsonAsync("/api/automation/simulate/real-run/scenarios", scenario),
            await s.Client.GetAsync("/api/automation/simulate/real-run/status?ids=SIMAAAAAAA"),
            await s.Client.PostAsync("/api/automation/simulate/real-run/undo", null),
            await s.Client.PostAsync("/api/automation/simulate/real-run/reminders", null)
        })
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [InternalSqlFact]
    public async Task RunNowTwiceQueuesOnce()
    {
        await using var h = await MonthlyReminderTests.Begin(databases, settings: RealRun());
        await h.Customer();
        await h.Save(day: 20);
        var audits = await h.Count("SELECT COUNT(*) FROM app.AuditEvents WHERE Action='SimulatedReminderRun'");
        var first = await M12.Read<ReminderRunNowResult>(await h.Client.PostAsync("/api/automation/simulate/real-run/reminders", null));
        Assert.Equal(("started", "Monthly reminders queued."), (first.Outcome, first.Message));
        Assert.Equal(1, await h.Count("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE automatic=1"));
        var second = await M12.Read<ReminderRunNowResult>(await h.Client.PostAsync("/api/automation/simulate/real-run/reminders", null));
        Assert.Equal(("already-ran", "This month's reminders already ran."), (second.Outcome, second.Message));
        Assert.Equal(1, await h.Count("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE automatic=1"));
        Assert.Equal(audits + 2, await h.Count("SELECT COUNT(*) FROM app.AuditEvents WHERE Action='SimulatedReminderRun'"));
    }

    [InternalSqlFact]
    public async Task RunNowWhenOff()
    {
        await using var h = await MonthlyReminderTests.Begin(databases, settings: RealRun());
        await h.Customer();
        var result = await M12.Read<ReminderRunNowResult>(await h.Client.PostAsync("/api/automation/simulate/real-run/reminders", null));
        Assert.Equal(("off", "Monthly reminders are off."), (result.Outcome, result.Message));
        Assert.Equal(0, await h.Count("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE automatic=1"));
    }

    [InternalSqlFact]
    public async Task PullNowIsAdminOnly()
    {
        await M22.Clear(databases.TenantA); await M22.Clear(databases.TenantB);
        var protector = new DesktopSecretProtector(TenantApiHost.SyntheticCipherKey, TenantApiHost.SyntheticCipherIv);
        await using (var c = new SqlConnection(databases.TenantA))
            await c.ExecuteAsync("""
                DELETE dbo.tblMpesaApiAuth;
                INSERT dbo.tblMpesaApiAuth([Key], Secret, Shortcode, HoCode, PullEnabled) VALUES(@key, @secret, '600100', '500999', 1);
                """, new { key = protector.Protect("synthetic-consumer-key"), secret = protector.Protect("synthetic-consumer-secret") });
        await using var host = new TenantApiHost(databases) { MpesaGateway = new PaymentPullTests.Safaricom() };
        var user = await host.Seed("user");
        using (var client = host.Client())
        {
            await host.Login(client, user); await TestHost.Csrf(client);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/automation/pull-now", null)).StatusCode);
        }
        var admin = await host.Seed("admin");
        using var adminClient = host.Client(); await host.Login(adminClient, admin); await TestHost.Csrf(adminClient);
        var pulled = await M12.Read<PullNowResult>(await adminClient.PostAsync("/api/automation/pull-now", null));
        Assert.Equal(2, pulled.Fetched);
    }
}
