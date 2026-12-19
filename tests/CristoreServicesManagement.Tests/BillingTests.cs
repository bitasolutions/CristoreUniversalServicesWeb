using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M13 regular-customer billing: preview, generation and the run log on the desktop balance/customer_statement tables.
[Collection("Internal tenant SQL")]
public sealed class BillingTests(IsolatedTenantDatabases databases)
{
    private static readonly string[] BillingPermissions = ["billing.read", "billing.generate", "billing.payments", "billing.reverse"];
    private static readonly string[] BillingTables = ["billing_run", "billing_run_line", "regular_payment", "regular_payment_reversal", "regular_payment_effect"];

    [InternalSqlFact]
    public async Task MigrationAddsBillingTablesPermissionsAndReplays()
    {
        foreach (var tenant in new[] { databases.TenantA, databases.TenantB })
        {
            await using var db = new SqlConnection(tenant);
            var tables = (await db.QueryAsync<string>("SELECT name FROM sys.tables WHERE schema_id = SCHEMA_ID('dbo')")).ToHashSet();
            foreach (var t in BillingTables) Assert.Contains(t, tables);
            var granted = (await db.QueryAsync<string>("SELECT Permission FROM app.RolePermissions WHERE RoleCode = N'user'")).ToHashSet();
            foreach (var p in BillingPermissions) Assert.Contains(p, granted);

            await db.OpenAsync();
            await using (var tx = (SqlTransaction)await db.BeginTransactionAsync())
            {
                var account = await db.QuerySingleAsync<int>("SELECT TOP 1 id FROM dbo.money_account", transaction: tx);
                const string insert = "INSERT dbo.money_movement(accountid,[date],amount,sourcekind,sourceid,description,username,recordedutc) VALUES(@account,'2026-01-01',1,@kind,1,'t','t',SYSUTCDATETIME())";
                await db.ExecuteAsync(insert, new { account, kind = "CustomerPayment" }, tx);
                var bogus = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(insert, new { account, kind = "Bogus" }, tx));
                Assert.Equal(547, bogus.Number);
            }

            const string shape = "SELECT (SELECT COUNT(*) FROM app.RolePermissions), (SELECT COUNT(*) FROM sys.tables)";
            var before = await db.QuerySingleAsync<(int, int)>(shape);
            await IsolatedTenantDatabases.Script(tenant, "database/universal/014_regular_billing.sql");
            Assert.Equal(before, await db.QuerySingleAsync<(int, int)>(shape));
        }
    }
}
