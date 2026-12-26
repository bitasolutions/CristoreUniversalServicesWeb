using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Tests.AutoMatchTests;

namespace CristoreServicesManagement.Tests;

// M26 random scenarios: one press rehearses 5 payments for random customers (exact, more, less, another way, no match).
[Collection("Internal tenant SQL")]
public sealed class SimulatorScenarioTests(IsolatedTenantDatabases databases)
{
    private const string Url = "/api/automation/simulate/scenarios";
    private static readonly string[] Cases = ["Exact", "More", "Less", "Another way", "No match"];

    private async Task<S> Begin(bool paybill = true)
    {
        var s = await Start(databases, paybill, autoMatch: false);
        for (var i = 0; i < 5; i++)
        {
            var n = Random.Shared.Next(100000, 999999);
            await s.Payer($"TSTR{n}", null, NewPhone(), $"SCENARIO PAYER {n}", januaryPaid: i % 2 == 0 ? 0 : 100);
        }
        return s;
    }

    private static async Task<ScenarioRun> Run(S s, string mode = "paybill")
    {
        var response = await s.Client.PostAsJsonAsync(Url, new ScenarioInput(mode, true, true));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await M12.Read<ScenarioRun>(response);
    }

    [InternalSqlFact]
    public async Task ScenariosBuildExactMoreLess()
    {
        await using var s = await Begin();
        var run = await Run(s);
        Assert.True(run.Paybill);
        Assert.Equal(Cases, run.Items.Select(i => i.Case));
        var exact = run.Items[0];
        var owed = exact.Owed ?? 0;
        Assert.Equal(owed > 0 ? owed : 1000m, exact.Input.Amount);
        var more = run.Items[1];
        Assert.Equal((more.Owed is > 0 ? more.Owed.Value : 1000m) + 500m, more.Input.Amount);
        var less = run.Items[2];
        Assert.Equal(less.Owed is > 0 ? Math.Max(1m, Math.Floor(less.Owed.Value / 2)) : 500m, less.Input.Amount);
        Assert.Equal(5, run.Items.Take(4).Select(i => i.Account).Append("none").Distinct().Count());

        await using var db = new SqlConnection(s.Tenant);
        foreach (var item in run.Items.Take(3))
        {
            var typed = await db.QuerySingleAsync<string?>("SELECT ISNULL(NULLIF(SystemAccountNo,''), NULLIF(IdNo,'')) FROM dbo.customer WHERE account=@Account", new { item.Account });
            Assert.Equal(typed, item.Input.Account);
            Assert.Equal("paybill", item.Input.Mode);
        }
        Assert.Null(run.Items[3].Input.Account);
        Assert.NotNull(run.Items[3].Input.Phone);
        Assert.Null(run.Items[4].Account);
        Assert.Equal("SIM UNKNOWN PAYER", run.Items[4].Input.Name);
        // With auto matching pretended on, the no-match payment is not matched to anyone.
        Assert.Equal("skipped", run.Items[4].Result.Steps.Single(x => x.Key == "matched").State);
        Assert.Null(run.Items[4].Result.Posting);
    }

    [InternalSqlFact]
    public async Task ScenariosNoMatchUsesUnknownPhone()
    {
        await using var s = await Begin(paybill: false);
        var run = await Run(s, "buygoods");
        Assert.False(run.Paybill);
        var phone = PaymentIntakeRules.RealPhone(run.Items.Single(i => i.Case == "No match").Input.Phone);
        Assert.NotNull(phone);
        await using var db = new SqlConnection(s.Tenant);
        var owners = await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.customer WHERE RIGHT(LTRIM(RTRIM(contact1)),9)=@p OR RIGHT(LTRIM(RTRIM(contact2)),9)=@p", new { p = phone![1..] });
        Assert.Equal(0, owners);
        // Buy Goods sends the saved M-Pesa name (cases 1-3) and an unknown name for "Another way".
        Assert.All(run.Items, i => Assert.Equal("buygoods", i.Input.Mode));
        Assert.Equal("SIM UNKNOWN PAYER", run.Items[3].Input.Name);
    }

    [InternalSqlFact]
    public async Task ScenariosSaveNothing()
    {
        await using var s = await Begin();
        await using var db = new SqlConnection(s.Tenant);
        const string counts = """
            SELECT CONCAT((SELECT COUNT(*) FROM dbo.payment_inbox), '|', (SELECT COUNT(*) FROM dbo.mpesa_details), '|',
                (SELECT COUNT(*) FROM dbo.regular_payment), '|', (SELECT COUNT(*) FROM dbo.payment_receipt_queue), '|',
                (SELECT COUNT(*) FROM dbo.automation_log), '|', (SELECT TOP (1) CONCAT(AutoMatch, SendPaymentReceipt) FROM dbo.company_details ORDER BY idcompany))
            """;
        var before = await db.QuerySingleAsync<string>(counts);
        await Run(s);
        Assert.Equal(before, await db.QuerySingleAsync<string>(counts));
    }

    [InternalSqlFact]
    public async Task ScenariosValidateMode()
    {
        await using var s = await Begin();
        var response = await s.Client.PostAsJsonAsync(Url, new ScenarioInput(null, false, false));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Mode: paybill or buygoods.", await response.Content.ReadAsStringAsync());
    }

    [InternalSqlFact]
    public async Task ScenariosAreAdminOnly()
    {
        var (host, client) = await M12.SignIn(databases, "settings.read", "settings.write", "billing.read");
        await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Url, new ScenarioInput("paybill", false, false))).StatusCode);
    }
}
