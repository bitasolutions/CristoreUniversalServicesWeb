using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CristoreServicesManagement.Api.Messaging;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace CristoreServicesManagement.Tests;

/// <summary>Lists of more than 10 go out through sendbulk; message ids are kept; delivery is checked in the background.</summary>
[Collection("Internal tenant SQL")]
public sealed class SmsBulkTests(IsolatedTenantDatabases databases)
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Instant { get; set; } = new(2026, 8, 29, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Instant;
    }

    /// <summary>Routes by path: sendsms, sendbulk, getdlr. Message ids are a random start + a running number.</summary>
    private sealed class Gateway : HttpMessageHandler
    {
        private int next = Random.Shared.Next(10_000_000, 900_000_000); // unique per test: the tenant database is shared
        public List<(string Path, string Query, string Body)> Requests { get; } = [];
        public Func<JsonElement, string>? Bulk { get; set; }
        public Func<string, string>? Dlr { get; set; }
        public bool Timeout { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            var path = request.RequestUri!.AbsolutePath.TrimEnd('/'); var query = request.RequestUri.Query;
            lock (Requests) Requests.Add((path, query, body));
            if (Timeout) throw new TaskCanceledException("Synthetic timeout");
            string answer;
            if (path.EndsWith("/sendbulk"))
            {
                var root = JsonDocument.Parse(body).RootElement;
                answer = Bulk?.Invoke(root) ?? JsonSerializer.Serialize(new
                {
                    responses = root.GetProperty("smslist").EnumerateArray().Select(m => new Dictionary<string, object>
                    {
                        ["response-code"] = 200, ["response-description"] = "Success", ["mobile"] = m.GetProperty("mobile").GetString()!,
                        ["messageid"] = (Interlocked.Increment(ref next)).ToString(), ["clientsmsid"] = m.GetProperty("clientsmsid").GetInt32(), ["networkid"] = 1
                    })
                });
            }
            else if (path.EndsWith("/getdlr"))
            {
                var id = System.Web.HttpUtility.ParseQueryString(query)["messageID"] ?? "";
                answer = Dlr?.Invoke(id) ?? """{"response-code":1008,"response-description":"No Delivery Report"}""";
            }
            else answer = $$"""{"responses":[{"response-code":200,"response-description":"Success","messageid":{{Interlocked.Increment(ref next)}},"networkid":1}]}""";
            return new(HttpStatusCode.OK) { Content = new StringContent(answer) };
        }
    }

    private sealed record Setup(TenantApiHost Host, HttpClient Client, Gateway Gateway, Clock Clock, int Template, int[] Rows, string[] Accounts) : IAsyncDisposable
    {
        public SmsReminderInput Selection => new(Template, Rows);
        public async Task<SmsReminderBatch> Create()
        {
            var p = await M12.Read<SmsReminderPreview>(await Client.PostAsJsonAsync("/api/sms-reminders/preview", Selection));
            return await M12.Read<SmsReminderBatch>(await Client.PostAsJsonAsync("/api/sms-reminders/batches", new SmsReminderCreate(Guid.NewGuid(), p.Version, Selection)));
        }
        public async Task<SmsReminderBatch> Read(Guid id) => await M12.Read<SmsReminderBatch>(await Client.GetAsync($"/api/sms-reminders/batches/{id}"));
        public Task<int> Drain(Guid tenant) => Host.Services.GetRequiredService<SmsReminderQueue>().DrainTenant(tenant, CancellationToken.None);
        /// <summary>Bulk requests that carry any of this list's items (other tests' lists may share the tenant).</summary>
        public List<JsonElement> BulkFor(SmsReminderBatch b)
        {
            var ids = b.Items.Select(i => i.Id).ToHashSet();
            lock (Gateway.Requests) return Gateway.Requests.Where(r => r.Path.EndsWith("/sendbulk")).Select(r => JsonDocument.Parse(r.Body).RootElement)
                .Where(r => r.GetProperty("smslist").EnumerateArray().Any(m => ids.Contains(m.GetProperty("clientsmsid").GetInt32()))).ToList();
        }
        public int SinglesFor(SmsReminderBatch b)
        {
            var mobiles = b.Items.Select(i => i.Mobile).OfType<string>().ToHashSet();
            lock (Gateway.Requests) return Gateway.Requests.Count(r => r.Path.EndsWith("/sendsms") && mobiles.Any(m => r.Body.Contains(m)));
        }
        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }

    private async Task<Setup> Start(int recipients)
    {
        var gateway = new Gateway(); var clock = new Clock();
        var host = new TenantApiHost(databases) { SmsGateway = gateway, Clock = clock };
        var user = await host.Seed("admin");
        await using var c = new SqlConnection(databases.TenantA);
        var key = new DesktopSecretProtector(TenantApiHost.SyntheticCipherKey, TenantApiHost.SyntheticCipherIv).Protect("synthetic-reminder-key");
        await c.ExecuteAsync("DELETE dbo.tblsmssettings; INSERT dbo.tblsmssettings(apiaddress,apikey,senderid,partnerid) VALUES('https://sms.example.test/api/services/sendsms',@key,'SENDER','1234'); UPDATE dbo.company_details SET name='SYNTHETIC CO',contact='0700000000',UseSmsGatewayApp=0", new { key });
        var template = await c.QuerySingleAsync<int>("INSERT dbo.TblSms(templatetype,messagetitle,template) OUTPUT inserted.id VALUES('Sms','BULK','Hi <Customer Name>, <Bal> due.')");
        var estate = await M13.Estate(databases.TenantA);
        var rows = new List<int>(); var accounts = new List<string>();
        for (var i = 0; i < recipients; i++)
        {
            var account = await M13.Customer(databases.TenantA, estate, 100);
            await c.ExecuteAsync("UPDATE dbo.customer SET contact1=@phone,smsallowed=1 WHERE account=@account", new { account, phone = "07" + (20000000 + Random.Shared.Next(0, 9_999_999)).ToString() });
            rows.Add(await M13.Row(databases.TenantA, account, 2026, 100, 50, 100)); accounts.Add(account);
        }
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return new(host, client, gateway, clock, template, [.. rows], [.. accounts]);
    }

    private async Task<Dictionary<int, string?>> MessageIds(Guid batch)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return (await db.QueryAsync<(int Id, string? MessageId)>("SELECT id,messageid FROM dbo.sms_reminder_item WHERE batchid=@batch", new { batch })).ToDictionary(x => x.Id, x => x.MessageId);
    }

    [InternalSqlFact]
    public async Task MoreThanTenGoOutInOneBulkRequestWithMessageIds()
    {
        await using var s = await Start(12);
        var batch = await s.Create();
        await s.Drain(databases.TenantAId);
        var bulk = Assert.Single(s.BulkFor(batch));
        Assert.Equal(0, s.SinglesFor(batch));
        Assert.Equal(12, bulk.GetProperty("count").GetInt32());
        var list = bulk.GetProperty("smslist").EnumerateArray().ToList();
        Assert.Equal(12, list.Count);
        Assert.Equal(batch.Items.Select(i => i.Id).Order(), list.Select(m => m.GetProperty("clientsmsid").GetInt32()).Order());
        Assert.All(list, m =>
        {
            Assert.Equal("plain", m.GetProperty("pass_type").GetString()); Assert.Equal("synthetic-reminder-key", m.GetProperty("apikey").GetString());
            Assert.Equal("1234", m.GetProperty("partnerID").GetString()); Assert.Equal("SENDER", m.GetProperty("shortcode").GetString());
        });
        var read = await s.Read(batch.Id);
        Assert.All(read.Items, i => Assert.Equal("Accepted", i.State));
        var ids = (await MessageIds(batch.Id)).Values.ToList();
        Assert.All(ids, id => Assert.False(string.IsNullOrEmpty(id))); Assert.Equal(12, ids.Distinct().Count());
        Assert.DoesNotContain("synthetic-reminder-key", JsonSerializer.Serialize(read));
    }

    [InternalSqlFact]
    public async Task TenOrFewerUseSingleSendsAndKeepTheirMessageIds()
    {
        await using var s = await Start(10);
        var batch = await s.Create();
        await s.Drain(databases.TenantAId);
        Assert.Empty(s.BulkFor(batch));
        Assert.Equal(10, s.SinglesFor(batch));
        Assert.All((await s.Read(batch.Id)).Items, i => Assert.Equal("Accepted", i.State));
        Assert.All((await MessageIds(batch.Id)).Values, id => Assert.False(string.IsNullOrEmpty(id)));
    }

    [InternalSqlFact]
    public async Task BulkAnswerIsMappedPerRecipient()
    {
        await using var s = await Start(12);
        s.Gateway.Bulk = root =>
        {
            var list = root.GetProperty("smslist").EnumerateArray().ToList();
            var answers = list.Skip(1).Select((m, n) => new Dictionary<string, object>
            {
                ["response-code"] = n == 0 ? 1003 : 200, ["response-description"] = n == 0 ? "Invalid mobile number" : "Success",
                ["messageid"] = (7000 + n).ToString(), ["clientsmsid"] = m.GetProperty("clientsmsid").GetInt32()
            });
            return JsonSerializer.Serialize(new { responses = answers }); // the first recipient gets no answer
        };
        var batch = await s.Create();
        await s.Drain(databases.TenantAId);
        var states = (await s.Read(batch.Id)).Items.GroupBy(i => i.State).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(10, states["Accepted"]); Assert.Equal(1, states["Rejected"]); Assert.Equal(1, states["Unknown"]);
    }

    [InternalSqlFact]
    public async Task WholeRequestErrorRejectsAllAndTimeoutLeavesUnknownNeverResent()
    {
        await using var s = await Start(12);
        s.Gateway.Bulk = _ => """{"response-code":1006,"response-description":"Invalid credentials"}""";
        var rejected = await s.Create();
        await s.Drain(databases.TenantAId);
        Assert.All((await s.Read(rejected.Id)).Items, i => Assert.Equal("Rejected", i.State));

        s.Gateway.Bulk = null; s.Gateway.Timeout = true;
        var timedOut = await s.Create();
        await s.Drain(databases.TenantAId);
        Assert.All((await s.Read(timedOut.Id)).Items, i => Assert.Equal("Unknown", i.State));
        s.Gateway.Timeout = false;
        await s.Drain(databases.TenantAId);
        Assert.Single(s.BulkFor(timedOut));
        Assert.Equal(0, s.SinglesFor(timedOut));
    }

    [InternalSqlFact]
    public async Task ChangedRecipientIsBlockedAndLeftOutOfTheBulk()
    {
        await using var s = await Start(12);
        var batch = await s.Create();
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("UPDATE dbo.customer SET smsallowed=0 WHERE account=@account", new { account = s.Accounts[0] });
        await s.Drain(databases.TenantAId);
        var bulk = Assert.Single(s.BulkFor(batch));
        Assert.Equal(11, bulk.GetProperty("count").GetInt32());
        var items = (await s.Read(batch.Id)).Items;
        Assert.Equal(1, items.Count(i => i.State == "Blocked"));
        Assert.Equal(11, items.Count(i => i.State == "Accepted"));
    }

    [InternalSqlFact]
    public async Task MigrationLetsRuntimeRecordDeliveryOnly()
    {
        await using var s = await Start(1);
        var batch = await s.Create();
        await using var db = new SqlConnection(databases.TenantA); await db.OpenAsync();
        var probe = "BulkProbe" + Guid.NewGuid().ToString("N")[..8];
        await db.ExecuteAsync($"CREATE USER {probe} WITHOUT LOGIN; ALTER ROLE app_runtime ADD MEMBER {probe}");
        await db.ExecuteAsync($"EXECUTE AS USER=N'{probe}'");
        try
        {
            Assert.Equal(1, await db.ExecuteAsync("UPDATE dbo.sms_reminder_item SET messageid='1',delivery=N'DeliveredToTerminal',deliverytime=N'x',dlrcheckedutc=SYSUTCDATETIME(),dlrchecks=dlrchecks+1 WHERE batchid=@id", new { id = batch.Id }));
            var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("UPDATE dbo.sms_reminder_item SET message=N'tampered' WHERE batchid=@id", new { id = batch.Id }));
            Assert.Contains(error.Number, new[] { 229, 230 });
        }
        finally { await db.ExecuteAsync("REVERT"); }
    }
    private int DlrCalls(Setup s, string messageId)
    {
        lock (s.Gateway.Requests) return s.Gateway.Requests.Count(r => r.Path.EndsWith("/getdlr") && System.Web.HttpUtility.ParseQueryString(r.Query)["messageID"] == messageId);
    }
    private async Task<string> SendOne(Setup s, Guid tenant)
    {
        var batch = await s.Create();
        await s.Drain(tenant);
        return (await MessageIds(batch.Id)).Values.Single()!;
    }

    [InternalSqlFact]
    public async Task DeliveryIsCheckedFromTwoMinutesAndStopsWhenFinal()
    {
        await using var s = await Start(1);
        var start = s.Clock.Instant;
        var id = await SendOne(s, databases.TenantAId);
        s.Gateway.Dlr = m => m == id ? """{"response-code":200,"message-id":"x","response-description":"Success","delivery-status":32,"delivery-description":"DeliveredToTerminal","delivery-tat":"00:02:30","delivery-networkid":1,"delivery-time":"2026-08-29 15:03:10"}""" : """{"response-code":1008}""";
        Assert.Equal(0, DlrCalls(s, id));
        s.Clock.Instant = start.AddMinutes(1); await s.Drain(databases.TenantAId);
        Assert.Equal(0, DlrCalls(s, id));
        s.Clock.Instant = start.AddMinutes(3); await s.Drain(databases.TenantAId);
        Assert.Equal(1, DlrCalls(s, id));
        lock (s.Gateway.Requests) Assert.Contains(s.Gateway.Requests, r => r.Path.EndsWith("/getdlr") && r.Query.Contains("partnerID=1234") && r.Query.Contains("messageID=" + id));
        await using (var db = new SqlConnection(databases.TenantA))
        {
            var batch = await db.ExecuteScalarAsync<Guid>("SELECT batchid FROM dbo.sms_reminder_item WHERE messageid=@id", new { id });
            var item = Assert.Single((await s.Read(batch)).Items);
            Assert.Equal("DeliveredToTerminal", item.Delivery); Assert.Equal("2026-08-29 15:03:10", item.DeliveryTime);
        }
        s.Clock.Instant = start.AddDays(1); await s.Drain(databases.TenantAId);
        Assert.Equal(1, DlrCalls(s, id));
    }

    [InternalSqlFact]
    public async Task NoReportYetIsCheckedAgainWithBackoffAndNotAfter26Hours()
    {
        await using var s = await Start(1);
        var start = s.Clock.Instant;
        var id = await SendOne(s, databases.TenantAId);
        s.Clock.Instant = start.AddMinutes(3); await s.Drain(databases.TenantAId);
        Assert.Equal(1, DlrCalls(s, id));
        await using (var db = new SqlConnection(databases.TenantA))
            Assert.Null(await db.ExecuteScalarAsync<string?>("SELECT delivery FROM dbo.sms_reminder_item WHERE messageid=@id", new { id }));
        s.Clock.Instant = start.AddMinutes(8); await s.Drain(databases.TenantAId);
        Assert.Equal(1, DlrCalls(s, id));
        s.Clock.Instant = start.AddMinutes(14); await s.Drain(databases.TenantAId);
        Assert.Equal(2, DlrCalls(s, id));
        s.Clock.Instant = start.AddHours(27); await s.Drain(databases.TenantAId);
        Assert.Equal(2, DlrCalls(s, id));
    }

    [InternalSqlFact]
    public async Task SentToNetworkIsNotFinal()
    {
        await using var s = await Start(1);
        var start = s.Clock.Instant;
        var id = await SendOne(s, databases.TenantAId);
        s.Gateway.Dlr = _ => """{"response-code":200,"delivery-description":"SentToNetwork","delivery-time":"2026-08-29 15:01:00"}""";
        s.Clock.Instant = start.AddMinutes(3); await s.Drain(databases.TenantAId);
        await using (var db = new SqlConnection(databases.TenantA))
            Assert.Equal("SentToNetwork", await db.ExecuteScalarAsync<string?>("SELECT delivery FROM dbo.sms_reminder_item WHERE messageid=@id", new { id }));
        s.Clock.Instant = start.AddMinutes(14); await s.Drain(databases.TenantAId);
        Assert.Equal(2, DlrCalls(s, id));
    }

    [InternalSqlFact]
    public async Task MissingSettingsMeansNoCallsAndNoError()
    {
        await using var s = await Start(1);
        var start = s.Clock.Instant;
        var id = await SendOne(s, databases.TenantAId);
        await using (var db = new SqlConnection(databases.TenantA)) await db.ExecuteAsync("DELETE dbo.tblsmssettings");
        s.Clock.Instant = start.AddMinutes(3);
        await s.Drain(databases.TenantAId);
        Assert.Equal(0, DlrCalls(s, id));
    }


    [InternalSqlFact]
    public async Task AnErrorForOneMessageDoesNotStopChecksForTheOthers()
    {
        await using var s = await Start(2);
        var start = s.Clock.Instant;
        var batch = await s.Create();
        await s.Drain(databases.TenantAId);
        await using var ids = new SqlConnection(databases.TenantA);
        var both = (await ids.QueryAsync<string>("SELECT messageid FROM dbo.sms_reminder_item WHERE batchid=@id ORDER BY finishedutc, id", new { id = batch.Id })).ToList();
        Assert.Equal(2, both.Count);
        var (first, second) = (both[0], both[1]); // checked in this order
        s.Gateway.Dlr = m => m == first ? """{"response-code":4093,"response-description":"Details Not Found"}"""
            : m == second ? """{"response-code":200,"delivery-description":"DeliveredToTerminal","delivery-time":"2026-08-29 15:05:00"}""" : """{"response-code":1008}""";
        s.Clock.Instant = start.AddMinutes(3); await s.Drain(databases.TenantAId);
        Assert.Equal(1, DlrCalls(s, first));
        Assert.Equal(1, DlrCalls(s, second));
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal("DeliveredToTerminal", await db.ExecuteScalarAsync<string?>("SELECT delivery FROM dbo.sms_reminder_item WHERE messageid=@second", new { second }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT dlrchecks FROM dbo.sms_reminder_item WHERE messageid=@first", new { first }));
    }
}
