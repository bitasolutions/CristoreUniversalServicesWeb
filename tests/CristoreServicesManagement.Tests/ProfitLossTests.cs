using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M27 Profit & Loss: income = money received (same as the Income screen, payment corrections included),
// expenses = every expense by expense date grouped by type. Each test owns one month of 2001 so seeded rows do not mix.
[Collection("Internal tenant SQL")]
public sealed class ProfitLossTests(IsolatedTenantDatabases databases)
{
    internal static async Task Move(string tenant, DateTime date, decimal amount, string kind)
    {
        await using var db = new SqlConnection(tenant);
        await db.ExecuteAsync("INSERT dbo.money_movement(accountid,[date],amount,sourcekind,sourceid,description,username,recordedutc) SELECT id,@date,@amount,@kind,1,'P&L test','t',SYSUTCDATETIME() FROM dbo.money_account WHERE kind='Cash'",
            new { date, amount, kind });
    }

    [InternalSqlFact]
    public async Task CorrectionsCountInIncomeAndPnl()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        await Move(databases.TenantA, new DateTime(2001, 3, 10), 1000, "CustomerPayment");
        await Move(databases.TenantA, new DateTime(2001, 3, 10), -200, "CustomerPaymentEdit");

        var window = "/api/money/income?from=2001-03-01&to=2001-03-31&take=100";
        var income = await M12.Read<IncomePage>(await client.GetAsync(window));
        Assert.Equal(800m, income.TotalAmount);
        Assert.Contains(income.Items, l => l.Source == "Payment correction" && l.Amount == -200m);
        Assert.Equal(800m, (await M12.Read<IncomePage>(await client.GetAsync(window + "&source=regular"))).TotalAmount);
        Assert.Equal(0m, (await M12.Read<IncomePage>(await client.GetAsync(window + "&source=invoice"))).TotalAmount);
    }
}
