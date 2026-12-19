using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M11 expenses with simple payables, expense types (seed + unique names), suppliers, services and receivables.
[Collection("Internal tenant SQL")]
public sealed class ExpenseTests(IsolatedTenantDatabases databases)
{
    private static string Name(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..24].ToUpperInvariant();
    private static readonly DateTime Today = DateTime.Today;

    private async Task<(TenantApiHost Host, HttpClient Client)> SignIn(string role = "admin")
    {
        var host = new TenantApiHost(databases);
        var user = await host.Seed(role);
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client);
    }

    private static async Task<T> Read<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [InternalSqlFact]
    public async Task SeedAddsOnlyNewTypesToAnExistingListAndAllTwelveToAnEmptyOne()
    {
        await using var db = new SqlConnection(databases.TenantA);
        var names = (await db.QueryAsync<string>("SELECT expenses_category FROM dbo.expenses_category")).ToHashSet();
        foreach (var added in new[] { "COMMISSIONS", "PAPERS", "SUBSCRIPTIONS", "SAFARICOM CHARGES", "REPAIRS" }) Assert.Contains(added, names);
        foreach (var skipped in new[] { "SALARIES", "BULK SMS PURCHASES", "FEES AND LICENSES", "VEHICLE REPAIRS" }) Assert.DoesNotContain(skipped, names);
        Assert.Single(names, n => n == "FUEL");

        // An empty list (new database) gets all 12; replaying the script adds nothing.
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        await db.ExecuteAsync("DELETE FROM dbo.expenses_category", transaction: tx);
        var empty = await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.expenses_category", transaction: tx);
        if (empty == 0)
        {
            var seed = File.ReadAllText(Path.Combine(IsolatedTenantDatabases.Root, "database/universal/012_expenses_payables.sql")).Split("\nGO", StringSplitOptions.RemoveEmptyEntries)
                .Single(b => b.Contains("INSERT @seed"));
            await db.ExecuteAsync(seed, transaction: tx);
            Assert.Equal(12, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.expenses_category", transaction: tx));
            await db.ExecuteAsync(seed, transaction: tx);
            Assert.Equal(12, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.expenses_category", transaction: tx));
        }
        await tx.RollbackAsync();
    }

    [InternalSqlFact]
    public async Task TypeServiceAndSupplierNamesAreUniqueAndStaleChecked()
    {
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        var typeName = Name("type");
        var type = await Read<NamedItemView>(await client.PostAsJsonAsync("/api/expense-types", new NamedItemInput($"  {typeName.ToLowerInvariant()}  ")), HttpStatusCode.Created);
        Assert.Equal(typeName, type.Name);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/expense-types", new NamedItemInput(typeName))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/expense-types", new NamedItemInput("fuel"))).StatusCode);
        var renamed = await Read<NamedItemView>(await client.PutAsJsonAsync($"/api/expense-types/{type.Id}", new NamedItemUpdate(type.Version, new NamedItemInput(typeName + " X"))));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"/api/expense-types/{type.Id}", new NamedItemUpdate(type.Version, new NamedItemInput("other")))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/expense-types/{type.Id}", new NamedItemUpdate(renamed.Version, new NamedItemInput("FUEL")))).StatusCode);

        var serviceName = Name("service");
        var service = await Read<ServiceView>(await client.PostAsJsonAsync("/api/services", new ServiceInput(serviceName, 350.5m)), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/services", new ServiceInput(serviceName.ToLowerInvariant(), 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/services", new ServiceInput(Name("s"), -1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/services", new ServiceInput(Name("s"), 1.005m))).StatusCode);
        var changed = await Read<ServiceView>(await client.PutAsJsonAsync($"/api/services/{service.Id}", new ServiceUpdate(service.Version, new ServiceInput(serviceName, 400))));
        Assert.Equal(400, changed.Charges);

        var supplierName = Name("supplier");
        var supplier = await Read<SupplierView>(await client.PostAsJsonAsync("/api/suppliers", new SupplierInput(supplierName, "0712 345 678", "Fuel station")), HttpStatusCode.Created);
        Assert.True(supplier.Active);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/suppliers", new SupplierInput(supplierName.ToLowerInvariant(), null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/suppliers", new SupplierInput(Name("s"), "07x", null))).StatusCode);

        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(2, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityType=N'Service' AND EntityId=@Id", service));
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityType=N'Supplier' AND EntityId=@Id", supplier));
    }

    [InternalSqlFact]
    public async Task PaidNowExpenseNeedsAModeBillsArePaidInPartsAndPaidExpensesAreFinal()
    {
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        var types = await client.GetFromJsonAsync<List<NamedItemView>>("/api/expense-types");
        var fuel = types!.Single(t => t.Name == "FUEL");
        var supplier = await Read<SupplierView>(await client.PostAsJsonAsync("/api/suppliers", new SupplierInput(Name("station"), null, null)), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/expenses", new ExpenseInput(fuel.Id, 100, Today, null, null, false, null, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/expenses", new ExpenseInput(fuel.Id, 100, Today.AddDays(1), null, null, false, null, "Cash", null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/expenses", new ExpenseInput(fuel.Id, 0, Today, null, null, false, null, "Cash", null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/expenses", new ExpenseInput(fuel.Id, 100, Today, null, null, true, null, null, null))).StatusCode); // bill needs a supplier

        var paid = await Read<ExpenseView>(await client.PostAsJsonAsync("/api/expenses", new ExpenseInput(fuel.Id, 1500, Today, "Lorry fuel", null, false, null, "m-pesa", "QWE123")), HttpStatusCode.Created);
        Assert.Equal(("Paid", "M-Pesa", 0m, 1500m), (paid.Status, paid.PaymentMode, paid.Balance, paid.Paid));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/expenses/{paid.Id}/payments", new ExpensePaymentInput(paid.Version, 10, Today, "Cash", null))).StatusCode);
        // A paid expense is final: it cannot be edited.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/expenses/{paid.Id}", new ExpenseUpdate(paid.Version,
            new ExpenseInput(fuel.Id, 1600, Today, "Lorry fuel", null, false, null, "Cash", null)))).StatusCode);

        var bill = await Read<ExpenseView>(await client.PostAsJsonAsync("/api/expenses",
            new ExpenseInput(fuel.Id, 5000, Today.AddDays(-10), "Monthly fuel account", supplier.Id, true, Today.AddDays(-1), "Cash", "ignored")), HttpStatusCode.Created);
        Assert.Equal(("Overdue", 5000m, (string?)null), (bill.Status, bill.Balance, bill.PaymentMode));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/expenses/{bill.Id}/payments", new ExpensePaymentInput(bill.Version, 6000, Today, "Cash", null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/expenses/{bill.Id}/payments", new ExpensePaymentInput(bill.Version, 100, Today.AddDays(-11), "Cash", null))).StatusCode);
        var part = await Read<ExpenseView>(await client.PostAsJsonAsync($"/api/expenses/{bill.Id}/payments", new ExpensePaymentInput(bill.Version, 2000, Today, "Bank transfer", "TRF1", await BankAccount(client))));
        Assert.Equal((2000m, 3000m, 1), (part.Paid, part.Balance, part.Payments.Count));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/expenses/{bill.Id}/payments", new ExpensePaymentInput(bill.Version, 100, Today, "Cash", null))).StatusCode);

        var payables = (await client.GetFromJsonAsync<PayablesView>("/api/payables"))!;
        Assert.Contains(payables.Bills, b => b.Id == bill.Id && b.Balance == 3000);
        Assert.Equal(3000, payables.Suppliers.Single(s => s.SupplierId == supplier.Id).Balance);
        Assert.Equal(3000, (await client.GetFromJsonAsync<List<SupplierView>>("/api/suppliers"))!.Single(s => s.Id == supplier.Id).Owed);

        // Edits keep the payments consistent.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/expenses/{bill.Id}", new ExpenseUpdate(part.Version,
            new ExpenseInput(fuel.Id, 1000, part.Date, null, supplier.Id, true, null, null, null)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/expenses/{bill.Id}", new ExpenseUpdate(part.Version,
            new ExpenseInput(fuel.Id, 5000, part.Date, null, supplier.Id, false, null, "Cash", null)))).StatusCode);

        // A part-paid bill can still be corrected.
        var edited = await Read<ExpenseView>(await client.PutAsJsonAsync($"/api/expenses/{bill.Id}", new ExpenseUpdate(part.Version,
            new ExpenseInput(fuel.Id, 5000, part.Date, "Fuel account, corrected", supplier.Id, true, null, null, null))));
        Assert.Equal(("Fuel account, corrected", "Part paid"), (edited.Memo, edited.Status));

        var full = await Read<ExpenseView>(await client.PostAsJsonAsync($"/api/expenses/{bill.Id}/payments", new ExpensePaymentInput(edited.Version, 3000, Today, "Cash", null)));
        Assert.Equal(("Paid", 0m), (full.Status, full.Balance));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/expenses/{bill.Id}", new ExpenseUpdate(full.Version,
            new ExpenseInput(fuel.Id, 5000, full.Date, "late change", supplier.Id, true, null, null, null)))).StatusCode);
        Assert.DoesNotContain((await client.GetFromJsonAsync<PayablesView>("/api/payables"))!.Bills, b => b.Id == bill.Id);

        var unpaid = (await client.GetFromJsonAsync<ExpensePage>($"/api/expenses?status=unpaid&supplierId={supplier.Id}"))!;
        Assert.Equal(0, unpaid.Total);
        var all = (await client.GetFromJsonAsync<ExpensePage>($"/api/expenses?typeId={fuel.Id}&from={Today.AddDays(-30):yyyy-MM-dd}&to={Today:yyyy-MM-dd}"))!;
        Assert.Contains(all.Items, e => e.Id == paid.Id);

        await using var db = new SqlConnection(databases.TenantA);
        // Desktop-visible columns are filled as the desktop does (type id, amount, date, username, memo).
        var row = await db.QuerySingleAsync<(int Type, decimal Amount, string User, string Memo)>("SELECT expenseid, amount, username, expensememo FROM dbo.monthly_expense WHERE idmonthly_expense=@Id", paid);
        Assert.Equal((fuel.Id, 1500m, "Lorry fuel"), (row.Type, row.Amount, row.Memo));
        Assert.False(string.IsNullOrEmpty(row.User));
        Assert.Equal(2, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityType=N'Expense' AND EntityId=@Id AND Action=N'ExpensePaid'", bill));
    }

    private static async Task<int> BankAccount(HttpClient client) =>
        (await Read<MoneyAccountView>(await client.PostAsJsonAsync("/api/money-accounts", new MoneyAccountInput(Name("bank"), null, null, 0, Today, true)), HttpStatusCode.Created)).Id;

    private static async Task<decimal> Balance(HttpClient client, string kind) =>
        (await client.GetFromJsonAsync<List<MoneyAccountView>>("/api/money-accounts"))!.Single(a => a.Kind == kind).Balance;

    [InternalSqlFact]
    public async Task ExpensePaymentsMoveMoneyOutOfTheirAccount()
    {
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        var fuel = (await client.GetFromJsonAsync<List<NamedItemView>>("/api/expense-types"))!.First(t => t.Name == "FUEL");
        var supplier = await Read<SupplierView>(await client.PostAsJsonAsync("/api/suppliers", new SupplierInput(Name("supplier"), null, null)), HttpStatusCode.Created);
        var petty = await Balance(client, "Cash");
        var paid = await Read<ExpenseView>(await client.PostAsJsonAsync("/api/expenses", new ExpenseInput(fuel.Id, 1000, Today, null, null, false, null, "Cash", null)), HttpStatusCode.Created);
        Assert.Equal("Petty cash", paid.AccountName);
        Assert.Equal(petty - 1000, await Balance(client, "Cash"));

        var bill = await Read<ExpenseView>(await client.PostAsJsonAsync("/api/expenses", new ExpenseInput(fuel.Id, 900, Today, null, supplier.Id, true, null, null, null)), HttpStatusCode.Created);
        var mobile = await Balance(client, "MobileMoney");
        var part = await Read<ExpenseView>(await client.PostAsJsonAsync($"/api/expenses/{bill.Id}/payments", new ExpensePaymentInput(bill.Version, 400, Today, "M-Pesa", "QX1")));
        Assert.Equal("Mobile money", part.Payments.Single().AccountName);
        Assert.Equal(mobile - 400, await Balance(client, "MobileMoney"));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/expenses/{bill.Id}/payments", new ExpensePaymentInput(part.Version, 10, Today, "Cheque", "C1"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/expenses/{bill.Id}/payments", new ExpensePaymentInput(part.Version, 10, Today, "Bank transfer", "T1"))).StatusCode);
        var pettyId = (await client.GetFromJsonAsync<List<MoneyAccountView>>("/api/money-accounts"))!.Single(a => a.Kind == "Cash").Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/expenses/{bill.Id}/payments", new ExpensePaymentInput(part.Version, 10, Today, "Bank transfer", "T1", pettyId))).StatusCode);
        var bank = await BankAccount(client);
        var byBank = await Read<ExpenseView>(await client.PostAsJsonAsync($"/api/expenses/{bill.Id}/payments", new ExpensePaymentInput(part.Version, 500, Today, "bank transfer", "t2", bank)));
        Assert.Equal(("Paid", "Bank transfer"), (byBank.Status, byBank.Payments.Last().PaymentMode));
        Assert.Equal(-500m, (await client.GetFromJsonAsync<List<MoneyAccountView>>("/api/money-accounts"))!.Single(a => a.Id == bank).Balance);
    }

    [InternalSqlFact]
    public async Task DesktopExpensesCountAsPaid()
    {
        var (host, client) = await SignIn(); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        var legacy = await db.QuerySingleAsync<int>("INSERT dbo.monthly_expense(expenseid,amount,[date],username,expensememo) OUTPUT inserted.idmonthly_expense VALUES(NULL,250,@d,'desk','legacy')", new { d = Today });
        var view = (await client.GetFromJsonAsync<ExpenseView>($"/api/expenses/{legacy}"))!;
        Assert.Equal(("Paid", false, 0m), (view.Status, view.PayLater, view.Balance));

        // M12: receivables list invoices only (ReceiptTests.ReceivablesListInvoiceBalancesOnly).
    }

    [InternalSqlFact]
    public async Task PermissionsGuardReadWriteAndPay()
    {
        var (host, client) = await SignIn(IsolatedTenantDatabases.NoPermissionRole); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/expenses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/services")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/receivables")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/expenses/1/payments", new ExpensePaymentInput("x", 1, Today, "Cash", null))).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        var userRole = (await db.QueryAsync<string>("SELECT Permission FROM app.RolePermissions WHERE RoleCode=N'user'")).ToHashSet();
        foreach (var p in new[] { "expenses.read", "expenses.write", "expenses.pay", "services.read", "services.write" }) Assert.Contains(p, userRole);
    }
}
