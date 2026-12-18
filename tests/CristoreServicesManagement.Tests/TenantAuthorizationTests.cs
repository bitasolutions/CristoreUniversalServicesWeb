using System.Security.Claims;
using CristoreServicesManagement.Api.Tenancy;

namespace CristoreServicesManagement.Tests;

public class TenantAuthorizationTests
{
    [Fact]
    public void AdminAutomaticallyHasFuturePermissionsWithoutGrants()
    {
        var admin = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "admin")], "test"));
        Assert.True(TenantSession.HasPermission(admin, "future-module.write"));
        Assert.Empty(admin.FindAll("permission"));
        Assert.False(TenantSession.HasPermission(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "admin")])), "future-module.write"));
        Assert.False(TenantSession.HasPermission(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], "test")), "future-module.write"));
    }
}
