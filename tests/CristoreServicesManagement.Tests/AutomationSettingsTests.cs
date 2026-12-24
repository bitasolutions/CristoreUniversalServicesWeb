using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

internal static class M21
{
    /// <summary>The collection shares one tenant database: put the company letter, counter and numbers back to "never used".</summary>
    public static async Task Reset(string tenant)
    {
        await using var db = new SqlConnection(tenant);
        await db.ExecuteAsync("""
            UPDATE dbo.customer SET SystemAccountNo=NULL WHERE SystemAccountNo IS NOT NULL;
            UPDATE dbo.document_counter SET nextnumber=1 WHERE kind='SysAccount';
            UPDATE dbo.company_details SET AccountPrefix=NULL,RequireIdNo=0;
            """);
    }

    public static async Task<AutomationSettingsView> Save(HttpClient client, string? prefix, bool requireIdNo = false)
    {
        var current = await M12.Read<AutomationSettingsView>(await client.GetAsync("/api/settings/automation"));
        return await M12.Read<AutomationSettingsView>(await client.PutAsJsonAsync("/api/settings/automation",
            new AutomationSettingsUpdate(current.Version, new(prefix, requireIdNo))));
    }
}

[Collection("Internal tenant SQL")]
public sealed class AutomationSettingsTests(IsolatedTenantDatabases databases)
{
    private async Task<string[]> Customers(int count)
    {
        var estate = await M13.Estate(databases.TenantA);
        var list = new string[count];
        for (var i = 0; i < count; i++) list[i] = await M13.Customer(databases.TenantA, estate, 100);
        return list;
    }

