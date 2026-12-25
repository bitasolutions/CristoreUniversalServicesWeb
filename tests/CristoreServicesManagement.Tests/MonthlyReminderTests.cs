using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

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

    internal const string TemplateText = "Dear <Customer Name>, balance <Bal>.";

    internal sealed record H(TenantApiHost Host, HttpClient Client, Clock Clock, string Tenant, Guid TenantId, int TemplateId) : IAsyncDisposable
    {
        public async Task<MonthlyReminderSettingsView> Get() => await M12.Read<MonthlyReminderSettingsView>(await Client.GetAsync("/api/settings/monthly-reminders"));
        public Task<HttpResponseMessage> Put(bool enabled, int day, string time, int? templateId, string version) =>
            Client.PutAsJsonAsync("/api/settings/monthly-reminders", new MonthlyReminderSettingsUpdate(enabled, day, time, templateId, version));
        public async Task<MonthlyReminderSettingsView> Save(bool enabled = true, int day = 5, string time = "09:00", int? templateId = null) =>
            await M12.Read<MonthlyReminderSettingsView>(await Put(enabled, day, time, templateId ?? TemplateId, (await Get()).Version));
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

    internal static async Task<H> Begin(IsolatedTenantDatabases databases, HttpMessageHandler? sms = null, bool smsSettings = true)
    {
        var tenant = databases.TenantA;
        await Reset(tenant);
        await using var db = new SqlConnection(tenant);
        var key = new CristoreServicesManagement.Infrastructure.SqlServer.DesktopSecretProtector(TenantApiHost.SyntheticCipherKey, TenantApiHost.SyntheticCipherIv).Protect("synthetic-monthly-key");
        await db.ExecuteAsync("DELETE dbo.tblsmssettings; UPDATE dbo.company_details SET name='SYNTHETIC CO',contact='0700000000',UseSmsGatewayApp=0;");
        if (smsSettings)
            await db.ExecuteAsync("INSERT dbo.tblsmssettings(apiaddress,apikey,senderid,partnerid) VALUES('https://sms.example.test/send',@key,'SENDER','1234')", new { key });
        var templateId = await db.QuerySingleAsync<int>("INSERT dbo.TblSms(templatetype,messagetitle,template) OUTPUT inserted.id VALUES('Sms','TST MONTHLY',@TemplateText)", new { TemplateText });
        var clock = new Clock();
        var host = new TenantApiHost(databases) { Clock = clock, SmsGateway = sms };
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
}
