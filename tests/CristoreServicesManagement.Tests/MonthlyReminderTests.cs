using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using System.Text.Json;
using CristoreServicesManagement.Api.Messaging;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace CristoreServicesManagement.Tests;

// M25: once a month, on the company's day and time, the balance reminder SMS is queued for everyone who owes and sent
// in the background. Only for companies that switched it on. Year 2041 keeps these rows apart from other tests.
[Collection("Internal tenant SQL")]
public sealed class MonthlyReminderTests(IsolatedTenantDatabases databases)
{
    internal sealed class Clock : TimeProvider
    {
        public DateTimeOffset Instant { get; set; } = Eat(2041, 3, 5, 9, 0);
        public override DateTimeOffset GetUtcNow() => Instant;
    }

    /// <summary>An EAT wall-clock moment as an instant.</summary>
    internal static DateTimeOffset Eat(int y, int m, int d, int h, int min) => new(y, m, d, h, min, 0, TimeSpan.FromHours(3));

    internal sealed class Gateway : HttpMessageHandler
    {
        public List<string> Payloads { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var json = await request.Content!.ReadAsStringAsync(ct);
            lock (Payloads) Payloads.Add(json);
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"responses":[{"response-code":200,"response-description":"Success"}]}""") };
        }
        public List<(string Mobile, string Message)> Sent() =>
            Payloads.Select(p => JsonDocument.Parse(p).RootElement).Select(e => (e.GetProperty("mobile").GetString()!, e.GetProperty("message").GetString()!)).ToList();
    }

    internal const string TemplateText = "Dear <Customer Name>, balance <Bal>.";

    internal sealed record H(TenantApiHost Host, HttpClient Client, Clock Clock, string Tenant, Guid TenantId, int TemplateId) : IAsyncDisposable
    {
        public async Task<MonthlyReminderSettingsView> Get() => await M12.Read<MonthlyReminderSettingsView>(await Client.GetAsync("/api/settings/monthly-reminders"));
        public Task<HttpResponseMessage> Put(bool enabled, int day, string time, int? templateId, string version) =>
            Client.PutAsJsonAsync("/api/settings/monthly-reminders", new MonthlyReminderSettingsUpdate(enabled, day, time, templateId, version));
        public async Task<MonthlyReminderSettingsView> Save(bool enabled = true, int day = 5, string time = "09:00", int? templateId = null) =>
            await M12.Read<MonthlyReminderSettingsView>(await Put(enabled, day, time, templateId ?? TemplateId, (await Get()).Version));
        public async Task<T> Store<T>(Func<IMonthlyReminderStore, Task<T>> work)
        {
            using var scope = Host.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ITenantContextResolver>().ResolveByIdAsync(TenantId, CancellationToken.None);
            return await work(scope.ServiceProvider.GetRequiredService<IMonthlyReminderStore>());
        }
        public Task<MonthlyRunOutcome> RunDue() => Store(s => s.RunDue(CancellationToken.None));
        public Task<int> FinishRuns() => Store(s => s.FinishRuns(CancellationToken.None));
        public Task<int> Send() => Host.Services.GetRequiredService<SmsReminderQueue>().DrainTenant(TenantId, CancellationToken.None);

        /// <summary>A 2041 customer billed 100 a month from January; January..March paid in full when <paramref name="paidUp"/>.</summary>
        public async Task<(string Account, int RowId, string Phone)> Customer(bool smsAllowed = true, bool paidUp = false)
        {
            var estate = await M13.Estate(Tenant);
            var account = await M13.Customer(Tenant, estate, 100);
            await using var db = new SqlConnection(Tenant);
            await db.ExecuteAsync("UPDATE dbo.customer SET smsallowed=@smsAllowed WHERE account=@account", new { smsAllowed, account });
            var row = await M13.Row(Tenant, account, 2041, 100, 0, paidUp ? 300 : 0);
            return (account, row, await db.QuerySingleAsync<string>("SELECT contact1 FROM dbo.customer WHERE account=@account", new { account }));
        }

        public async Task<List<(string Status, string Account, string Message)>> Log()
        {
            await using var db = new SqlConnection(Tenant);
            return (await db.QueryAsync<(string, string, string)>("SELECT status, ISNULL(account,''), message FROM dbo.automation_log WHERE kind='reminder' ORDER BY id")).AsList();
        }

        public async Task<int> Count(string sql) { await using var db = new SqlConnection(Tenant); return await db.ExecuteScalarAsync<int>(sql); }

        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }

    internal static async Task Reset(string tenant)
    {
        await using var db = new SqlConnection(tenant);
        await db.ExecuteAsync("""
            DELETE i FROM dbo.sms_reminder_item i JOIN dbo.sms_reminder_batch b ON b.id=i.batchid WHERE b.automatic=1 OR b.[year]=2041;
            DELETE dbo.sms_reminder_batch WHERE automatic=1 OR [year]=2041;
            DELETE dbo.monthly_reminder_run; DELETE dbo.automation_log WHERE kind='reminder';
            DELETE dbo.balance WHERE [year]=2041;
            DELETE dbo.TblSms WHERE messagetitle LIKE 'TST MONTHLY%';
            UPDATE dbo.company_details SET ReminderEnabled=0, ReminderDay=NULL, ReminderTime=NULL, ReminderTemplateId=NULL, ReminderSinceUtc=NULL;
            """);
    }

    internal static async Task<H> Begin(IsolatedTenantDatabases databases, HttpMessageHandler? sms = null, bool smsSettings = true, DateTimeOffset? start = null,
        IReadOnlyDictionary<string, string>? settings = null)
    {
        var tenant = databases.TenantA;
        await Reset(tenant);
        await using var db = new SqlConnection(tenant);
        var key = new CristoreServicesManagement.Infrastructure.SqlServer.DesktopSecretProtector(TenantApiHost.SyntheticCipherKey, TenantApiHost.SyntheticCipherIv).Protect("synthetic-monthly-key");
        await db.ExecuteAsync("DELETE dbo.tblsmssettings; UPDATE dbo.company_details SET name='SYNTHETIC CO',contact='0700000000',UseSmsGatewayApp=0;");
        if (smsSettings)
            await db.ExecuteAsync("INSERT dbo.tblsmssettings(apiaddress,apikey,senderid,partnerid) VALUES('https://sms.example.test/send',@key,'SENDER','1234')", new { key });
        var templateId = await db.QuerySingleAsync<int>("INSERT dbo.TblSms(templatetype,messagetitle,template) OUTPUT inserted.id VALUES('Sms','TST MONTHLY',@TemplateText)", new { TemplateText });
        var clock = new Clock { Instant = start ?? Eat(2041, 3, 5, 9, 0) };
        var host = new TenantApiHost(databases) { Clock = clock, SmsGateway = sms, Settings = settings ?? new Dictionary<string, string>() };
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return new(host, client, clock, tenant, databases.TenantAId, templateId);
    }

    [Fact]
    public void RulesScheduleAndCatchUp()
    {
        DateTime At(int m, int d, int h, int min) => new(2041, m, d, h, min, 0);
        Assert.False(MonthlyReminderRules.IsDue(At(3, 5, 8, 59), 5, "09:00", null));
        Assert.True(MonthlyReminderRules.IsDue(At(3, 5, 9, 0), 5, "09:00", null));
        Assert.True(MonthlyReminderRules.IsDue(At(3, 20, 9, 0), 5, "09:00", null));
        Assert.False(MonthlyReminderRules.IsDue(At(3, 20, 9, 0), 5, "09:00", At(3, 10, 0, 0)));
        Assert.True(MonthlyReminderRules.IsDue(At(4, 5, 9, 0), 5, "09:00", At(3, 10, 0, 0)));
        Assert.Equal(At(4, 5, 9, 0), MonthlyReminderRules.NextRunEat(At(3, 20, 9, 0), 5, "09:00", At(3, 10, 0, 0), false));
        Assert.Equal(At(4, 5, 9, 0), MonthlyReminderRules.NextRunEat(At(3, 5, 10, 0), 5, "09:00", null, true));
        Assert.Equal(At(3, 5, 9, 0), MonthlyReminderRules.NextRunEat(At(3, 1, 0, 0), 5, "09:00", null, false));
        Assert.Equal("Day: 1 to 28.", Assert.Throws<ArgumentException>(() => MonthlyReminderRules.Validate(29, "09:00")).Message);
        Assert.Equal("Time: HH:mm, 00:00 to 23:59.", Assert.Throws<ArgumentException>(() => MonthlyReminderRules.Validate(5, "24:00")).Message);
        Assert.Equal((5, "07:30"), MonthlyReminderRules.Validate(5, "07:30"));
        // Catch-ups and retries on later days still wait for the set time (never a midnight send).
        Assert.False(MonthlyReminderRules.IsDue(At(3, 6, 0, 5), 5, "09:00", null));
        Assert.True(MonthlyReminderRules.IsDue(At(3, 6, 9, 0), 5, "09:00", null));
        Assert.Equal(At(3, 6, 9, 0), MonthlyReminderRules.NextRunEat(At(3, 6, 0, 5), 5, "09:00", null, false));
    }

    [InternalSqlFact]
    public async Task SettingsRoundTrip()
    {
        await using var h = await Begin(databases);
        var first = await h.Get();
        Assert.False(first.Enabled); Assert.Equal(1, first.Day); Assert.Equal("09:00", first.Time); Assert.Null(first.NextRunEat);
        var saved = await M12.Read<MonthlyReminderSettingsView>(await h.Put(true, 5, "08:30", h.TemplateId, first.Version));
        Assert.True(saved.Enabled); Assert.Equal(5, saved.Day); Assert.Equal("08:30", saved.Time);
        Assert.Equal(h.TemplateId, saved.TemplateId); Assert.Equal("TST MONTHLY", saved.TemplateTitle);
        Assert.NotEqual(first.Version, saved.Version);
        Assert.Equal((await h.Get()).Version, saved.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Put(false, 5, "08:30", h.TemplateId, first.Version)).StatusCode);
    }

    [InternalSqlFact]
    public async Task EnablingRequiresTemplate()
    {
        await using var h = await Begin(databases);
        var version = (await h.Get()).Version;
        var none = await h.Put(true, 5, "09:00", null, version);
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Contains("Choose the SMS template for monthly reminders.", await none.Content.ReadAsStringAsync());
        await using var db = new SqlConnection(h.Tenant);
        var whatsApp = await db.QuerySingleAsync<int>("INSERT dbo.TblSms(templatetype,messagetitle,template) OUTPUT inserted.id VALUES('WhatsApp','TST MONTHLY WA','x')");
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Put(true, 5, "09:00", whatsApp, version)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Put(true, 29, "09:00", h.TemplateId, version)).StatusCode);
    }

    [InternalSqlFact]
    public async Task SinceUtcMovesOnlyWhenScheduleChanges()
    {
        await using var h = await Begin(databases);
        async Task<DateTime?> Since() { await using var db = new SqlConnection(h.Tenant); return await db.QuerySingleAsync<DateTime?>("SELECT TOP (1) ReminderSinceUtc FROM dbo.company_details ORDER BY idcompany"); }
        await h.Save();
        Assert.Equal(h.Clock.Instant.UtcDateTime, await Since());
        h.Clock.Instant = h.Clock.Instant.AddHours(1);
        await h.Save();
        Assert.Equal(h.Clock.Instant.AddHours(-1).UtcDateTime, await Since());
        await h.Save(day: 6);
        Assert.Equal(h.Clock.Instant.UtcDateTime, await Since());
        h.Clock.Instant = h.Clock.Instant.AddHours(1);
        await h.Save(enabled: false, day: 6);
        Assert.Equal(h.Clock.Instant.AddHours(-1).UtcDateTime, await Since());
        await h.Save(enabled: true, day: 6);
        Assert.Equal(h.Clock.Instant.UtcDateTime, await Since());
    }

    private const string SkippedSms = "The customer has not allowed SMS messages.";
    private const string AutomaticItems = "SELECT COUNT(*) FROM dbo.sms_reminder_item i JOIN dbo.sms_reminder_batch b ON b.id=i.batchid WHERE b.automatic=1";

    private static async Task CreateManualList(H h, int rowId)
    {
        var input = new SmsReminderInput(h.TemplateId, [rowId]);
        var preview = await M12.Read<SmsReminderPreview>(await h.Client.PostAsJsonAsync("/api/sms-reminders/preview", input));
        await M12.Read<SmsReminderBatch>(await h.Client.PostAsJsonAsync("/api/sms-reminders/batches", new SmsReminderCreate(Guid.NewGuid(), preview.Version, input)));
    }

    [InternalSqlFact]
    public async Task RunQueuesOwingCustomersAndSends()
    {
        var gateway = new Gateway();
        await using var h = await Begin(databases, gateway);
        await h.Save();
        var owing = await h.Customer();
        var noSms = await h.Customer(smsAllowed: false);
        var paid = await h.Customer(paidUp: true);
        Assert.Equal(MonthlyRunOutcome.Started, await h.RunDue());
        Assert.Equal(1, await h.Count("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE automatic=1 AND actorid=0"));
        Assert.Equal(1, await h.Count(AutomaticItems + " AND i.state='Pending'"));
        Assert.Equal(1, await h.Count(AutomaticItems + " AND i.state='Skipped'"));
        Assert.Equal(2, await h.Count(AutomaticItems));
        Assert.Equal(1, await h.Send());
        var sent = Assert.Single(gateway.Sent());
        Assert.Equal("254" + owing.Phone[1..], sent.Mobile);
        Assert.Contains("300", sent.Message);
        Assert.Equal(1, await h.FinishRuns());
        var log = await h.Log();
        Assert.Contains(log, l => l is { Status: "skipped", Message: SkippedSms } && l.Account == noSms.Account);
        Assert.Contains(log, l => l.Status == "done" && l.Account == owing.Account && l.Message == "Monthly reminder sent (KSh 300.00)");
        Assert.DoesNotContain(log, l => l.Account == paid.Account);
        Assert.Equal(("done", "March 2041: 1 sent, 1 skipped, 0 failed"), (log[^1].Status, log[^1].Message));
        var last = (await h.Get()).LastRun!;
        Assert.Equal((2041, 3, "done", 1, 1, (int?)1, (int?)0), (last.Year, last.Month, last.Status, last.Queued, last.Skipped, last.Sent, last.Failed));
        Assert.Equal(0, await h.FinishRuns());
    }

    [InternalSqlFact]
    public async Task RunDueTwiceQueuesOnce()
    {
        await using var h = await Begin(databases, new Gateway());
        await h.Save();
        await h.Customer();
        var both = await Task.WhenAll(h.RunDue(), h.RunDue());
        Assert.Single(both, o => o == MonthlyRunOutcome.Started);
        Assert.Equal(MonthlyRunOutcome.NotDue, await h.RunDue());
        Assert.Equal(1, await h.Count("SELECT COUNT(*) FROM dbo.monthly_reminder_run"));
        Assert.Equal(1, await h.Count("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE automatic=1"));
    }

    [InternalSqlFact]
    public async Task EnablingAfterTheDayWaitsForNextMonth()
    {
        await using var h = await Begin(databases, new Gateway(), start: Eat(2041, 3, 20, 10, 0));
        var view = await h.Save(day: 5);
        Assert.Equal(new DateTime(2041, 4, 5, 9, 0, 0), view.NextRunEat);
        await h.Customer();
        Assert.Equal(MonthlyRunOutcome.NotDue, await h.RunDue());
        Assert.Equal(0, await h.Count("SELECT COUNT(*) FROM dbo.monthly_reminder_run"));
        h.Clock.Instant = Eat(2041, 4, 5, 9, 0);
        Assert.Equal(MonthlyRunOutcome.Started, await h.RunDue());
    }

    [InternalSqlFact]
    public async Task NotDueBeforeTime()
    {
        await using var h = await Begin(databases, new Gateway());
        h.Clock.Instant = Eat(2041, 3, 1, 8, 0);
        await h.Save();
        await h.Customer();
        h.Clock.Instant = Eat(2041, 3, 5, 8, 59);
        Assert.Equal(MonthlyRunOutcome.NotDue, await h.RunDue());
        Assert.Equal(0, await h.Count("SELECT COUNT(*) FROM dbo.monthly_reminder_run"));
        h.Clock.Instant = Eat(2041, 3, 5, 9, 0);
        Assert.Equal(MonthlyRunOutcome.Started, await h.RunDue());
    }

    [InternalSqlFact]
    public async Task PaymentAfterQueueingBlocksThatReminder()
    {
        var gateway = new Gateway();
        await using var h = await Begin(databases, gateway);
        await h.Save();
        var c = await h.Customer();
        Assert.Equal(MonthlyRunOutcome.Started, await h.RunDue());
        await using (var db = new SqlConnection(h.Tenant))
            await db.ExecuteAsync($"UPDATE dbo.balance SET {BillingRules.MonthColumn(1)}=300 WHERE idbalance=@RowId", new { c.RowId });
        await h.Send();
        Assert.Empty(gateway.Payloads);
        Assert.Equal(1, await h.Count(AutomaticItems + " AND i.state='Blocked'"));
        Assert.Contains(await h.Log(), l => l.Status == "failed" && l.Account == c.Account);
        await h.FinishRuns();
        Assert.Equal("March 2041: 0 sent, 0 skipped, 1 failed", (await h.Log())[^1].Message);
    }

    [InternalSqlFact]
    public async Task BlockedRunRetriesNextDay()
    {
        var gateway = new Gateway();
        await using var h = await Begin(databases, gateway, smsSettings: false);
        await h.Save();
        await h.Customer();
        Assert.Equal(MonthlyRunOutcome.Blocked, await h.RunDue());
        var log = Assert.Single(await h.Log());
        Assert.Equal("failed", log.Status);
        Assert.StartsWith("Monthly reminders not sent: ", log.Message);
        Assert.Equal("blocked", (await h.Get()).LastRun!.Status);
        Assert.Equal(MonthlyRunOutcome.NotDue, await h.RunDue());
        Assert.Single(await h.Log());
        h.Clock.Instant = Eat(2041, 3, 6, 0, 5);
        Assert.Equal(MonthlyRunOutcome.NotDue, await h.RunDue());
        Assert.Single(await h.Log());
        h.Clock.Instant = Eat(2041, 3, 5, 9, 0);
        var key = new CristoreServicesManagement.Infrastructure.SqlServer.DesktopSecretProtector(TenantApiHost.SyntheticCipherKey, TenantApiHost.SyntheticCipherIv).Protect("synthetic-monthly-key");
        await using (var db = new SqlConnection(h.Tenant))
            await db.ExecuteAsync("INSERT dbo.tblsmssettings(apiaddress,apikey,senderid,partnerid) VALUES('https://sms.example.test/send',@key,'SENDER','1234')", new { key });
        h.Clock.Instant = h.Clock.Instant.AddDays(1);
        Assert.Equal(MonthlyRunOutcome.Started, await h.RunDue());
        Assert.Equal(1, await h.Send());
        Assert.Single(gateway.Payloads);
        Assert.Equal(1, await h.Count("SELECT COUNT(*) FROM dbo.monthly_reminder_run"));
    }

    [InternalSqlFact]
    public async Task MissedMonthIsNotSentNextMonth()
    {
        await using var h = await Begin(databases, new Gateway(), start: Eat(2041, 2, 1, 8, 0));
        await h.Save(day: 28);
        await h.Customer();
        h.Clock.Instant = Eat(2041, 4, 1, 0, 5);
        Assert.Equal(MonthlyRunOutcome.NotDue, await h.RunDue());
        Assert.Equal(0, await h.Count("SELECT COUNT(*) FROM dbo.monthly_reminder_run"));
        Assert.Null((await h.Store(s => s.Settings(CancellationToken.None))).LastRun);
    }

    [InternalSqlFact]
    public async Task NothingOwedWritesDoneSummary()
    {
        await using var h = await Begin(databases, new Gateway());
        await h.Save();
        Assert.Equal(MonthlyRunOutcome.NothingOwed, await h.RunDue());
        var last = (await h.Log())[^1];
        Assert.Equal(("done", "March 2041: 0 sent, 0 skipped, 0 failed"), (last.Status, last.Message));
        Assert.Equal("done", (await h.Get()).LastRun!.Status);
        Assert.Equal(MonthlyRunOutcome.NotDue, await h.RunDue());
    }

    [InternalSqlFact]
    public async Task ManualListsDoNotWriteAutomationLog()
    {
        var gateway = new Gateway();
        await using var h = await Begin(databases, gateway);
        var c = await h.Customer();
        await CreateManualList(h, c.RowId);
        Assert.Equal(1, await h.Send());
        Assert.Single(gateway.Payloads);
        Assert.Empty(await h.Log());
    }

    [InternalSqlFact]
    public async Task OffTenantIsNeverTouched()
    {
        var gateway = new Gateway();
        await using var h = await Begin(databases, gateway);
        await h.Customer();
        foreach (var day in new[] { 5, 28 })
        {
            h.Clock.Instant = Eat(2041, 3, day, 9, 0);
            Assert.Equal(MonthlyRunOutcome.NotDue, await h.RunDue());
            Assert.Equal(0, await h.FinishRuns());
        }
        await h.Send();
        Assert.Equal(0, await h.Count("SELECT COUNT(*) FROM dbo.monthly_reminder_run"));
        Assert.Equal(0, await h.Count("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE automatic=1"));
        Assert.Empty(await h.Log());
        Assert.Empty(gateway.Payloads);
    }

    private static async Task OwingIn(string tenant)
    {
        var account = await M13.Customer(tenant, await M13.Estate(tenant), 100);
        await using var db = new SqlConnection(tenant);
        await db.ExecuteAsync("UPDATE dbo.customer SET smsallowed=1 WHERE account=@account", new { account });
        await M13.Row(tenant, account, 2041, 100, 0, 0);
    }

    [InternalSqlFact]
    public async Task SwitchingOffWorksWhenTheTemplateWasDeleted()
    {
        await using var h = await Begin(databases);
        await h.Save();
        await using (var db = new SqlConnection(h.Tenant))
            await db.ExecuteAsync("DELETE dbo.TblSms WHERE id=@TemplateId", new { h.TemplateId });
        var off = await h.Put(false, 5, "09:00", h.TemplateId, (await h.Get()).Version);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.False((await h.Get()).Enabled);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Put(true, 5, "09:00", h.TemplateId, (await h.Get()).Version)).StatusCode);
    }

    [InternalSqlFact]
    public async Task ManualListsWorkWithoutMigration025Column()
    {
        var gateway = new Gateway();
        await using var h = await Begin(databases, gateway);
        var c = await h.Customer();
        await using var db = new SqlConnection(h.Tenant);
        await db.ExecuteAsync("ALTER TABLE dbo.sms_reminder_batch DROP CONSTRAINT DF_sms_reminder_batch_automatic; ALTER TABLE dbo.sms_reminder_batch DROP COLUMN automatic;");
        try
        {
            await CreateManualList(h, c.RowId);
            Assert.Equal(1, await h.Send());
            Assert.Single(gateway.Payloads);
            Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync("/api/sms-reminders/batches/latest")).StatusCode);
        }
        finally
        {
            await db.ExecuteAsync("IF COL_LENGTH(N'dbo.sms_reminder_batch', N'automatic') IS NULL ALTER TABLE dbo.sms_reminder_batch ADD automatic bit NOT NULL CONSTRAINT DF_sms_reminder_batch_automatic DEFAULT (0);");
        }
    }

    [InternalSqlFact]
    public async Task SchedulerStartsRunForTenant()
    {
        var gateway = new Gateway();
        await using var h = await Begin(databases, gateway);
        await h.Save();
        await h.Customer();
        var scheduler = h.Host.Services.GetRequiredService<MonthlyReminderScheduler>();
        Assert.Equal(MonthlyRunOutcome.Started, await scheduler.DrainTenant(h.TenantId, CancellationToken.None));
        Assert.Equal(1, await h.Send());
        Assert.Single(gateway.Payloads);
        Assert.Equal(MonthlyRunOutcome.NotDue, await scheduler.DrainTenant(h.TenantId, CancellationToken.None));
        Assert.Equal("done", (await h.Get()).LastRun!.Status);
    }

    [InternalSqlFact]
    public async Task SchedulerSkipsTenantWithRemindersOff()
    {
        await using var h = await Begin(databases, new Gateway());
        await h.Save();
        await h.Customer();
        await Reset(databases.TenantB);
        await OwingIn(databases.TenantB);
        await h.Host.Services.GetRequiredService<MonthlyReminderScheduler>().DrainAll(CancellationToken.None);
        Assert.Equal(1, await h.Count("SELECT COUNT(*) FROM dbo.monthly_reminder_run"));
        await using var b = new SqlConnection(databases.TenantB);
        Assert.Equal(0, await b.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.monthly_reminder_run"));
        Assert.Equal(0, await b.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.sms_reminder_batch WHERE automatic=1"));
        Assert.Equal(0, await b.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.automation_log WHERE kind='reminder'"));
    }

    [InternalSqlFact]
    public async Task SchedulerDrainAllSurvivesBrokenTenant()
    {
        await using var h = await Begin(databases, new Gateway());
        await h.Save();
        await h.Customer();
        await Reset(databases.TenantB);
        await using (var b = new SqlConnection(databases.TenantB))
            await b.ExecuteAsync("UPDATE dbo.company_details SET ReminderEnabled=1, ReminderDay=1, ReminderTime='xx:yy'");
        try
        {
            await h.Host.Services.GetRequiredService<MonthlyReminderScheduler>().DrainAll(CancellationToken.None);
            Assert.Equal(1, await h.Count("SELECT COUNT(*) FROM dbo.monthly_reminder_run"));
        }
        finally { await Reset(databases.TenantB); }
    }

    [InternalSqlFact]
    public async Task SwitchingOffStopsQueuedAutomaticReminders()
    {
        var gateway = new Gateway();
        await using var h = await Begin(databases, gateway);
        await h.Save();
        var a = await h.Customer();
        await h.Customer();
        Assert.Equal(MonthlyRunOutcome.Started, await h.RunDue());
        await h.Save(enabled: false);
        await h.Send();
        Assert.Empty(gateway.Payloads);
        Assert.Equal(2, await h.Count(AutomaticItems + " AND i.state='Skipped' AND i.description=N'Monthly reminders are switched off.'"));
        Assert.Equal(2, (await h.Log()).Count(l => l is { Status: "skipped", Message: "Monthly reminders are switched off." }));
        Assert.Equal(1, await h.FinishRuns());
        Assert.Equal("March 2041: 0 sent, 2 skipped, 0 failed", (await h.Log())[^1].Message);
        await CreateManualList(h, a.RowId);
        Assert.Equal(1, await h.Send());
        Assert.Single(gateway.Payloads);
    }
}
