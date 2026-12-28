using System.Data.Common;
using System.Net;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

/// <summary>Opens one fixed isolated tenant database, for calling a store directly (background work has no HTTP request).</summary>
internal sealed class FixedTenant(string connectionString) : ITenantConnectionFactory
{
    public async Task<DbConnection> OpenAsync(CancellationToken ct) { var c = new SqlConnection(connectionString); await c.OpenAsync(ct); return c; }
}

[Collection("Internal tenant SQL")]
public sealed class AutomationLogTests(IsolatedTenantDatabases databases)
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Instant { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Instant;
    }

    private static string Tag() => "LOG" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    [InternalSqlFact]
    public async Task EntriesAreListedNewestFirstFilteredByEatDateKindAndSearch()
    {
        var tag = Tag(); var clock = new Clock();
        IAutomationLog log = new SqlAutomationStore(new FixedTenant(databases.TenantA), clock, new NoSms());
        clock.Instant = DateTimeOffset.UtcNow.AddDays(-1);
        await log.Write(new(AutomationKinds.AccountSms, "done", null, tag + "-OLD", "0700000001", "ACCOUNT NUMBER", "yesterday " + tag, null), CancellationToken.None);
        clock.Instant = DateTimeOffset.UtcNow.AddMinutes(-2);
        await log.Write(new(AutomationKinds.Numbers, "done", null, null, null, null, "numbers " + tag, null), CancellationToken.None);
        clock.Instant = DateTimeOffset.UtcNow.AddMinutes(-1);
        await log.Write(new(AutomationKinds.AccountSms, "skipped", null, tag + "-NEW", "0700000002", null, "today sms " + tag, null), CancellationToken.None);

        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            var today = await M12.Read<AutomationLogPage>(await client.GetAsync($"/api/automation-log?search={tag}"));
            Assert.Equal(2, today.Total);
            Assert.Equal(["today sms " + tag, "numbers " + tag], today.Items.Select(x => x.Message));
            Assert.Equal("skipped", today.Items[0].Status);

            var sms = await M12.Read<AutomationLogPage>(await client.GetAsync($"/api/automation-log?search={tag}&kind=account-sms"));
            Assert.Equal(tag + "-NEW", Assert.Single(sms.Items).Account);

            var from = DateTime.UtcNow.AddHours(3).AddDays(-1).ToString("yyyy-MM-dd");
            var both = await M12.Read<AutomationLogPage>(await client.GetAsync($"/api/automation-log?from={from}&search={tag}"));
            Assert.Equal(3, both.Total);

            var byAccount = await M12.Read<AutomationLogPage>(await client.GetAsync($"/api/automation-log?from={from}&search={tag}-OLD"));
            Assert.Equal("yesterday " + tag, Assert.Single(byAccount.Items).Message);
        }
    }

    [InternalSqlFact]
    public async Task ReadingNeedsSettingsReadAndNeverShowsAnotherTenant()
    {
        var tag = Tag();
        await using (var b = new SqlConnection(databases.TenantB))
            await b.ExecuteAsync("INSERT dbo.automation_log(recordedutc,kind,status,message) VALUES(SYSUTCDATETIME(),'numbers','done',@m)", new { m = "tenant b " + tag });
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
            Assert.Equal(0, (await M12.Read<AutomationLogPage>(await client.GetAsync($"/api/automation-log?search={tag}"))).Total);

        var (h2, c2) = await M12.SignIn(databases, "customers.read");
        await using (h2) using (c2)
            Assert.Equal(HttpStatusCode.Forbidden, (await c2.GetAsync("/api/automation-log")).StatusCode);
    }
}

internal sealed class NoSms : ISmsApiSender
{
    public Task<SmsApiConfiguration> Configuration(CancellationToken ct) => Task.FromResult(new SmsApiConfiguration("x", "SENDER", "No gateway in this test."));
    public Task<SmsApiResult> Send(string mobile, string message, string? expectedVersion, CancellationToken ct) => throw new InvalidOperationException("No SMS expected.");
    public Task<decimal?> Balance(CancellationToken ct) => Task.FromResult<decimal?>(null);
    public Task<SmsDelivery?> Delivery(string messageId, CancellationToken ct) => Task.FromResult<SmsDelivery?>(null);
    public Task<IReadOnlyDictionary<int, SmsApiResult>> SendBulk(IReadOnlyList<SmsBulkMessage> messages, string? expectedVersion, CancellationToken ct) => throw new InvalidOperationException("No SMS expected.");
}