    private async Task<Dictionary<string, string?>> Numbers(params string[] accounts)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return (await db.QueryAsync<(string Account, string? No)>("SELECT account,SystemAccountNo FROM dbo.customer WHERE account IN @accounts", new { accounts }))
            .ToDictionary(x => x.Account, x => x.No);
    }

    [InternalSqlFact]
    public async Task AssigningNumbersFollowsCustomerOrderLogsAndOnlyNumbersNewCustomersOnRerun()
    {
        await M21.Reset(databases.TenantA);
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            var saved = await M21.Save(client, " k ");
            Assert.Equal("K", saved.AccountPrefix); Assert.False(saved.PrefixLocked); Assert.Equal(1, saved.NextNumber);
            var mine = await Customers(3);
            var result = await M12.Read<AssignNumbersResult>(await client.PostAsJsonAsync("/api/settings/automation/assign-numbers", new { }));
            Assert.True(result.Assigned >= 3);
            Assert.Equal("K1", result.First); Assert.Equal("K" + result.Assigned, result.Last);
            Assert.Equal(result.Assigned + 1, result.Settings.NextNumber); Assert.True(result.Settings.PrefixLocked);
            Assert.Equal(0, result.Settings.CustomersWithoutNumber);
            var numbers = await Numbers(mine);
            var values = mine.Select(a => int.Parse(numbers[a]![1..])).ToArray();
            Assert.Equal([values[0], values[0] + 1, values[0] + 2], values);

            var fourth = (await Customers(1))[0];
            var again = await M12.Read<AssignNumbersResult>(await client.PostAsJsonAsync("/api/settings/automation/assign-numbers", new { }));
            Assert.Equal(1, again.Assigned);
            Assert.Equal("K" + (result.Assigned + 1), (await Numbers(fourth))[fourth]);
            Assert.Equal(numbers, await Numbers(mine));

            var empty = await M12.Read<AssignNumbersResult>(await client.PostAsJsonAsync("/api/settings/automation/assign-numbers", new { }));
            Assert.Equal(0, empty.Assigned);
            var log = await M12.Read<AutomationLogPage>(await client.GetAsync("/api/automation-log?kind=numbers&take=3"));
            Assert.Equal(["skipped", "done", "done"], log.Items.Select(x => x.Status));
            Assert.Contains($"(1 customer", log.Items[1].Message);
            await using var db = new SqlConnection(databases.TenantA);
            Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE Action='SystemAccountNumbersAssigned'") >= 2);
        }
        await M21.Reset(databases.TenantA);
    }

    [InternalSqlFact]
    public async Task CompanyLetterLocksOnceNumbersExistAndAssignNeedsALetter()
    {
        await M21.Reset(databases.TenantA);
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/settings/automation/assign-numbers", new { })).StatusCode);
            var current = await M12.Read<AutomationSettingsView>(await client.GetAsync("/api/settings/automation"));
            var bad = await client.PutAsJsonAsync("/api/settings/automation", new AutomationSettingsUpdate(current.Version, new("K9", false)));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

            await M21.Save(client, "K"); await Customers(1);
            await M12.Read<AssignNumbersResult>(await client.PostAsJsonAsync("/api/settings/automation/assign-numbers", new { }));
            current = await M12.Read<AutomationSettingsView>(await client.GetAsync("/api/settings/automation"));
            var change = await client.PutAsJsonAsync("/api/settings/automation", new AutomationSettingsUpdate(current.Version, new("M", false)));
            Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
            Assert.Contains("cannot change after account numbers have been issued", await change.Content.ReadAsStringAsync());

            var same = await M21.Save(client, "k", requireIdNo: true);
            Assert.Equal("K", same.AccountPrefix); Assert.True(same.RequireIdNo);
            var stale = await client.PutAsJsonAsync("/api/settings/automation", new AutomationSettingsUpdate(current.Version, new("K", false)));
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }
        await M21.Reset(databases.TenantA);
    }

    [InternalSqlFact]
    public async Task ConcurrentAssignmentsNeverIssueTheSameNumber()
    {
        await M21.Reset(databases.TenantA);
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            await M21.Save(client, "C"); await Customers(5);
            var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => client.PostAsJsonAsync("/api/settings/automation/assign-numbers", new { })));
            Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            await using var db = new SqlConnection(databases.TenantA);
            var total = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.customer");
            Assert.Equal(total, await db.ExecuteScalarAsync<int>("SELECT COUNT(DISTINCT SystemAccountNo) FROM dbo.customer"));
            Assert.Equal(total + 1, await db.ExecuteScalarAsync<int>("SELECT nextnumber FROM dbo.document_counter WHERE kind='SysAccount'"));
        }
        await M21.Reset(databases.TenantA);
    }

    [InternalSqlFact]
    public async Task NewCustomerWaitingOnALetterChangeGetsTheNewLetter()
    {
        await M21.Reset(databases.TenantA);
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            try
            {
                await M21.Save(client, "K");
                var estate = await M13.Estate(databases.TenantA);
                await using var admin = new SqlConnection(databases.TenantA); await admin.OpenAsync();
                await using var tx = admin.BeginTransaction();
                // Another save holding the counter, as SaveSettings does, then changing the letter before it commits.
                await admin.ExecuteAsync("SELECT nextnumber FROM dbo.document_counter WITH (UPDLOCK, HOLDLOCK) WHERE kind='SysAccount'", transaction: tx);
                var input = new CustomerInput("race test", "race", "07" + Random.Shared.Next(10000000, 99999999), "", "Active", DateTime.Today, "Cash", estate,
                    "R1", "", 1, 100, null, 0, true, false, "January");
                var create = client.PostAsJsonAsync("/api/customers", input);
                await Task.Delay(1500);
                await admin.ExecuteAsync("UPDATE dbo.company_details SET AccountPrefix='M'", transaction: tx);
                await tx.CommitAsync();
                var created = await M12.Read<CustomerView>(await create, HttpStatusCode.Created);
                Assert.Equal("M1", created.SystemAccountNo);
            }
            finally { await M21.Reset(databases.TenantA); }
        }
    }

    [InternalSqlFact]
    public async Task CustomersCreatedWhileNumbersAreAssignedAllGetDistinctNumbers()
    {
        await M21.Reset(databases.TenantA);
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            try
            {
                await M21.Save(client, "C");
                var estate = await M13.Estate(databases.TenantA);
                CustomerInput Input(int i) => new("parallel " + i, "p", "07" + Random.Shared.Next(10000000, 99999999), "", "Active", DateTime.Today, "Cash", estate,
                    "P" + i, "", 1, 100, null, 0, true, false, "January");
                var calls = Enumerable.Range(0, 6).Select(i => client.PostAsJsonAsync("/api/customers", Input(i)))
                    .Append(client.PostAsJsonAsync("/api/settings/automation/assign-numbers", new { })).ToArray();
                var responses = await Task.WhenAll(calls);
                Assert.All(responses, r => Assert.True(r.IsSuccessStatusCode, r.StatusCode.ToString()));
                await using var db = new SqlConnection(databases.TenantA);
                var numbered = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.customer WHERE SystemAccountNo IS NOT NULL");
                Assert.Equal(numbered, await db.ExecuteScalarAsync<int>("SELECT COUNT(DISTINCT SystemAccountNo) FROM dbo.customer WHERE SystemAccountNo IS NOT NULL"));
                Assert.Equal(numbered + 1, await db.ExecuteScalarAsync<int>("SELECT nextnumber FROM dbo.document_counter WHERE kind='SysAccount'"));
            }
            finally { await M21.Reset(databases.TenantA); }
        }
    }

    [InternalSqlFact]
    public async Task AddingACustomerDoesNotMakeAnOpenSettingsDialogStale()
    {
        await M21.Reset(databases.TenantA);
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            try
            {
                var open = await M21.Save(client, "K");
                await M13.Customer(databases.TenantA, await M13.Estate(databases.TenantA), 100);
                await M12.Read<AssignNumbersResult>(await client.PostAsJsonAsync("/api/settings/automation/assign-numbers", new { }));
                var saved = await M12.Read<AutomationSettingsView>(await client.PutAsJsonAsync("/api/settings/automation",
                    new AutomationSettingsUpdate(open.Version, new("K", true))));
                Assert.True(saved.RequireIdNo);
            }
            finally { await M21.Reset(databases.TenantA); }
        }
    }

    [InternalSqlFact]
    public async Task ChangingSettingsAndAssigningNeedSettingsWrite()
    {
        var (host, client) = await M12.SignIn(databases, "settings.read");
        await using (host) using (client)
        {
            var current = await M12.Read<AutomationSettingsView>(await client.GetAsync("/api/settings/automation"));
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/settings/automation", new AutomationSettingsUpdate(current.Version, new("K", false)))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/settings/automation/assign-numbers", new { })).StatusCode);
        }
    }
}
