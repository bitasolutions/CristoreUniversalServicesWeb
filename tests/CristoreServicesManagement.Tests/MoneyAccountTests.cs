using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M12 money accounts: seeded Petty cash and Mobile money, bank accounts, balances = opening balance + movements.
[Collection("Internal tenant SQL")]
public sealed class MoneyAccountTests(IsolatedTenantDatabases databases)
{
    private static readonly string[] NewPermissions = ["invoices.read", "invoices.write", "payments.receive", "accounts.read", "accounts.write"];

    [InternalSqlFact]
    public async Task MigrationSeedsTwoDefaultAccountsCountersAndPermissionsAndReplays()
    {
        foreach (var tenant in new[] { databases.TenantA, databases.TenantB })
        {
            await using var db = new SqlConnection(tenant);
            var accounts = (await db.QueryAsync<(string Name, string Kind)>("SELECT name, kind FROM dbo.money_account WHERE kind IN ('Cash','MobileMoney')")).ToList();
            Assert.Contains(("Petty cash", "Cash"), accounts);
            Assert.Contains(("Mobile money", "MobileMoney"), accounts);
            Assert.Equal(2, accounts.Count);
            var counters = (await db.QueryAsync<string>("SELECT kind FROM dbo.document_counter")).ToHashSet();
            Assert.Contains("Invoice", counters); Assert.Contains("Receipt", counters);
            var granted = (await db.QueryAsync<string>("SELECT Permission FROM app.RolePermissions WHERE RoleCode = N'user'")).ToHashSet();
            foreach (var p in NewPermissions) Assert.Contains(p, granted);

            var before = await db.QuerySingleAsync<(int Accounts, int Counters)>("SELECT (SELECT COUNT(*) FROM dbo.money_account), (SELECT SUM(nextnumber) FROM dbo.document_counter)");
            await IsolatedTenantDatabases.Script(tenant, "database/universal/013_invoices_receipts_accounts.sql");
            var after = await db.QuerySingleAsync<(int Accounts, int Counters)>("SELECT (SELECT COUNT(*) FROM dbo.money_account), (SELECT SUM(nextnumber) FROM dbo.document_counter)");
            Assert.Equal(before, after);

            var duplicate = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(
                "INSERT dbo.money_account(name, kind, openingdate, createdby, createdutc) VALUES('Second cash', 'Cash', '2026-01-01', 'test', SYSUTCDATETIME())"));
            Assert.Equal(2601, duplicate.Number);
        }
    }

    [InternalSqlFact]
    public async Task BankAccountsAreAddedEditedAndDefaultsAreProtected()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var name = M12.Name("bank");
        var bank = await M12.Read<MoneyAccountView>(await client.PostAsJsonAsync("/api/money-accounts",
            new MoneyAccountInput(name, "Synthetic Bank", "0011223344", 5000, M12.Today, true)), HttpStatusCode.Created);
        Assert.Equal(("Bank", 5000m, 5000m), (bank.Kind, bank.OpeningBalance, bank.Balance));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/money-accounts", new MoneyAccountInput(name.ToLowerInvariant(), null, null, 0, M12.Today, true))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/money-accounts", new MoneyAccountInput(M12.Name("b"), null, null, 1.005m, M12.Today, true))).StatusCode);

        var accounts = await M12.Read<List<MoneyAccountView>>(await client.GetAsync("/api/money-accounts"));
        var petty = accounts.Single(a => a.Kind == "Cash");
        var mobile = accounts.Single(a => a.Kind == "MobileMoney");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/money-accounts/{petty.Id}",
            new MoneyAccountUpdate(petty.Version, new MoneyAccountInput("Cash box", null, null, petty.OpeningBalance, petty.OpeningDate, true)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/money-accounts/{mobile.Id}",
            new MoneyAccountUpdate(mobile.Version, new MoneyAccountInput(mobile.Name, null, null, mobile.OpeningBalance, mobile.OpeningDate, false)))).StatusCode);
        var changed = await M12.Read<MoneyAccountView>(await client.PutAsJsonAsync($"/api/money-accounts/{petty.Id}",
            new MoneyAccountUpdate(petty.Version, new MoneyAccountInput(petty.Name, null, null, petty.OpeningBalance + 300, petty.OpeningDate, true))));
        Assert.Equal(petty.Balance + 300, changed.Balance);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"/api/money-accounts/{petty.Id}",
            new MoneyAccountUpdate(petty.Version, new MoneyAccountInput(petty.Name, null, null, 0, petty.OpeningDate, true)))).StatusCode);
        await M12.Read<MoneyAccountView>(await client.PutAsJsonAsync($"/api/money-accounts/{petty.Id}",
            new MoneyAccountUpdate(changed.Version, new MoneyAccountInput(petty.Name, null, null, petty.OpeningBalance, petty.OpeningDate, true))));
        var renamed = await M12.Read<MoneyAccountView>(await client.PutAsJsonAsync($"/api/money-accounts/{bank.Id}",
            new MoneyAccountUpdate(bank.Version, new MoneyAccountInput(name + " X", "Synthetic Bank", "0011223344", 5000, M12.Today, false))));
        Assert.False(renamed.Active);

        var (readerHost, reader) = await M12.SignIn(databases, "accounts.read"); await using var _rh = readerHost; using var _r = reader;
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/money-accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/money-accounts", new MoneyAccountInput(M12.Name("b"), null, null, 0, M12.Today, true))).StatusCode);
        var (noneHost, none) = await M12.SignIn(databases, []); await using var _nh = noneHost; using var _n = none;
        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync("/api/money-accounts")).StatusCode);
    }

    [InternalSqlFact]
    public async Task BalanceIsOpeningPlusMovements()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var bank = await M12.Read<MoneyAccountView>(await client.PostAsJsonAsync("/api/money-accounts",
            new MoneyAccountInput(M12.Name("bank"), null, null, 5000, M12.Today.AddDays(-10), true)), HttpStatusCode.Created);
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("""
                INSERT dbo.money_movement(accountid,[date],amount,sourcekind,sourceid,description,username,recordedutc)
                VALUES(@Id,@d1,200,'InvoicePayment',1,'In','test',SYSUTCDATETIME()),(@Id,@d2,-50,'ExpensePayment',1,'Out','test',SYSUTCDATETIME())
                """, new { bank.Id, d1 = M12.Today.AddDays(-2), d2 = M12.Today.AddDays(-1) });
        var page = await M12.Read<MoneyMovementPage>(await client.GetAsync($"/api/money-accounts/{bank.Id}/movements?skip=0&take=15"));
        Assert.Equal((2, 5000m, 5150m), (page.Total, page.OpeningBalance, page.Balance));
        Assert.Equal([(0m, 50m, 5150m), (200m, 0m, 5200m)], page.Items.Select(m => (m.In, m.Out, m.Balance)).ToList());
        Assert.Equal(5150m, (await M12.Read<List<MoneyAccountView>>(await client.GetAsync("/api/money-accounts"))).Single(a => a.Id == bank.Id).Balance);
    }

    [InternalSqlFact]
    public async Task IncomeListsRegularAndInvoicePaymentsNetOfReversals()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var from = new DateTime(2026, 2, 13);
        var window = $"/api/money/income?from={from:yyyy-MM-dd}&to={M12.Today:yyyy-MM-dd}&take=100";
        var before = await M12.Read<IncomePage>(await client.GetAsync(window));
        var regularBefore = await M12.Read<IncomePage>(await client.GetAsync(window + "&source=regular"));

        var estate = await M13.Estate(databases.TenantA);
        var account = await M13.Customer(databases.TenantA, estate, 500);
        await M13.Row(databases.TenantA, account, 2026, 500, 0, 0);
        await M12.Read<RegularPaymentView>(await client.PostAsJsonAsync("/api/billing/payments", new RegularPaymentInput(account, from, 1000, "Cash", null, null, null, 2026, 1)), HttpStatusCode.Created);
        var wrong = await M12.Read<RegularPaymentView>(await client.PostAsJsonAsync("/api/billing/payments",
            new RegularPaymentInput(account, from, 200, "M-Pesa", null, "QI" + Guid.NewGuid().ToString("N")[..8], null, 2026, 2)), HttpStatusCode.Created);
        await M12.Read<RegularPaymentView>(await client.PostAsJsonAsync($"/api/billing/payments/{wrong.Id}/reverse", new RegularPaymentReverseInput("Wrong")));
        var credit = await Customers.Create(databases.TenantA, "Credit");
        var invoice = await M12.Read<InvoiceView>(await client.PostAsJsonAsync("/api/invoices",
            new InvoiceInput(credit.Id, from, null, null, [new InvoiceLineInput(null, "Synthetic service", 1, 600)])), HttpStatusCode.Created);
        await M12.Read<ReceiptView>(await client.PostAsJsonAsync("/api/receipts",
            new ReceiptInput(credit.Id, from, 600, "M-Pesa", null, "QJ" + Guid.NewGuid().ToString("N")[..8], null, null)), HttpStatusCode.Created);
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("INSERT dbo.money_movement(accountid,[date],amount,sourcekind,sourceid,description,username,recordedutc) SELECT id,@from,-300,'ExpensePaidNow',1,'Expense','t',SYSUTCDATETIME() FROM dbo.money_account WHERE kind='Cash'", new { from });

        var after = await M12.Read<IncomePage>(await client.GetAsync(window));
        Assert.Equal(1600m, after.TotalAmount - before.TotalAmount);
        decimal By(IncomePage p, string name) => p.ByAccount.Where(a => a.AccountName == name).Sum(a => a.Amount);
        Assert.Equal(1000m, By(after, "Petty cash") - By(before, "Petty cash"));
        Assert.Equal(600m, By(after, "Mobile money") - By(before, "Mobile money"));
        Assert.DoesNotContain(after.Items, l => l.Description == "Expense");
        Assert.Contains(after.Items, l => l.Source == "Invoice payment" && l.SourceId > 0 && l.Amount == 600m);
        var regularAfter = await M12.Read<IncomePage>(await client.GetAsync(window + "&source=regular"));
        Assert.Equal(1000m, regularAfter.TotalAmount - regularBefore.TotalAmount);
        Assert.All(regularAfter.Items, l => Assert.Equal("Regular payment", l.Source));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(window + "&source=other")).StatusCode);
        _ = invoice;
    }
}

/// <summary>Shared M12 test helpers: sign in as admin or as a user holding exactly the given permissions.</summary>
internal static class M12
{
    public static readonly DateTime Today = DateTime.Today;
    public static string Name(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..24].ToUpperInvariant();

    public static async Task<(TenantApiHost Host, HttpClient Client)> SignIn(IsolatedTenantDatabases databases, params string[]? permissions)
    {
        var host = new TenantApiHost(databases);
        var user = await host.Seed(permissions is null ? "admin" : IsolatedTenantDatabases.NoPermissionRole);
        if (permissions is not null)
        {
            await using var db = new SqlConnection(databases.TenantA);
            foreach (var p in permissions) await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,@p)", new { user.Id, p });
        }
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client);
    }

    public static Task<(TenantApiHost Host, HttpClient Client)> SignIn(IsolatedTenantDatabases databases) => SignIn(databases, null);

    public static async Task<T> Read<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
