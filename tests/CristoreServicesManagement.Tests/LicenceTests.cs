using System.Net;
using System.Net.Http.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using CristoreServicesManagement.Api.Platform;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;

namespace CristoreServicesManagement.Tests;

/// <summary>Owner 29 Dec 2026: a licence per company; an expired company is view only.</summary>
public class LicenceRulesTests
{
    private static readonly DateTime Today = new(2027, 3, 10);

    [Fact]
    public void StateFollowsTheEndDate()
    {
        Assert.Equal(LicenceState.NotSet, LicenceRules.State(null, Today));
        Assert.Equal(LicenceState.Active, LicenceRules.State(Today.AddDays(6), Today));
        Assert.Equal(LicenceState.EndsSoon, LicenceRules.State(Today.AddDays(5), Today));
        // The end date is the last usable day.
        Assert.Equal(LicenceState.EndsSoon, LicenceRules.State(Today, Today));
        Assert.Equal(LicenceState.Expired, LicenceRules.State(Today.AddDays(-1), Today));
        Assert.Equal(5, LicenceRules.DaysLeft(Today.AddDays(5), Today));
        Assert.Null(LicenceRules.DaysLeft(null, Today));
    }

    [Fact]
    public void ExtendingRunsFromTheEndDateUnlessItHasPassed()
    {
        Assert.Equal(new DateTime(2027, 6, 30), LicenceRules.Extend(new DateTime(2027, 3, 31), Today, 3));
        Assert.Equal(new DateTime(2027, 4, 10), LicenceRules.Extend(new DateTime(2027, 3, 1), Today, 1));
        Assert.Equal(new DateTime(2028, 3, 10), LicenceRules.Extend(null, Today, 12));
    }

    [Fact]
    public void RenewalInputIsChecked()
    {
        Assert.Throws<ArgumentException>(() => LicenceRules.Validate(Today.AddMonths(1), 0, 1, Today));
        Assert.Throws<ArgumentException>(() => LicenceRules.Validate(Today.AddMonths(1), 10.555m, 1, Today));
        Assert.Throws<ArgumentException>(() => LicenceRules.Validate(Today.AddMonths(1), 1500, 0, Today));
        Assert.Throws<ArgumentException>(() => LicenceRules.Validate(Today.AddMonths(1), 1500, 121, Today));
        Assert.Throws<ArgumentException>(() => LicenceRules.Validate(Today.AddYears(11), 1500, 1, Today));
        LicenceRules.Validate(Today.AddMonths(1), 1500.50m, 1, Today);
        // Peter may also end a licence early (a date already passed).
        LicenceRules.Validate(Today.AddDays(-1), 1500, 1, Today);
    }

    [Fact]
    public void TheDefaultLicenceIsOneDayAtFifteenHundred()
    {
        // Owner 29 Dec 2026: a company without a licence gets one day, KES 1,500 (renewed monthly by default).
        Assert.Equal(Today.AddDays(1), LicenceRules.DefaultEndsOn(Today));
        Assert.Equal((1500m, 1), (LicenceRules.DefaultCharge, LicenceRules.DefaultPeriodMonths));
    }

    [Fact]
    public void ExpiredMessageNamesTheEndDate() =>
        Assert.Equal("Licence expired on 9 Mar 2027. View only — contact Cristore to renew.", LicenceRules.ExpiredMessage(Today.AddDays(-1)));

    [Theory]
    [InlineData("/api/auth/logout", true)]
    [InlineData("/api/auth/change-password", true)]
    [InlineData("/api/platform/tenants", true)]
    [InlineData("/api/imports/customers/check", true)]
    [InlineData("/api/imports/estates/check", true)]
    [InlineData("/api/mpesa/payments/bulk-match/preview", true)]
    [InlineData("/api/sms-reminders/preview", true)]
    [InlineData("/api/sms-reminders/batches/7d1f6c1e-1111-4a5b-9c9d-000000000001/stop", true)]
    [InlineData("/api/pay/tenant-a/secret/c2b/confirm", true)]
    [InlineData("/api/imports/customers/save", false)]
    [InlineData("/api/estates", false)]
    [InlineData("/api/billing/payments", false)]
    [InlineData("/api/sms-reminders/batches", false)]
    [InlineData("/api/sms-reminders/batches/7d1f6c1e-1111-4a5b-9c9d-000000000001/send-next", false)]
    public void OnlyViewingAndSigningInStayOpenWhenExpired(string path, bool allowed) =>
        Assert.Equal(allowed, LicenceGate.AllowedWhenExpired(path));
}

[Collection("Internal tenant SQL")]
public class LicenceGateTests(IsolatedTenantDatabases databases)
{
    private Task SetLicence(DateTime? endsOn) => TestLicence.Set(databases.Master, databases.TenantAId, endsOn);

