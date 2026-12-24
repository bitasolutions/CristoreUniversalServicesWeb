using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M21: SMS a customer their system account number (single send) and <SysAcc>/<Paybill> in bulk reminders.
[Collection("Internal tenant SQL")]
public sealed class AccountNumberSmsTests(IsolatedTenantDatabases databases)
{
    private sealed class Gateway : HttpMessageHandler
    {
        public List<string> Payloads { get; } = [];
        public string Body { get; set; } = """{"responses":[{"response-code":200,"response-description":"Success"}]}""";
        public bool Unreachable { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Unreachable) throw new HttpRequestException("Synthetic network failure");
            var json = await request.Content!.ReadAsStringAsync(ct);
            lock (Payloads) Payloads.Add(json);
            return new(HttpStatusCode.OK) { Content = new StringContent(Body) };
        }
    }

    private const string Text = "Dear <Customer Name>, pay to Paybill <Paybill> account <SysAcc>.";

    private sealed record Setup(TenantApiHost Host, HttpClient Client, Gateway Gateway, int Template, int Numbered, string Account, int Plain) : IAsyncDisposable
    {
        public Task<HttpResponseMessage> Send(int id) => Client.PostAsJsonAsync($"/api/customers/{id}/send-account-number", new { });
        public async Task<AutomationLogView> LastLog() =>
            (await M12.Read<AutomationLogPage>(await Client.GetAsync("/api/automation-log?kind=account-sms&take=1"))).Items[0];
        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }

    private async Task<Setup> Start()
    {
        await M21.Reset(databases.TenantA);
        var gateway = new Gateway();
        var host = new TenantApiHost(databases) { SmsGateway = gateway };
        var user = await host.Seed("admin");
        await using var c = new SqlConnection(databases.TenantA);
        var key = new DesktopSecretProtector(TenantApiHost.SyntheticCipherKey, TenantApiHost.SyntheticCipherIv).Protect("synthetic-account-key");
        await c.ExecuteAsync("""
            DELETE dbo.tblsmssettings; INSERT dbo.tblsmssettings(apiaddress,apikey,senderid,partnerid) VALUES('https://sms.example.test/send',@key,'SENDER','1234');
            UPDATE dbo.company_details SET name='SYNTHETIC CO',contact='0700000000',UseSmsGatewayApp=0;
            DELETE dbo.tblMpesaApiAuth; INSERT dbo.tblMpesaApiAuth(Shortcode,HoCode) VALUES('600000','500000');
            DELETE dbo.TblSms WHERE messagetitle=@title;
            """, new { key, title = MessageTemplateRules.AccountNumberTitle });
        var template = await c.QuerySingleAsync<int>("INSERT dbo.TblSms(templatetype,messagetitle,template) OUTPUT inserted.id VALUES('Sms',@title,@Text)",
            new { title = MessageTemplateRules.AccountNumberTitle, Text });
        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 100);
        await c.ExecuteAsync("UPDATE dbo.customer SET name='Alice Example',smsallowed=1 WHERE account=@account", new { account });
        await c.ExecuteAsync("UPDATE dbo.company_details SET AccountPrefix='K'");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        await M12.Read<AssignNumbersResult>(await client.PostAsJsonAsync("/api/settings/automation/assign-numbers", new { }));
        var numbered = await c.QuerySingleAsync<int>("SELECT idcustomer FROM dbo.customer WHERE account=@account", new { account });
        var plainAccount = await M13.Customer(databases.TenantA, estate, 100);
        await c.ExecuteAsync("UPDATE dbo.customer SET name='Bob Example',smsallowed=1 WHERE account=@plainAccount", new { plainAccount });
        var plain = await c.QuerySingleAsync<int>("SELECT idcustomer FROM dbo.customer WHERE account=@plainAccount", new { plainAccount });
        return new(host, client, gateway, template, numbered, account, plain);
    }

    [InternalSqlFact]
    public async Task SingleSendUsesTheTemplatePaybillAndNumberAndIsLogged()
    {
        await using var s = await Start();
        try
        {
            await using var db = new SqlConnection(databases.TenantA);
            var number = await db.QuerySingleAsync<string>("SELECT SystemAccountNo FROM dbo.customer WHERE idcustomer=@Numbered", new { s.Numbered });
            var result = await M12.Read<AccountNumberSmsResult>(await s.Send(s.Numbered));
            Assert.True(result.Sent);
            Assert.Equal($"Dear Alice, pay to Paybill 600000 account {number}.", result.Message);
            var payload = JsonDocument.Parse(Assert.Single(s.Gateway.Payloads)).RootElement;
            Assert.Equal(result.Message, payload.GetProperty("message").GetString());
            var log = await s.LastLog();
            Assert.Equal(("done", s.Numbered, MessageTemplateRules.AccountNumberTitle), (log.Status, log.CustomerId, log.Reference));
            Assert.Equal("Alice Example", log.CustomerName);

            await db.ExecuteAsync("UPDATE dbo.tblMpesaApiAuth SET Shortcode=NULL");
            Assert.Contains("Paybill 500000", (await M12.Read<AccountNumberSmsResult>(await s.Send(s.Numbered))).Message);
        }
        finally { await M21.Reset(databases.TenantA); }
    }

    [InternalSqlFact]
    public async Task RefusalsSendNothingAndAreLoggedAsSkipped()
    {
        await using var s = await Start();
        try
        {
            await using var db = new SqlConnection(databases.TenantA);
            async Task Refused(int id, string reason)
            {
                var r = await s.Send(id);
                Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
                Assert.Contains(reason, await r.Content.ReadAsStringAsync());
                var log = await s.LastLog();
                Assert.Equal(("skipped", id), (log.Status, log.CustomerId)); Assert.Contains(reason, log.Message);
            }
            await Refused(s.Plain, "Assign system account numbers first.");
            await db.ExecuteAsync("UPDATE dbo.customer SET smsallowed=0 WHERE idcustomer=@Numbered", new { s.Numbered });
            await Refused(s.Numbered, "SMS is not allowed for this customer.");
            await db.ExecuteAsync("UPDATE dbo.customer SET smsallowed=1 WHERE idcustomer=@Numbered; UPDATE dbo.TblSms SET messagetitle='OTHER' WHERE id=@Template", new { s.Numbered, s.Template });
            await Refused(s.Numbered, "Create an SMS template titled ACCOUNT NUMBER.");
            Assert.Equal(HttpStatusCode.NotFound, (await s.Send(int.MaxValue)).StatusCode);
            Assert.Empty(s.Gateway.Payloads);
        }
        finally { await M21.Reset(databases.TenantA); }
    }

    [InternalSqlFact]
    public async Task GatewayFailureIsLoggedAsFailed()
    {
        await using var s = await Start();
        try
        {
            s.Gateway.Body = """{"responses":[{"response-code":1006,"response-description":"Invalid credentials"}]}""";
            var result = await M12.Read<AccountNumberSmsResult>(await s.Send(s.Numbered));
            Assert.False(result.Sent);
            Assert.Equal("failed", (await s.LastLog()).Status);
        }
        finally { await M21.Reset(databases.TenantA); }
    }

    [InternalSqlFact]
    public async Task UnknownGatewayOutcomeSaysCheckBeforeResendingAndSenderErrorsAreLogged()
    {
        await using var s = await Start();
        try
        {
            s.Gateway.Unreachable = true;
            var unknown = await M12.Read<AccountNumberSmsResult>(await s.Send(s.Numbered));
            Assert.False(unknown.Sent); Assert.Contains("check before sending again", unknown.Description);
            Assert.Contains("check before sending again", (await s.LastLog()).Message);

            await using var db = new SqlConnection(databases.TenantA);
            await db.ExecuteAsync("UPDATE dbo.tblsmssettings SET apikey='not-a-protected-key'");
            Assert.Equal(HttpStatusCode.BadRequest, (await s.Send(s.Numbered)).StatusCode);
            var log = await s.LastLog();
            Assert.Equal("failed", log.Status); Assert.Contains("could not be opened", log.Message);
        }
        finally { await M21.Reset(databases.TenantA); }
    }

    [InternalSqlFact]
    public async Task BulkReminderPreviewRendersEachCustomersOwnNumberAndFlagsCustomersWithout()
    {
        await using var s = await Start();
        try
        {
            await using var db = new SqlConnection(databases.TenantA);
            var number = await db.QuerySingleAsync<string>("SELECT SystemAccountNo FROM dbo.customer WHERE idcustomer=@Numbered", new { s.Numbered });
            var preview = await M12.Read<SmsReminderPreview>(await s.Client.PostAsJsonAsync("/api/sms-reminders/preview",
                new SmsReminderInput(s.Template, [], CustomerIds: [s.Numbered, s.Plain])));
            var numbered = preview.Items.Single(x => x.CustomerId == s.Numbered);
            Assert.True(numbered.Eligible, numbered.Reason);
            Assert.Equal($"Dear Alice, pay to Paybill 600000 account {number}.", numbered.Message);
            var plain = preview.Items.Single(x => x.CustomerId == s.Plain);
            Assert.False(plain.Eligible); Assert.Contains("placeholder", plain.Reason);
        }
        finally { await M21.Reset(databases.TenantA); }
    }

    [Fact]
    public void RenderLeavesSysAccAndPaybillWhenMissing()
    {
        Assert.Equal("K7 600000", SmsReminderRules.Render("<SysAcc> <Paybill>", "A", 0, "CO", "07", 0, new(2026, 1, 1), "K7", "600000"));
        Assert.Equal("<SysAcc> <Paybill>", SmsReminderRules.Render("<SysAcc> <Paybill>", "A", 0, "CO", "07", 0, new(2026, 1, 1)));
    }
}
