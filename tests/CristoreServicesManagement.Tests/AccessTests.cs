using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M07: roles with default permissions (live: role defaults + individual extras), Admin fixed, users managed within the
// manager's own permissions, protected administrator invisible and untouchable.
[Collection("Internal tenant SQL")]
public sealed class AccessTests(IsolatedTenantDatabases databases)
{
    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];
    private static string NewPassword() => "Temp-" + Guid.NewGuid().ToString("N")[..12];

    private static async Task<UserAccountView> Account(HttpClient client, long id) => (await client.GetFromJsonAsync<UserAccountView>($"/api/users/{id}"))!;

    private static async Task<HttpResponseMessage> SetRole(HttpClient client, long id, string role, bool enabled = true, params string[] extras)
    {
        var current = await Account(client, id);
        return await client.PutAsJsonAsync($"/api/users/{id}", new UserUpdate(current.Version, new UserChanges(role, enabled, extras)));
    }

    [InternalSqlFact]
    public async Task RoleDefaultsApplyLiveAndAdminAndBuiltInRolesAreProtected()
    {
        await using var host = new TenantApiHost(databases);
        var adminUser = await host.Seed("admin");
        using var admin = host.Client(); await host.Login(admin, adminUser); await TestHost.Csrf(admin);
        await using var db = new SqlConnection(databases.TenantA);

        var roles = (await admin.GetFromJsonAsync<RoleView[]>("/api/roles"))!;
        var adminRole = roles.Single(r => r.Code == "admin");
        Assert.True(adminRole.IsAdmin && adminRole.IsBuiltIn); Assert.Equal(Permissions.All, adminRole.Permissions);
        var userRole = roles.Single(r => r.Code == "user");
        Assert.Equal(Permissions.All.Where(p => p != "users.manage"), userRole.Permissions); // owner decision: everything but users.manage
        Assert.Equal(["admin", "user"], roles.Take(2).Select(r => r.Code));

        var name = Unique("Cashier");
        var response = await admin.PostAsJsonAsync("/api/roles", new RoleInput($"  {name}  ", ["mpesa.read", "customers.read", "customers.read"]));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var cashier = (await response.Content.ReadFromJsonAsync<RoleView>())!;
        Assert.Equal(name, cashier.Name); Assert.False(cashier.IsBuiltIn); Assert.StartsWith("role-", cashier.Code);
        Assert.Equal(["customers.read", "mpesa.read"], cashier.Permissions); // distinct, canonical order

        var staff = await host.Seed(IsolatedTenantDatabases.NoPermissionRole);
        using var staffClient = host.Client(); await host.Login(staffClient, staff);
        Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.GetAsync("/api/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetRole(admin, staff.Id, cashier.Code)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staffClient.GetAsync("/api/customers")).StatusCode); // live, no new login
        Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.GetAsync("/api/estates")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetRole(admin, staff.Id, cashier.Code, true, "estates.read")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staffClient.GetAsync("/api/estates")).StatusCode); // individual extra on top of the role
        var account = await Account(admin, staff.Id);
        Assert.Equal(["estates.read"], account.ExtraPermissions); Assert.Equal(["estates.read", "customers.read", "mpesa.read"], account.Permissions);

        var updated = await admin.PutAsJsonAsync($"/api/roles/{cashier.Id}", new RoleUpdate(cashier.Version, new RoleInput(name, ["mpesa.read"])));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var cashier2 = (await updated.Content.ReadFromJsonAsync<RoleView>())!;
        Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.GetAsync("/api/customers")).StatusCode); // role change is live too
        Assert.Equal(1, cashier2.Users);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/roles/{cashier.Id}", new RoleUpdate(cashier.Version, new RoleInput(name, [])))).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync($"/api/roles/{adminRole.Id}", new RoleUpdate(adminRole.Version, new RoleInput("Admin", [])))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/roles/{userRole.Id}", new RoleUpdate(userRole.Version, new RoleInput("Staff", [])))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync($"/api/roles/{userRole.Id}/delete", new RoleDelete(userRole.Version))).StatusCode);
        foreach (var bad in new[] { new RoleInput(name.ToUpperInvariant(), []), new RoleInput("admin", []), new RoleInput("x", []), new RoleInput("Bad<name>", []), new RoleInput(Unique("Ok"), ["everything"]) })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/roles", bad)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/roles/{cashier.Id}/delete", new RoleDelete(cashier2.Version))).StatusCode); // in use
        Assert.Equal(HttpStatusCode.OK, (await SetRole(admin, staff.Id, IsolatedTenantDatabases.NoPermissionRole)).StatusCode);
        var unused = (await admin.GetFromJsonAsync<RoleView>($"/api/roles/{cashier.Id}"))!;
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/roles/{cashier.Id}/delete", new RoleDelete(unused.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/roles/{cashier.Id}")).StatusCode);
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.RolePermissions WHERE RoleCode=@Code", cashier));
        Assert.Equal(["RoleCreated", "RoleDeleted", "RoleUpdated"], (await db.QueryAsync<string>(
            "SELECT DISTINCT Action FROM app.AuditEvents WHERE EntityType=N'Role' AND EntityId=@Id ORDER BY Action", cashier)).ToArray());
    }

    [InternalSqlFact]
    public async Task UsersGetTemporaryPasswordsAndManagersStayWithinTheirOwnPermissions()
    {
        await using var host = new TenantApiHost(databases);
        var adminUser = await host.Seed("admin");
        using var admin = host.Client(); await host.Login(admin, adminUser); await TestHost.Csrf(admin);
        await using var db = new SqlConnection(databases.TenantA);

        // Admin creates a User-role account: temporary password, change required, live User-role defaults.
        var username = "web." + Guid.NewGuid().ToString("N")[..10];
        var password = NewPassword();
        var created = await admin.PostAsJsonAsync("/api/users", new UserCreate($" {username} ", "user", password, []));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var clerk = (await created.Content.ReadFromJsonAsync<UserAccountView>())!;
        Assert.True(clerk.MustChangePassword && clerk.Enabled && clerk.Editable); Assert.Equal("User", clerk.RoleName);
        using var clerkClient = host.Client();
        var session = await host.Login(clerkClient, new(clerk.Id, username.ToUpperInvariant(), password));
        Assert.True(session.MustChangePassword); Assert.Equal("user", session.Role);
        Assert.Equal(Permissions.All.Where(p => p != "users.manage").Order(), session.Permissions.Order());
        foreach (var bad in new[] { new UserCreate(username.ToUpperInvariant(), "user", NewPassword(), []), new UserCreate("a b", "user", NewPassword(), []),
                     new UserCreate("ab", "user", NewPassword(), []), new UserCreate("web." + Guid.NewGuid().ToString("N")[..8], "user", "short", []),
                     new UserCreate("web." + Guid.NewGuid().ToString("N")[..8], "no-such-role", NewPassword(), []) })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users", bad)).StatusCode);

        // A non-Admin manager: users.manage + customers.read.
        var role = (await (await admin.PostAsJsonAsync("/api/roles", new RoleInput(Unique("Managers"), ["customers.read", "users.manage"]))).Content.ReadFromJsonAsync<RoleView>())!;
        var managerUser = await host.Seed(IsolatedTenantDatabases.NoPermissionRole);
        Assert.Equal(HttpStatusCode.OK, (await SetRole(admin, managerUser.Id, role.Code)).StatusCode);
        using var manager = host.Client(); await host.Login(manager, managerUser); await TestHost.Csrf(manager);
        var visible = (await manager.GetFromJsonAsync<UserAccountView[]>("/api/users"))!;
        Assert.DoesNotContain(visible, u => u.Username == "peter");
        Assert.False(visible.Single(u => u.Id == adminUser.Id).Editable);
        Assert.False(visible.Single(u => u.Id == clerk.Id).Editable); // the User role holds permissions the manager lacks
        Assert.True(visible.Single(u => u.Id == managerUser.Id) is { Self: true, Editable: false });
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/roles", new RoleInput(Unique("Mine"), []))).StatusCode); // Admin only

        string Name() => "web." + Guid.NewGuid().ToString("N")[..10];
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/users", new UserCreate(Name(), "admin", NewPassword(), []))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/users", new UserCreate(Name(), "user", NewPassword(), []))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/users", new UserCreate(Name(), IsolatedTenantDatabases.NoPermissionRole, NewPassword(), ["estates.read"]))).StatusCode);
        var helperName = Name(); var helperPassword = NewPassword();
        var helperResponse = await manager.PostAsJsonAsync("/api/users", new UserCreate(helperName, IsolatedTenantDatabases.NoPermissionRole, helperPassword, ["customers.read"]));
        Assert.Equal(HttpStatusCode.Created, helperResponse.StatusCode);
        var helper = (await helperResponse.Content.ReadFromJsonAsync<UserAccountView>())!;
        Assert.Equal(["customers.read"], helper.Permissions);

        Assert.Equal(HttpStatusCode.Forbidden, (await SetRole(manager, adminUser.Id, "admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetRole(manager, clerk.Id, "user", false)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetRole(manager, managerUser.Id, role.Code, true, "estates.read")).StatusCode); // never self
        Assert.Equal(HttpStatusCode.Forbidden, (await SetRole(manager, helper.Id, "admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync($"/api/users/{clerk.Id}/reset-password", new UserPasswordReset(clerk.Version, NewPassword()))).StatusCode);

        // Reset: new temporary password, sessions revoked, unlocked, change required.
        using var helperClient = host.Client(); await host.Login(helperClient, new(helper.Id, helperName, helperPassword));
        var stale = helper.Version;
        await db.ExecuteAsync("UPDATE app.Users SET FailedAttempts=5, LockedUntilUtc=DATEADD(minute,15,SYSUTCDATETIME()) WHERE Id=@Id", helper);
        Assert.True((await Account(manager, helper.Id)).Locked);
        var newPassword = NewPassword();
        var reset = await manager.PostAsJsonAsync($"/api/users/{helper.Id}/reset-password", new UserPasswordReset(stale, newPassword));
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.True((await reset.Content.ReadFromJsonAsync<UserAccountView>())! is { Locked: false, MustChangePassword: true });
        Assert.Equal(HttpStatusCode.Unauthorized, (await helperClient.GetAsync("/api/auth/me")).StatusCode);
        using (var fresh = host.Client()) { await TestHost.Csrf(fresh); Assert.Equal(HttpStatusCode.Unauthorized, (await fresh.PostAsJsonAsync("/api/auth/login", new LoginRequest(helperName, helperPassword, "tenant-a"))).StatusCode); }
        Assert.True((await host.Login(helperClient, new(helper.Id, helperName, newPassword))).MustChangePassword);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync($"/api/users/{helper.Id}/reset-password", new UserPasswordReset(stale, "too-short"))).StatusCode);

        // Disable is immediate; stale edits are refused.
        var before = await Account(manager, helper.Id);
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"/api/users/{helper.Id}", new UserUpdate(before.Version, new UserChanges(IsolatedTenantDatabases.NoPermissionRole, false, ["customers.read"])))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await helperClient.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync($"/api/users/{helper.Id}", new UserUpdate(before.Version, new UserChanges(IsolatedTenantDatabases.NoPermissionRole, true, [])))).StatusCode);

        // The protected administrator does not exist for anyone else.
        var peterId = await db.QuerySingleAsync<long>("SELECT Id FROM app.Users WHERE Username=N'peter'");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/users/{peterId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"/api/users/{peterId}", new UserUpdate("x", new UserChanges("user", false, [])))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/api/users/{peterId}/reset-password", new UserPasswordReset("x", NewPassword()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users", new UserCreate("PETER", "admin", NewPassword(), []))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync($"/api/users/{adminUser.Id}/reset-password", new UserPasswordReset("x", NewPassword()))).StatusCode);

        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityType=N'User' AND EntityId=@Id AND Action=N'UserCreated'", helper));
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityType=N'User' AND EntityId=@Id AND Action=N'UserPasswordReset' AND ActorId=@ManagerId", new { helper.Id, ManagerId = managerUser.Id }));
        Assert.DoesNotContain(await db.QueryAsync<string>("SELECT Details FROM app.AuditEvents WHERE EntityType=N'User' AND EntityId=@Id", helper), d => d.Contains("AQAAAA", StringComparison.Ordinal));

        // An ordinary user without users.manage sees nothing.
        var plain = await host.Seed(IsolatedTenantDatabases.NoPermissionRole);
        using var plainClient = host.Client(); await host.Login(plainClient, plain);
        Assert.Equal(HttpStatusCode.Forbidden, (await plainClient.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await plainClient.GetAsync("/api/roles")).StatusCode);
    }
}