    [InternalSqlFact]
    public async Task AnExpiredCompanyIsViewOnly()
    {
        var (host, client) = await M12.SignIn(databases);
        await using var _ = host;
        var ended = DateTime.Today.AddDays(-1);
        await SetLicence(ended);
        try
        {
            var refused = await client.PostAsJsonAsync("/api/estates", new EstateInput("LX" + Random.Shared.Next(100, 999), "LICENCE TEST", 1, 300));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal(LicenceRules.ExpiredMessage(ended), (await refused.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/estates")).StatusCode);
            var licence = await M12.Read<LicenceView>(await client.GetAsync("/api/licence"));
            Assert.Equal(("Expired", ended, -1), (licence.State, licence.EndsOn, licence.DaysLeft));
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/auth/logout", new { })).StatusCode);
        }
        finally { await SetLicence(null); }
    }

    [InternalSqlFact]
    public async Task RenewingReopensChangesAtOnce()
    {
        var (host, client) = await M12.SignIn(databases);
        await using var _ = host;
        await SetLicence(DateTime.Today.AddDays(-3));
        try
        {
            var code = "LR" + Random.Shared.Next(100, 999);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/estates", new EstateInput(code, "LICENCE RENEW", 1, 300))).StatusCode);
            await SetLicence(DateTime.Today);
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/estates", new EstateInput(code, "LICENCE RENEW", 1, 300))).StatusCode);
            var licence = await M12.Read<LicenceView>(await client.GetAsync("/api/licence"));
            Assert.Equal(("EndsSoon", 0), (licence.State, licence.DaysLeft));
        }
        finally { await SetLicence(null); }
    }

    [InternalSqlFact]
    public async Task NoLicenceSetMeansActive()
    {
        var (host, client) = await M12.SignIn(databases);
        await using var _ = host;
        var licence = await M12.Read<LicenceView>(await client.GetAsync("/api/licence"));
        Assert.Equal("NotSet", licence.State);
        Assert.Null(licence.EndsOn);
    }

    [InternalSqlFact]
    public async Task ExpiryIsCheckedInEastAfricaTime()
    {
        // 22:30 UTC on 9 Mar is already 10 Mar in Nairobi, so a licence ending 9 Mar has expired.
        var host = new TenantApiHost(databases) { Clock = new FixedClock(new DateTimeOffset(2027, 3, 9, 22, 30, 0, TimeSpan.Zero)) };
        await using var _ = host;
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        await SetLicence(new DateTime(2027, 3, 9));
        try
        {
            var licence = await M12.Read<LicenceView>(await client.GetAsync("/api/licence"));
            Assert.Equal("Expired", licence.State);
        }
        finally { await SetLicence(null); }
    }

    [InternalSqlFact]
    public async Task UnlicensedCompaniesGetTheDefaultLicenceOnce()
    {
        var kept = DateTime.Today.AddMonths(2);
        await SetLicence(kept);
        await TestLicence.Set(databases.Master, databases.TenantBId, null);
        try
        {
            // Twice: the second run must change nothing.
            await IsolatedTenantDatabases.Script(databases.Master, "database/migrations/sqlserver/master/0004_default_licences.sql");
            await IsolatedTenantDatabases.Script(databases.Master, "database/migrations/sqlserver/master/0004_default_licences.sql");
            await using var db = new SqlConnection(databases.Master);
            var rows = (await db.QueryAsync<(Guid TenantId, DateTime EndsOn, decimal Charge, int PeriodMonths)>(
                "SELECT TenantId,EndsOn,Charge,PeriodMonths FROM platform.TenantLicences WHERE TenantId IN @ids",
                new { ids = new[] { databases.TenantAId, databases.TenantBId } })).ToDictionary(r => r.TenantId);
            Assert.Equal(kept, rows[databases.TenantAId].EndsOn);
            var tomorrow = BusinessTime.Today(DateTimeOffset.UtcNow).AddDays(1);
            Assert.Equal((tomorrow, 1500m, 1), (rows[databases.TenantBId].EndsOn, rows[databases.TenantBId].Charge, rows[databases.TenantBId].PeriodMonths));
            Assert.Equal(1, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM platform.TenantLicenceHistory WHERE TenantId=@id AND RecordedBy=N'system'", new { id = databases.TenantBId }));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM platform.TenantLicenceHistory WHERE TenantId=@id", new { id = databases.TenantAId }));
        }
        finally
        {
            await SetLicence(null);
            await TestLicence.Set(databases.Master, databases.TenantBId, null);
        }
    }

    private sealed class FixedClock(DateTimeOffset instant) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => instant;
    }
}

/// <summary>Sets or clears a company's licence straight in the test master (null = no licence, the state other tests expect).</summary>
internal static class TestLicence
{
    public static async Task Set(string master, Guid tenantId, DateTime? endsOn)
    {
        await using var db = new SqlConnection(master);
        await db.ExecuteAsync(endsOn is null
            ? "DELETE platform.TenantLicenceHistory WHERE TenantId=@tenantId; DELETE platform.TenantLicences WHERE TenantId=@tenantId;"
            : """
              UPDATE platform.TenantLicences SET EndsOn=@endsOn WHERE TenantId=@tenantId;
              IF @@ROWCOUNT=0 INSERT platform.TenantLicences(TenantId,EndsOn,Charge,PeriodMonths) VALUES(@tenantId,@endsOn,1000,1);
              """, new { tenantId, endsOn });
    }
}
