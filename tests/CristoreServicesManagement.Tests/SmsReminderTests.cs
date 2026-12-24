using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using CristoreServicesManagement.Infrastructure.SqlServer;
using CristoreServicesManagement.Api.Messaging;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace CristoreServicesManagement.Tests;

[Collection("Internal tenant SQL")]
public sealed class SmsReminderTests(IsolatedTenantDatabases databases)
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Instant { get; set; } = new(2026, 8, 29, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Instant;
    }
    private sealed class Gateway : HttpMessageHandler
    {
        public List<string> Payloads { get; } = [];
        public string Body { get; set; } = """{"responses":[{"response-code":200,"response-description":"Success"}]}""";
        public bool Timeout { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var json = await request.Content!.ReadAsStringAsync(ct);
            lock (Payloads) Payloads.Add(json);
            if (Timeout) throw new TaskCanceledException("Synthetic timeout");
            return new(HttpStatusCode.OK) { Content = new StringContent(Body) };
        }
    }
    private sealed record Setup(TenantApiHost Host, HttpClient Client, Gateway Gateway, Clock Clock, int Template, string Account, int Row, string Phone) : IAsyncDisposable
    {
        public SmsReminderInput Selection => new(Template, [Row]);
        public async Task<SmsReminderPreview> Preview(SmsReminderInput? selection = null) => await M12.Read<SmsReminderPreview>(await Client.PostAsJsonAsync("/api/sms-reminders/preview", selection ?? Selection));
        public async Task<SmsReminderBatch> Create() { var p = await Preview(); return await M12.Read<SmsReminderBatch>(await Client.PostAsJsonAsync("/api/sms-reminders/batches", new SmsReminderCreate(Guid.NewGuid(), p.Version, Selection))); }
        public async Task<SmsReminderBatch> Next(Guid id) => await M12.Read<SmsReminderBatch>(await Client.PostAsJsonAsync($"/api/sms-reminders/batches/{id}/send-next", new { }));
        public async Task<SmsReminderBatch> Read(Guid id) => await M12.Read<SmsReminderBatch>(await Client.GetAsync($"/api/sms-reminders/batches/{id}"));
        public Task<int> Drain(Guid tenant) => Host.Services.GetRequiredService<SmsReminderQueue>().DrainTenant(tenant, CancellationToken.None);
        public int Sent(SmsReminderBatch b) { lock (Gateway.Payloads) return Gateway.Payloads.Count(p => b.Items.Any(i => i.Mobile is { } m && p.Contains(m))); }
        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }
    private async Task<Setup> Start(params string[] grants)
    {
        var gateway = new Gateway(); var clock = new Clock();
        var host = new TenantApiHost(databases) { SmsGateway = gateway, Clock = clock };
        var user = await host.Seed(grants.Length == 0 ? "admin" : IsolatedTenantDatabases.NoPermissionRole);
        await using var c = new SqlConnection(databases.TenantA);
        foreach (var p in grants) await c.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,@p)", new { user.Id, p });
        var key = new DesktopSecretProtector(TenantApiHost.SyntheticCipherKey, TenantApiHost.SyntheticCipherIv).Protect("synthetic-reminder-key");
        await c.ExecuteAsync("DELETE dbo.tblsmssettings; INSERT dbo.tblsmssettings(apiaddress,apikey,senderid,partnerid) VALUES('https://sms.example.test/send',@key,'SENDER','1234'); UPDATE dbo.company_details SET name='SYNTHETIC CO',contact='0700000000',UseSmsGatewayApp=0", new { key });
        var template = await c.QuerySingleAsync<int>("INSERT dbo.TblSms(templatetype,messagetitle,template) OUTPUT inserted.id VALUES('Sms','REMINDER','Hi <Customer Name>, <Bal> due. <Name> <Tel> <Paid> <Month>')");
        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 100);
        await c.ExecuteAsync("UPDATE dbo.customer SET name='Alice Example',smsallowed=1 WHERE account=@account", new { account });
        var row = await M13.Row(databases.TenantA, account, 2026, 100, 50, 100);
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return new(host, client, gateway, clock, template, account, row, await c.ExecuteScalarAsync<string>("SELECT contact1 FROM dbo.customer WHERE account=@account", new { account }) ?? "");
    }
    [Fact]
    public void RenderingIsSinglePassAndCountsGsmExtensionsAndUnicodeWithoutTruncation()
    {
        Assert.Equal("Alice 1,234.50 CO 07 10.00 August", SmsReminderRules.Render("<Customer Name> <Bal> <Name> <Tel> <Paid> <Month>", "Alice Example", 1234.5m, "CO", "07", 10, new(2026, 8, 29)));
        Assert.Equal("<Tel>", SmsReminderRules.Render("<Name>", "A", 0, "<Tel>", "07", 0, new(2026, 1, 1)));
        Assert.Equal(("GSM-7", 160, 160, (string?)null), SmsReminderRules.Measure(new string('^', 80)));
        Assert.NotNull(SmsReminderRules.Measure(new string('^', 81)).Error);
        Assert.Equal(("Unicode", 70, 70, (string?)null), SmsReminderRules.Measure(new string('漢', 70)));
        Assert.NotNull(SmsReminderRules.Measure(new string('漢', 71)).Error);
        Assert.NotNull(SmsReminderRules.Measure("<Unknown>").Error);
    }
    [InternalSqlFact]
    public async Task PreviewUsesApprovedBalanceAndMakesNoWritesThenPostsExactDesktopPayloadOnce()
    {
        await using var s = await Start(); await using var db = new SqlConnection(databases.TenantA);
        var before = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.sms_reminder_batch");
        var p = await s.Preview(); var recipient = Assert.Single(p.Items);
        Assert.True(recipient.Eligible); Assert.Null(p.BlockedReason); Assert.Equal(750m, recipient.Balance);
        Assert.Equal("Hi Alice, 750.00 due. SYNTHETIC CO 0700000000 100.00 August", recipient.Message);
        Assert.Equal(SettingsRules.KenyanMobile(s.Phone), recipient.Mobile); Assert.Equal(2026, p.Year);
        Assert.Equal(before, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.sms_reminder_batch")); Assert.Empty(s.Gateway.Payloads);
        var request = new SmsReminderCreate(Guid.NewGuid(), p.Version, s.Selection);
        var batch = await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", request));
        Assert.Equal("Pending", Assert.Single(batch.Items).State);
        var replay = await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", request)); Assert.Equal(batch.Id, replay.Id);
        var results = await Task.WhenAll(s.Next(batch.Id), s.Next(batch.Id));
        var sent = await s.Next(batch.Id); Assert.Equal("Accepted", Assert.Single(sent.Items).State);
        var payload = JsonDocument.Parse(Assert.Single(s.Gateway.Payloads)).RootElement;
        Assert.Equal(recipient.Message, payload.GetProperty("message").GetString()); Assert.Equal(recipient.Mobile, payload.GetProperty("mobile").GetString());
        Assert.Equal("synthetic-reminder-key", payload.GetProperty("apikey").GetString()); Assert.Equal("1234", payload.GetProperty("partnerID").GetString()); Assert.Equal("SENDER", payload.GetProperty("shortcode").GetString());
        Assert.DoesNotContain("synthetic-reminder-key", JsonSerializer.Serialize(sent));
        var details = await db.QueryAsync<string>("SELECT Details FROM app.AuditEvents WHERE Action='SmsReminderCreated'"); Assert.All(details, x => Assert.DoesNotContain("synthetic-reminder-key", x));
        var history = await M12.Read<SmsReminderHistory>(await s.Client.GetAsync("/api/sms-reminders/batches?take=100")); Assert.Contains(history.Items, x => x.Id == batch.Id && x.Accepted == 1 && x.Pending == 0);
    }
    [InternalSqlFact]
    public async Task ConsentInvalidPhonesOldYearDuplicateAccountsAndOverlongMessagesAreExcluded()
    {
        await using var s = await Start(); await using var db = new SqlConnection(databases.TenantA);
        async Task Reason(string sql, string contains) { await db.ExecuteAsync(sql, new { account = s.Account, phone = s.Phone }); var row = Assert.Single((await s.Preview()).Items); Assert.False(row.Eligible); Assert.Contains(contains, row.Reason); }
        await Reason("UPDATE dbo.customer SET smsallowed=0 WHERE account=@account", "allowed");
        await Reason("UPDATE dbo.customer SET smsallowed=1,contact1='12345' WHERE account=@account", "mobile");
        await Reason("UPDATE dbo.customer SET contact1=@phone,status='InActive' WHERE account=@account", "inactive");
        await db.ExecuteAsync("UPDATE dbo.customer SET status='Active' WHERE account=@account", new { account = s.Account });
        var old = await M13.Row(databases.TenantA, s.Account, 2025, 100, 500, 0);
        Assert.Contains("current", Assert.Single((await s.Preview(new(s.Template, [old]))).Items).Reason);
        await db.ExecuteAsync("UPDATE dbo.TblSms SET template=@text WHERE id=@id", new { text = new string('^', 81), id = s.Template });
        Assert.Contains("exceeds", Assert.Single((await s.Preview()).Items).Reason);
        await M13.Row(databases.TenantA, s.Account, 2026, 100, 50, 0);
        Assert.Contains("Duplicate", Assert.Single((await s.Preview()).Items).Reason); Assert.Empty(s.Gateway.Payloads);
    }
    [InternalSqlFact]
    public async Task DuplicateNormalizedPhonesBlockBothSelectedRows()
    {
        await using var s = await Start(); var estate = await M13.Estate(databases.TenantA);
        var other = await M13.Customer(databases.TenantA, estate, 100); var row = await M13.Row(databases.TenantA, other, 2026, 100, 0, 0);
        await using var db = new SqlConnection(databases.TenantA); await db.ExecuteAsync("UPDATE dbo.customer SET contact1=@phone,smsallowed=1 WHERE account=@other", new { other, phone = s.Phone[1..] });
        var p = await s.Preview(new(s.Template, [s.Row, row])); Assert.All(p.Items, x => { Assert.False(x.Eligible); Assert.Contains("more than once", x.Reason); });
    }
    [InternalSqlFact]
    public async Task CreateRejectsStaleBalancesTemplateCompanyAndGatewayWithoutPersistingBatch()
    {
        await using var s = await Start(); await using var db = new SqlConnection(databases.TenantA);
        foreach (var sql in new[] { "UPDATE dbo.balance SET bf=bf+1 WHERE idbalance=@row", "UPDATE dbo.TblSms SET template=template+'!' WHERE id=@template", "UPDATE dbo.company_details SET name=name+'X'", "UPDATE dbo.tblsmssettings SET senderid=senderid+'X'" })
        {
            var p = await s.Preview(); await db.ExecuteAsync(sql, new { row = s.Row, template = s.Template }); var id = Guid.NewGuid();
            Assert.Equal(HttpStatusCode.Conflict, (await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", new SmsReminderCreate(id, p.Version, s.Selection))).StatusCode);
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE id=@id", new { id }));
        }
        Assert.Empty(s.Gateway.Payloads);
    }
    [InternalSqlFact]
    public async Task PaymentThroughExistingWriterBlocksAlreadyPreviewedReminder()
    {
        await using var s = await Start(); var batch = await s.Create();
        await M12.Read<RegularPaymentView>(await RegularPaymentTests.Pay(s.Client, s.Account, 750, new(2026, 8, 29), "Cash"), HttpStatusCode.Created);
        var result = await s.Next(batch.Id); Assert.Equal("Blocked", Assert.Single(result.Items).State); Assert.Empty(s.Gateway.Payloads);
    }
    [InternalSqlFact]
    public async Task RecipientConsentTemplateOrSettingsChangesBlockBeforeHttp()
    {
        await using var s = await Start(); await using var db = new SqlConnection(databases.TenantA);
        foreach (var sql in new[] { "UPDATE dbo.customer SET contact1='0712345679' WHERE account=@account", "UPDATE dbo.TblSms SET template=template+'!' WHERE id=@template", "UPDATE dbo.company_details SET name=name+'Y'", "UPDATE dbo.tblsmssettings SET partnerid=partnerid+'X'", "UPDATE dbo.customer SET smsallowed=0 WHERE account=@account" })
        {
            var batch = await s.Create(); await db.ExecuteAsync(sql, new { account = s.Account, template = s.Template });
            Assert.Equal("Blocked", Assert.Single((await s.Next(batch.Id)).Items).State);
        }
        Assert.Empty(s.Gateway.Payloads);
    }
    [InternalSqlFact]
    public async Task ExpiryAndNairobiNewYearBlockPendingMessages()
    {
        // Queued lists stay valid for the business day (EAT) they were confirmed on; the next day blocks what is left.
        await using var s = await Start(); var expired = await s.Create(); s.Clock.Instant = new(2026, 8, 29, 21, 1, 0, TimeSpan.Zero); await s.Host.Login(s.Client, await s.Host.Seed("admin")); await TestHost.Csrf(s.Client);
        Assert.Equal("Blocked", Assert.Single((await s.Next(expired.Id)).Items).State);
        s.Clock.Instant = new(2026, 12, 31, 20, 59, 0, TimeSpan.Zero);
        await s.Host.Login(s.Client, await s.Host.Seed("admin")); await TestHost.Csrf(s.Client); var oldYear = await s.Create();
        s.Clock.Instant = s.Clock.Instant.AddMinutes(2); Assert.Equal("Blocked", Assert.Single((await s.Next(oldYear.Id)).Items).State); Assert.Empty(s.Gateway.Payloads);
    }
    [InternalSqlFact]
    public async Task RejectedMalformedAndTimedOutResponsesAreNeverRetriedAndProviderTextIsNotExposed()
    {
        await using var s = await Start();
        s.Gateway.Body = """{"responses":[{"response-code":"1006","response-description":"synthetic-reminder-key"}]}""";
        var rejected = await s.Next((await s.Create()).Id); Assert.Equal("Rejected", Assert.Single(rejected.Items).State);
        Assert.DoesNotContain("synthetic-reminder-key", JsonSerializer.Serialize(rejected)); await s.Next(rejected.Id); Assert.Single(s.Gateway.Payloads);
        s.Gateway.Body = "<html>unavailable</html>"; var malformed = await s.Next((await s.Create()).Id); Assert.Equal("Unknown", Assert.Single(malformed.Items).State); await s.Next(malformed.Id); Assert.Equal(2, s.Gateway.Payloads.Count);
        s.Gateway.Timeout = true; var timeout = await s.Next((await s.Create()).Id); Assert.Equal("Unknown", Assert.Single(timeout.Items).State); await s.Next(timeout.Id); Assert.Equal(3, s.Gateway.Payloads.Count);
    }
    [InternalSqlFact]
    public async Task InterruptedOutcomeWriteLeavesDurableClaimAndCannotResend()
    {
        await using var s = await Start(); var batch = await s.Create(); await using var db = new SqlConnection(databases.TenantA);
        var trigger = "internal_reminder_" + Guid.NewGuid().ToString("N")[..8];
        await db.ExecuteAsync($"CREATE TRIGGER dbo.{trigger} ON dbo.sms_reminder_item AFTER UPDATE AS IF EXISTS(SELECT 1 FROM inserted WHERE batchid='{batch.Id}' AND state='Accepted') BEGIN RAISERROR('Synthetic outcome write failure',16,1); ROLLBACK TRANSACTION; END");
        try { Assert.Equal(HttpStatusCode.InternalServerError, (await s.Client.PostAsJsonAsync($"/api/sms-reminders/batches/{batch.Id}/send-next", new { })).StatusCode); }
        finally { await db.ExecuteAsync($"DISABLE TRIGGER dbo.{trigger} ON dbo.sms_reminder_item"); } // preserve the synthetic trigger, no object drops
        var result = await s.Next(batch.Id); Assert.Equal("Dispatching", Assert.Single(result.Items).State); Assert.Single(s.Gateway.Payloads);
    }
    [InternalSqlFact]
    public async Task PermissionsCsrfOwnershipAdminAndTenantBoundariesAreEnforced()
    {
        await using var s = await Start("billing.read", "messages.read", "messages.send"); var batch = await s.Create();
        var other = await s.Host.Seed(IsolatedTenantDatabases.NoPermissionRole, mirror: true);
        await using var db = new SqlConnection(databases.TenantA);
        foreach (var tenant in new[] { databases.TenantA, databases.TenantB }) { await using var c = new SqlConnection(tenant); foreach (var grant in new[] { "billing.read", "messages.read", "messages.send" }) await c.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,@grant)", new { other.Id, grant }); }
        using var client = s.Host.Client(); await s.Host.Login(client, other); await TestHost.Csrf(client);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/sms-reminders/batches/{batch.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/api/sms-reminders/batches/{batch.Id}/send-next", new { })).StatusCode);
        using var clientB = s.Host.Client(); await s.Host.Login(clientB, other, "tenant-b"); await TestHost.Csrf(clientB);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/sms-reminders/batches/{batch.Id}")).StatusCode);
        var admin = await s.Host.Seed("admin"); using var adminClient = s.Host.Client(); await s.Host.Login(adminClient, admin); await TestHost.Csrf(adminClient);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync($"/api/sms-reminders/batches/{batch.Id}")).StatusCode);
        adminClient.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PostAsJsonAsync("/api/sms-reminders/preview", s.Selection)).StatusCode);
        await using var reader = await Start("billing.read", "messages.read"); var p = await reader.Preview();
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.Client.PostAsJsonAsync("/api/sms-reminders/batches", new SmsReminderCreate(Guid.NewGuid(), p.Version, reader.Selection))).StatusCode);
        await using var billingOnly = await Start("billing.read"); Assert.Equal(HttpStatusCode.Forbidden, (await billingOnly.Client.PostAsJsonAsync("/api/sms-reminders/preview", billingOnly.Selection)).StatusCode);
        Assert.Empty(s.Gateway.Payloads);
    }
    [InternalSqlFact]
    public async Task UnsupportedGatewayModeAndInvalidSelectionCannotCreateBatches()
    {
        await using var s = await Start(); await using var db = new SqlConnection(databases.TenantA);
        foreach (var selection in new[] { new SmsReminderInput(s.Template, []), new(s.Template, [s.Row, s.Row]), new(0, [s.Row]), new(s.Template, Enumerable.Range(1, 5001).ToArray()) })
            Assert.Equal(HttpStatusCode.BadRequest, (await s.Client.PostAsJsonAsync("/api/sms-reminders/preview", selection)).StatusCode);
        await db.ExecuteAsync("UPDATE dbo.company_details SET UseSmsGatewayApp=1");
        try {
            var p = await s.Preview(); Assert.Contains("mobile-app", p.BlockedReason);
            Assert.Equal(HttpStatusCode.BadRequest, (await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", new SmsReminderCreate(Guid.NewGuid(), p.Version, s.Selection))).StatusCode);
        } finally { await db.ExecuteAsync("UPDATE dbo.company_details SET UseSmsGatewayApp=0"); }
        Assert.Empty(s.Gateway.Payloads);
    }

    [InternalSqlFact]
    public async Task RuntimeCannotRewriteSnapshotsOrDeleteHistoryButCanRecordOutcomes()
    {
        await using var s = await Start(); var batch = await s.Create();
        await using var db = new SqlConnection(databases.TenantA); await db.OpenAsync();
        var probe = "ReminderProbe" + Guid.NewGuid().ToString("N")[..8];
        await db.ExecuteAsync($"CREATE USER {probe} WITHOUT LOGIN; ALTER ROLE app_runtime ADD MEMBER {probe}");
        foreach (var sql in new[] {
            "UPDATE dbo.sms_reminder_item SET message=N'tampered' WHERE batchid=@id",
            "UPDATE dbo.sms_reminder_item SET mobile='254700000000' WHERE batchid=@id",
            "UPDATE dbo.sms_reminder_item SET sourceversion='tampered' WHERE batchid=@id",
            "UPDATE dbo.sms_reminder_item SET customerid=0 WHERE batchid=@id",
            "UPDATE dbo.sms_reminder_batch SET custommessage=N'tampered' WHERE id=@id",
            "UPDATE dbo.sms_reminder_batch SET customerselection=1 WHERE id=@id",
            "UPDATE dbo.sms_reminder_batch SET actorid=0 WHERE id=@id",
            "DELETE dbo.sms_reminder_item WHERE batchid=@id", "DELETE dbo.sms_reminder_batch WHERE id=@id" })
        {
            await db.ExecuteAsync($"EXECUTE AS USER=N'{probe}'");
            try { var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(sql, new { id = batch.Id })); Assert.Contains(error.Number, new[] { 229, 230 }); }
            finally { await db.ExecuteAsync("REVERT"); }
        }
        await db.ExecuteAsync($"EXECUTE AS USER=N'{probe}'");
        try {
            Assert.Equal(1, await db.ExecuteAsync("UPDATE dbo.sms_reminder_item SET description=N'Synthetic status note' WHERE batchid=@id", new { id = batch.Id }));
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE id=@id", new { id = batch.Id }));
        } finally { await db.ExecuteAsync("REVERT"); }
    }

    [InternalSqlFact]
    public async Task ReusedRequestIdCannotChangeSelectionAndInvalidCipherBlocksBeforeHttp()
    {
        await using var s = await Start(); var p = await s.Preview();
        var input = new SmsReminderCreate(Guid.NewGuid(), p.Version, s.Selection);
        var batch = await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", input));
        Assert.Equal(HttpStatusCode.Conflict, (await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", input with { Version = "different" })).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("UPDATE dbo.tblsmssettings SET apikey='not-a-valid-saved-secret'");
        Assert.Equal("Blocked", Assert.Single((await s.Next(batch.Id)).Items).State); Assert.Empty(s.Gateway.Payloads);
        var fresh = await s.Create(); Assert.Equal("Blocked", Assert.Single((await s.Next(fresh.Id)).Items).State); Assert.Empty(s.Gateway.Payloads);
    }

    [InternalSqlFact]
    public async Task CompleteCustomerListIncludesAllStatusesConsentFlagsMissingBillingAndLocationFilters()
    {
        await using var s = await Start(); var estate = await M13.Estate(databases.TenantA);
        await using var db = new SqlConnection(databases.TenantA);
        var accounts = new List<string>();
        for (var i = 0; i < 18; i++) {
            var account = await M13.Customer(databases.TenantA, estate, 100, status: i == 0 ? "InActive" : "Active"); accounts.Add(account);
            await db.ExecuteAsync("UPDATE dbo.customer SET CustomerRd=@road,smsallowed=@sms,whatsappallowed=@wa WHERE account=@account", new { account, road = i % 2 == 0 ? "ROAD A" : "ROAD B", sms = i % 2 == 0, wa = i % 3 == 0 });
            if (i == 1) await M13.Row(databases.TenantA, account, 2025, 100, 99999, 0);
            if (i == 2) await M13.Row(databases.TenantA, account, 2026, 100, -1000, 0);
        }
        var url = $"/api/sms-reminders/customers?estateId={estate}";
        var page = await M12.Read<SmsReminderCustomers>(await s.Client.GetAsync(url));
        Assert.Equal(18, page.Items.Count); Assert.Equal(2026, page.Year);
        Assert.Contains(page.Items, x => x.Status == "InActive" && x.SmsAllowed && x.WhatsAppAllowed);
        Assert.Null(page.Items.Single(x => x.Account == accounts[1]).Balance); // no older-year fallback
        Assert.Equal(-200m, page.Items.Single(x => x.Account == accounts[2]).Balance);
        Assert.Equal(9, (await M12.Read<SmsReminderCustomers>(await s.Client.GetAsync(url + "&road=ROAD%20A"))).Items.Count);
        Assert.Equal(17, (await M12.Read<SmsReminderCustomers>(await s.Client.GetAsync(url + "&status=Active"))).Items.Count);
        Assert.Single((await M12.Read<SmsReminderCustomers>(await s.Client.GetAsync(url + "&search=" + accounts[1]))).Items);
        Assert.Equal(18, (await M12.Read<SmsReminderCustomers>(await s.Client.GetAsync(url + "&period=1"))).Items.Count);
        Assert.Contains("ROAD A", page.Roads); Assert.Contains("ROAD B", page.Roads);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Client.GetAsync(url + "&status=wrong")).StatusCode);
        Assert.Empty(s.Gateway.Payloads);
    }

    [InternalSqlFact]
    public async Task LiteralCustomMessageNeedsNoTemplateOrAnnualRowAndReplaysSafely()
    {
        await using var s = await Start(); var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 100);
        await using var db = new SqlConnection(databases.TenantA);
        var id = await db.ExecuteScalarAsync<int>("SELECT idcustomer FROM dbo.customer WHERE account=@account", new { account });
        var text = "Collection tomorrow. <Customer Name> is literal here. Thank you!";
        var selection = new SmsReminderInput(0, [], text, [id]);
        var p = await s.Preview(selection); var recipient = Assert.Single(p.Items);
        Assert.True(recipient.Eligible); Assert.Equal(text, recipient.Message); Assert.Null(recipient.Balance); Assert.Null(recipient.RowId); Assert.Equal(id, recipient.CustomerId);
        var request = new SmsReminderCreate(Guid.NewGuid(), p.Version, selection);
        var batch = await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", request));
        Assert.Null(Assert.Single(batch.Items).Balance); Assert.Null(batch.Items[0].RowId); Assert.Equal(id, batch.Items[0].CustomerId);
        var changed = request with { Selection = selection with { CustomMessage = "Changed" } };
        Assert.Equal(HttpStatusCode.Conflict, (await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", changed)).StatusCode);
        Assert.Equal(batch.Id, (await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", request))).Id);
        Assert.Equal("Accepted", Assert.Single((await s.Next(batch.Id)).Items).State);
        Assert.Equal(text, JsonDocument.Parse(Assert.Single(s.Gateway.Payloads)).RootElement.GetProperty("message").GetString());
        await s.Next(batch.Id); Assert.Single(s.Gateway.Payloads);
    }

    [InternalSqlFact]
    public async Task GeneralTemplatesAllowClearOrUnbilledCustomersButFinancialTokensRequireCurrentBilling()
    {
        await using var s = await Start(); await using var db = new SqlConnection(databases.TenantA);
        var estate = await M13.Estate(databases.TenantA);
        var unbilled = await M13.Customer(databases.TenantA, estate, 100);
        var clear = await M13.Customer(databases.TenantA, estate, 100); await M13.Row(databases.TenantA, clear, 2026, 100, -1000, 0);
        var ids = (await db.QueryAsync<int>("SELECT idcustomer FROM dbo.customer WHERE account IN @accounts ORDER BY account", new { accounts = new[] { unbilled, clear } })).ToArray();
        var selection = new SmsReminderInput(s.Template, [], null, ids);
        await db.ExecuteAsync("UPDATE dbo.TblSms SET template='Hello <Customer Name>, collection tomorrow. <Name> <Tel>' WHERE id=@Template", new { s.Template });
        var general = await s.Preview(selection); Assert.All(general.Items, x => { Assert.True(x.Eligible); Assert.DoesNotContain("<", x.Message); });
        await db.ExecuteAsync("UPDATE dbo.TblSms SET template='Balance <Bal>' WHERE id=@Template", new { s.Template });
        var debt = await s.Preview(selection); Assert.All(debt.Items, x => Assert.False(x.Eligible));
        Assert.Contains("<Bal>", debt.Items.Single(x => x.Account == unbilled).Message);
        Assert.Contains(debt.Items, x => x.Reason!.Contains("current-year")); Assert.Contains(debt.Items, x => x.Reason!.Contains("no longer owes"));
        await db.ExecuteAsync("UPDATE dbo.TblSms SET template='Paid <Paid>' WHERE id=@Template", new { s.Template });
        Assert.False((await s.Preview(selection)).Items.Single(x => x.Account == unbilled).Eligible);
    }

    [InternalSqlFact]
    public async Task CustomSelectionsRevalidateConsentAndRejectAmbiguousOrInvalidInputs()
    {
        await using var s = await Start(); await using var db = new SqlConnection(databases.TenantA);
        var id = await db.ExecuteScalarAsync<int>("SELECT idcustomer FROM dbo.customer WHERE account=@account", new { account = s.Account });
        var selection = new SmsReminderInput(0, [], "Collection tomorrow", [id]); var p = await s.Preview(selection);
        var batch = await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", new SmsReminderCreate(Guid.NewGuid(), p.Version, selection)));
        await db.ExecuteAsync("UPDATE dbo.customer SET smsallowed=0,whatsappallowed=1 WHERE account=@account", new { account = s.Account });
        Assert.Equal("Blocked", Assert.Single((await s.Next(batch.Id)).Items).State); Assert.Empty(s.Gateway.Payloads);
        var blocked = Assert.Single((await s.Preview(selection)).Items); Assert.False(blocked.SmsAllowed); Assert.True(blocked.WhatsAppAllowed); Assert.False(blocked.Eligible);
        foreach (var invalid in new[] { selection with { TemplateId = s.Template }, selection with { CustomMessage = " " }, selection with { CustomMessage = "\0" }, selection with { RowIds = [s.Row] }, selection with { CustomerIds = [id,id] } })
            Assert.Equal(HttpStatusCode.BadRequest, (await s.Client.PostAsJsonAsync("/api/sms-reminders/preview", invalid)).StatusCode);
        await using var reader = await Start("billing.read"); Assert.Equal(HttpStatusCode.Forbidden, (await reader.Client.GetAsync("/api/sms-reminders/customers")).StatusCode);
    }

    [InternalSqlFact]
    public async Task CustomerSelectionBeyondSqlParameterLimitUsesOneXmlParameter()
    {
        await using var s = await Start(); await using var db = new SqlConnection(databases.TenantA);
        var tag = "XML" + Guid.NewGuid().ToString("N")[..8];
        var ids = (await db.QueryAsync<int>("""
            INSERT dbo.customer(account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no,smsallowed,whatsappallowed)
            OUTPUT inserted.idcustomer
            SELECT @tag+CONVERT(varchar(8),n),'XML SYNTHETIC','01'+RIGHT('00000000'+CONVERT(varchar(8),n),8),'','Active','20260101','Cash','X','',1,0
            FROM (SELECT TOP (2101) ROW_NUMBER() OVER(ORDER BY a.object_id,b.object_id) AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b) q
            """, new { tag })).ToArray();
        var p = await s.Preview(new(0, [], "Synthetic notice", ids)); Assert.Equal(2101, p.Items.Count); Assert.All(p.Items, x => Assert.True(x.Eligible)); Assert.Empty(s.Gateway.Payloads);
    }

    [InternalSqlFact]
    public async Task CompactSendReturnsOnlyChangedRecipientAndRetainsFullSavedResults()
    {
        await using var s = await Start(); await using var db = new SqlConnection(databases.TenantA);
        var estate = await M13.Estate(databases.TenantA); var other = await M13.Customer(databases.TenantA, estate, 100);
        var ids = (await db.QueryAsync<int>("SELECT idcustomer FROM dbo.customer WHERE account IN @accounts", new { accounts = new[] { s.Account, other } })).ToArray();
        var selection = new SmsReminderInput(0, [], "Synthetic collection notice", ids); var p = await s.Preview(selection);
        var batch = await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", new SmsReminderCreate(Guid.NewGuid(), p.Version, selection)));
        var first = await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync($"/api/sms-reminders/batches/{batch.Id}/send-next?compact=true", new { }));
        Assert.Equal("Accepted", Assert.Single(first.Items).State);
        var full = await M12.Read<SmsReminderBatch>(await s.Client.GetAsync($"/api/sms-reminders/batches/{batch.Id}"));
        Assert.Equal(2, full.Items.Count); Assert.Single(full.Items, x => x.State == "Pending");
        var second = await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync($"/api/sms-reminders/batches/{batch.Id}/send-next?compact=true", new { }));
        Assert.NotEqual(first.Items[0].Id, Assert.Single(second.Items).Id); Assert.Equal("Accepted", second.Items[0].State);
        var done = await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync($"/api/sms-reminders/batches/{batch.Id}/send-next?compact=true", new { }));
        Assert.Empty(done.Items); Assert.Equal(2, s.Gateway.Payloads.Count);
    }

    [InternalSqlFact]
    public async Task CompleteCustomerReadsAndCustomerIdPreviewsStayInsideTheSessionTenant()
    {
        await using var s = await Start(); var estate = await M13.Estate(databases.TenantB);
        var other = await M13.Customer(databases.TenantB, estate, 100);
        var user = await s.Host.Seed("admin", mirror: true);
        using var a = s.Host.Client(); using var b = s.Host.Client();
        await s.Host.Login(a, user); await s.Host.Login(b, user, "tenant-b");
        var path = "/api/sms-reminders/customers?search=" + other;
        Assert.Empty((await M12.Read<SmsReminderCustomers>(await a.GetAsync(path))).Items);
        Assert.Equal(other, Assert.Single((await M12.Read<SmsReminderCustomers>(await b.GetAsync(path))).Items).Account);
        // A high customer id that exists only in B must not resolve through a browser selection in A.
        await using var db = new SqlConnection(databases.TenantB);
        var high = 9000000 + Random.Shared.Next(100000);
        await db.ExecuteAsync("SET IDENTITY_INSERT dbo.customer ON; INSERT dbo.customer(idcustomer,account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no) VALUES(@high,@account,'B ONLY','0199999999','','Active','20260101','Cash','B',''); SET IDENTITY_INSERT dbo.customer OFF", new { high, account = "BONLY" + Guid.NewGuid().ToString("N")[..8] });
        await TestHost.Csrf(a);
        var preview = await M12.Read<SmsReminderPreview>(await a.PostAsJsonAsync("/api/sms-reminders/preview", new SmsReminderInput(0, [], "Synthetic notice", [high])));
        var row = Assert.Single(preview.Items); Assert.False(row.Eligible); Assert.Equal("", row.Account); Assert.Contains("no longer exists", row.Reason); Assert.Empty(s.Gateway.Payloads);
    }

    [InternalSqlFact]
    public async Task QueuedListSendsOnTheServerWithoutTheBrowserAndLaterTheSameDay()
    {
        await using var s = await Start(); var batch = await s.Create();
        Assert.Equal("Pending", Assert.Single(batch.Items).State);
        s.Clock.Instant = s.Clock.Instant.AddHours(2); // past the old 30-minute browser window, same EAT business day
        Assert.True(await s.Drain(databases.TenantAId) >= 1);
        var done = await s.Read(batch.Id);
        Assert.Equal("Accepted", Assert.Single(done.Items).State); Assert.Equal(1, s.Sent(done));
        await s.Drain(databases.TenantAId); Assert.Equal(1, s.Sent(done)); // never resent
    }
    [InternalSqlFact]
    public async Task StopSkipsPendingRecipientsAndNothingIsSent()
    {
        await using var s = await Start(); var batch = await s.Create();
        var stopped = await M12.Read<SmsReminderBatch>(await s.Client.PostAsJsonAsync($"/api/sms-reminders/batches/{batch.Id}/stop", new { }));
        var item = Assert.Single(stopped.Items); Assert.Equal("Skipped", item.State); Assert.Contains("Stopped", item.Description);
        await s.Drain(databases.TenantAId); Assert.Equal(0, s.Sent(await s.Read(batch.Id)));
    }
    [InternalSqlFact]
    public async Task NextSendReplacesOnlyTheUsersOwnFinishedListAndLatestReturnsIt()
    {
        await using var s = await Start(); await using var other = await Start();
        var first = await s.Create(); await s.Drain(databases.TenantAId);
        var others = await other.Create();
        Assert.Equal(first.Id, (await M12.Read<SmsReminderBatch>(await s.Client.GetAsync("/api/sms-reminders/batches/latest"))).Id);
        var second = await s.Create();
        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.GetAsync($"/api/sms-reminders/batches/{first.Id}")).StatusCode);
        Assert.Equal(second.Id, (await M12.Read<SmsReminderBatch>(await s.Client.GetAsync("/api/sms-reminders/batches/latest"))).Id);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.sms_reminder_item WHERE batchid=@Id", first));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE id=@Id", others));
    }
    [InternalSqlFact]
    public async Task NewSendIsRefusedWhileTheUsersListIsStillSending()
    {
        await using var s = await Start(); var running = await s.Create(); var p = await s.Preview();
        Assert.Equal(HttpStatusCode.Conflict, (await s.Client.PostAsJsonAsync("/api/sms-reminders/batches", new SmsReminderCreate(Guid.NewGuid(), p.Version, s.Selection))).StatusCode);
        Assert.Equal("Pending", Assert.Single((await s.Read(running.Id)).Items).State);
    }
    [InternalSqlFact]
    public async Task LatestIsEmptyForAUserWithoutLists()
    {
        await using var s = await Start();
        Assert.Equal(HttpStatusCode.NoContent, (await s.Client.GetAsync("/api/sms-reminders/batches/latest")).StatusCode);
    }
}
