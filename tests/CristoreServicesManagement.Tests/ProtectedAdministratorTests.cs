using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer.Migrations;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

public class ProtectedAdministratorTests
{
    [InternalSqlFact]
    public async Task BootstrapIsTenantLocalHiddenPermanentAndRequiresOwnPasswordChange()
    {
        await using var databases = new IsolatedTenantDatabases(); await databases.InitializeAsync();
        await using var host = new TenantApiHost(databases);
        using var peter = host.Client(); using var previousSession = host.Client();
        var initial = new InternalUser(1, "peter", "superadmin01");
        var session = await host.Login(peter, initial);
        Assert.True(session.MustChangePassword); Assert.Equal("admin", session.Role); Assert.Empty(session.Permissions);
        Assert.True((await previousSession.GetAsync("/api/auth/me")).StatusCode == HttpStatusCode.Unauthorized);
        await host.Login(previousSession, initial);
        Assert.Equal(HttpStatusCode.Forbidden, (await peter.GetAsync("/api/estates")).StatusCode);
        Assert.True((await peter.GetFromJsonAsync<SessionView>("/api/auth/me"))!.MustChangePassword);
        await TestHost.Csrf(peter);
        Assert.Equal(HttpStatusCode.BadRequest, (await peter.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest("wrong", "a-new-strong-password"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await peter.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest(initial.Password, "abc"))).StatusCode);
        var password = Guid.NewGuid().ToString("N")[..4]; // owner rule (29 Dec 2026): at least 4 characters, nothing else
        Assert.Equal(HttpStatusCode.NoContent, (await peter.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest(initial.Password, password))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await previousSession.GetAsync("/api/auth/me")).StatusCode);
        session = await host.Login(peter, initial with { Password = password }); Assert.False(session.MustChangePassword);
        Assert.Equal(HttpStatusCode.OK, (await peter.GetAsync("/api/estates")).StatusCode);
        Assert.Contains((await peter.GetFromJsonAsync<UserAccountView[]>("/api/users"))!, u => u.Username == "peter");
        var other = await host.Seed("admin"); using var admin = host.Client(); await host.Login(admin, other);
        Assert.DoesNotContain((await admin.GetFromJsonAsync<UserAccountView[]>("/api/users"))!, u => u.Username == "peter");
        await TestHost.Csrf(admin);
        // An injected target ID has no authority; wrong current password cannot change Peter.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/auth/change-password", new { userId = 1, currentPassword = password, newPassword = "cannot-reset-other-account" })).StatusCode);
        await using var db = new SqlConnection(databases.TenantA); await db.OpenAsync();
        Assert.Equal(2, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.Roles WHERE Code IN (N'admin',N'user')"));
        foreach (var sql in new[] { "UPDATE app.Users SET RoleName=N'user' WHERE Username=N'peter'", "UPDATE app.Users SET IsProtectedAdministrator=0 WHERE Username=N'peter'", "DELETE app.Users WHERE Username=N'peter'" })
            await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(sql));
        // Adopt only this synthetic fixture's two manually installed baseline scripts into a journal.
        await db.ExecuteAsync("CREATE TABLE app.SchemaJournal(Name nvarchar(255) PRIMARY KEY,Checksum char(64) NOT NULL,AppliedUtc datetime2 NOT NULL)");
        foreach (var script in SqlMigration.Embedded("Tenant"))
            await db.ExecuteAsync("INSERT app.SchemaJournal VALUES(@Name,@Checksum,SYSUTCDATETIME())", new { script.Name, script.Checksum });
        var hash = await db.QuerySingleAsync<string>("SELECT PasswordHash FROM app.Users WHERE Username=N'peter'");
        await new SqlDatabaseMigrator().ApplyTenantAsync(db);
        Assert.Equal(hash, await db.QuerySingleAsync<string>("SELECT PasswordHash FROM app.Users WHERE Username=N'peter'"));
        using var b = host.Client(); Assert.True((await host.Login(b, initial, "tenant-b")).MustChangePassword);
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE Action=N'PasswordChanged'"));
    }
}
