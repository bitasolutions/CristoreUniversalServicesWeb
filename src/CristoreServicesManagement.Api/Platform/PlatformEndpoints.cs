using CristoreServicesManagement.Api.Tenancy;
using CristoreServicesManagement.Application.Platform;
using CristoreServicesManagement.Contracts;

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
        {
            if (!TenantSession.IsSuperadmin(context.HttpContext.User)) return Results.NotFound();
            try { return await next(context); }
            catch (ProvisioningUnavailableException ex) { return Results.Problem(statusCode: 503, title: ex.Message); }
        });
        group.MapGet("/tenants", async (HttpContext ctx, ITenantProvisioner provisioner, CancellationToken ct) =>
        {
            if (!provisioner.Available) ctx.Response.Headers["X-Provisioning"] = "off";
            return Results.Ok(await provisioner.ListAsync(ct));
        });
        group.MapPost("/tenants", async (CreateTenantInput input, ITenantProvisioner provisioner, CancellationToken ct) =>
            Results.Ok(await provisioner.CreateAsync(input, ct)));
        group.MapPost("/tenants/{id:guid}/retry", async (Guid id, ITenantProvisioner provisioner, CancellationToken ct) =>
            await provisioner.RetryAsync(id, ct) is { } result ? Results.Ok(result) : Results.NotFound());
        return group;
    }
}
