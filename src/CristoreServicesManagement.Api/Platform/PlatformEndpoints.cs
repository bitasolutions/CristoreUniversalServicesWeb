using CristoreServicesManagement.Api.Tenancy;

namespace CristoreServicesManagement.Api.Platform;

/// <summary>
/// Platform › Companies (owner, 27 Dec 2026): only peter, the superadmin seeded in every tenant, may list and create companies.
/// Everyone else gets a bare 404, so the area does not reveal that it exists.
/// </summary>
public static class PlatformEndpoints
{
    public static RouteGroupBuilder MapPlatform(this WebApplication app)
    {
        var group = app.MapGroup("/api/platform").RequireAuthorization().AddEndpointFilter(async (context, next) =>
            TenantSession.IsSuperadmin(context.HttpContext.User) ? await next(context) : Results.NotFound());
        group.MapGet("/tenants", () => Results.Ok(Array.Empty<object>()));
        return group;
    }
}
