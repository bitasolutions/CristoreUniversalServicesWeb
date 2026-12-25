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
        Assert.Equal(800m, (await M12.Read<ProfitLossReport>(await client.GetAsync("/api/reports/profit-loss?from=2001-03-01&to=2001-03-31"))).TotalIncome);
    }

    [InternalSqlFact]
    public async Task PnlIncomeMatchesIncomeScreen()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var d = new DateTime(2001, 4, 12);
        await Move(databases.TenantA, d, 1000, "CustomerPayment");
        await Move(databases.TenantA, d, 50, "CustomerPaymentEdit");
        await Move(databases.TenantA, d, 600, "InvoicePayment");
        await Move(databases.TenantA, d, -100, "Reversal");
        await Move(databases.TenantA, d, -300, "ExpensePaidNow");

        var report = await M12.Read<ProfitLossReport>(await client.GetAsync("/api/reports/profit-loss?from=2001-04-01&to=2001-04-30"));
        Assert.Equal([new ProfitLossLine("Regular payments", 1050m), new ProfitLossLine("Invoice payments", 500m)], report.Income);
        Assert.Equal(1550m, report.TotalIncome);
        var income = await M12.Read<IncomePage>(await client.GetAsync("/api/money/income?from=2001-04-01&to=2001-04-30&take=100"));
        Assert.Equal(income.TotalAmount, report.TotalIncome);
        Assert.Equal(new DateTime(2001, 4, 1), report.From);
        Assert.Equal(new DateTime(2001, 4, 30), report.To);
    }

    [InternalSqlFact]
    public async Task PnlExpensesByTypeIncludeBillsAndUntyped()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var d = new DateTime(2001, 5, 8);
        var type = M12.Name("FUEL");
        await using (var db = new SqlConnection(databases.TenantA))
        {
            var id = await db.QuerySingleAsync<int>("INSERT dbo.expenses_category(expenses_category) OUTPUT inserted.id VALUES(@type)", new { type });
            await db.ExecuteAsync("INSERT dbo.monthly_expense(expenseid,amount,[date],username,expensememo) VALUES(@id,400,@d,'t','paid')", new { id, d });
            await db.ExecuteAsync("INSERT dbo.monthly_expense(expenseid,amount,[date],username,expensememo,onaccount) VALUES(@id,100,@d,'t','bill',1)", new { id, d });
            await db.ExecuteAsync("INSERT dbo.monthly_expense(expenseid,amount,[date],username,expensememo) VALUES(NULL,50,@d,'t','legacy')", new { d });
            await db.ExecuteAsync("INSERT dbo.monthly_expense(expenseid,amount,[date],username,expensememo) VALUES(@id,999,'2001-06-01','t','next month')", new { id });
        }
        await Move(databases.TenantA, d, 300, "CustomerPayment");

        var report = await M12.Read<ProfitLossReport>(await client.GetAsync("/api/reports/profit-loss?from=2001-05-01&to=2001-05-31"));
        Assert.Equal([new ProfitLossLine(type, 500m), new ProfitLossLine("No type", 50m)], report.Expenses);
        Assert.Equal(550m, report.TotalExpenses);
        Assert.Equal(300m, report.TotalIncome);
        Assert.Equal(-250m, report.Profit);
    }

    [InternalSqlFact]
    public async Task PnlValidates()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var reversed = await client.GetAsync("/api/reports/profit-loss?from=2001-03-31&to=2001-03-01");
        Assert.Equal(HttpStatusCode.BadRequest, reversed.StatusCode);
        Assert.Contains("Choose a from date on or before the to date.", await reversed.Content.ReadAsStringAsync());
        var long_ = await client.GetAsync("/api/reports/profit-loss?from=2001-01-01&to=2002-06-01");
        Assert.Equal(HttpStatusCode.BadRequest, long_.StatusCode);
        Assert.Contains("Choose at most one year.", await long_.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/reports/profit-loss?from=2001-01-01&to=2001-12-31")).StatusCode);
        var today = await M12.Read<ProfitLossReport>(await client.GetAsync("/api/reports/profit-loss"));
        Assert.Equal(1, today.From.Day);
        Assert.True(today.To >= today.From);
    }

    [InternalSqlFact]
    public async Task PnlNeedsBothPermissions()
    {
        const string url = "/api/reports/profit-loss?from=2001-07-01&to=2001-07-31";
        foreach (var (perms, expected) in new (string[], HttpStatusCode)[] {
            (["accounts.read"], HttpStatusCode.Forbidden), (["expenses.read"], HttpStatusCode.Forbidden),
            (["accounts.read", "expenses.read"], HttpStatusCode.OK) })
        {
            var (host, client) = await M12.SignIn(databases, perms); await using var _h = host; using var _c = client;
            Assert.Equal(expected, (await client.GetAsync(url)).StatusCode);
            // The printed P&L carries the company header, so P&L readers may read it without billing.read.
            Assert.Equal(expected, (await client.GetAsync("/api/billing/print-header")).StatusCode);
        }
        var (ah, ac) = await M12.SignIn(databases); await using var _ah = ah; using var _ac = ac;
        Assert.Equal(HttpStatusCode.OK, (await ac.GetAsync(url)).StatusCode);
    }
}
