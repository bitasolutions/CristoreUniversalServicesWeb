using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Tests;

/// <summary>Owner, 27 Dec 2026: peter is the superadmin seeded in every tenant and the only one who may manage companies.</summary>
public class PlatformAccessTests
{
    // Peter's first-login password as seeded by migration 003 (see ProtectedAdministratorTests).
    private static readonly InternalUser InitialPeter = new(1, "peter", "superadmin01");

    [InternalSqlFact]
    public async Task OnlyPeterReachesThePlatform()
    {
        await using var databases = new IsolatedTenantDatabases(); await databases.InitializeAsync();
        await using var host = new TenantApiHost(databases);
        using var peter = host.Client();
        await host.Login(peter, InitialPeter);
        await TestHost.Csrf(peter);
        var password = Guid.NewGuid() + "!owner";
        Assert.Equal(HttpStatusCode.NoContent, (await peter.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest(InitialPeter.Password, password))).StatusCode);
        var session = await host.Login(peter, InitialPeter with { Password = password });
        Assert.True(session.Superadmin);
        Assert.True((await peter.GetFromJsonAsync<SessionView>("/api/auth/me"))!.Superadmin);
        Assert.Equal(HttpStatusCode.OK, (await peter.GetAsync("/api/platform/tenants")).StatusCode);

        using var admin = host.Client();
        Assert.False((await host.Login(admin, await host.Seed("admin"))).Superadmin);
        Assert.False((await admin.GetFromJsonAsync<SessionView>("/api/auth/me"))!.Superadmin);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/platform/tenants")).StatusCode);

        using var user = host.Client();
        await host.Login(user, await host.Seed("user"));
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync("/api/platform/tenants")).StatusCode);
    }

    [InternalSqlFact]
    public async Task PeterWithAPendingPasswordChangeIsNotSuperadmin()
    {
        await using var databases = new IsolatedTenantDatabases(); await databases.InitializeAsync();
        await using var host = new TenantApiHost(databases);
        using var peter = host.Client();
        var session = await host.Login(peter, InitialPeter);
        Assert.True(session.MustChangePassword);
        Assert.False(session.Superadmin);
        Assert.Equal(HttpStatusCode.Forbidden, (await peter.GetAsync("/api/platform/tenants")).StatusCode);
    }
}
