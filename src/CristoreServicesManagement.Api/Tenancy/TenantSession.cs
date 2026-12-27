using System.Security.Claims;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace CristoreServicesManagement.Api.Tenancy;

public static class TenantSession
{
    public const string TenantIdClaim = "tenant_id";
    public const string TenantCodeClaim = "tenant_code";
    public const string BindingClaim = "tenant_binding";

    /// <summary>The company's own name when the store supplied one (Company settings), else the platform registry name.</summary>
    private static string DisplayName(SessionView session, TenantContext tenant) =>
        string.IsNullOrWhiteSpace(session.Tenant?.Name) ? tenant.Name : session.Tenant.Name;

    public static SessionView Bind(SessionView session, TenantContext tenant) =>
        session with { Tenant = new(tenant.Id, tenant.Code, DisplayName(session, tenant)) };

    public static ClaimsPrincipal Principal(SessionView session, string stamp, TenantContext tenant)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, session.Id.ToString()), new(ClaimTypes.Name, session.Username),
            new("must_change_password", session.MustChangePassword ? "true" : "false"), new("stamp", stamp), new(ClaimTypes.Role, session.Role),
            new(TenantIdClaim, tenant.Id.ToString()), new(TenantCodeClaim, tenant.Code),
            new(BindingClaim, tenant.BindingVersion), new("tenant_name", DisplayName(session, tenant))
        };
        if (session.Superadmin) claims.Add(new(SuperadminClaim, "true"));
        claims.AddRange(session.Permissions.Select(p => new Claim("permission", p)));
        return new(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    public static async Task Validate(CookieValidatePrincipalContext ctx)
    {
        // Health probes are public and must not depend on an incidental browser cookie.
        if (ctx.Request.Path.StartsWithSegments("/health")) { ctx.RejectPrincipal(); return; }
        var principal = ctx.Principal;
        if (!long.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ||
            !Guid.TryParse(principal?.FindFirstValue(TenantIdClaim), out var tenantId) ||
            string.IsNullOrEmpty(principal?.FindFirstValue("stamp")))
        { await Reject(ctx); return; }

        var services = ctx.HttpContext.RequestServices;
        TenantContext tenant;
        try { tenant = await services.GetRequiredService<ITenantContextResolver>().ResolveByIdAsync(tenantId, ctx.HttpContext.RequestAborted); }
        catch (TenantRoutingException ex) when (ex.Failure == TenantRoutingFailure.TenantUnavailable)
        { await Reject(ctx); return; }
        if (tenant.Code != principal.FindFirstValue(TenantCodeClaim) || tenant.BindingVersion != principal.FindFirstValue(BindingClaim))
        { await Reject(ctx); return; }

        var stamp = principal.FindFirstValue("stamp")!;
        var session = await services.GetRequiredService<IApplicationStore>().GetSession(id, stamp, ctx.HttpContext.RequestAborted);
        if (session is null) { await Reject(ctx); return; }
        ctx.ReplacePrincipal(Principal(session, stamp, tenant));
    }

    private static async Task Reject(CookieValidatePrincipalContext ctx)
    { ctx.RejectPrincipal(); await ctx.HttpContext.SignOutAsync(); }

    public const string SuperadminClaim = "superadmin";

    /// <summary>The principal is rebuilt from the tenant database on every request (Validate), so this is never a stale cookie value.</summary>
    public static bool IsSuperadmin(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && user.HasClaim(SuperadminClaim, "true") && !user.HasClaim("must_change_password", "true");

    public static bool HasPermission(ClaimsPrincipal user, string permission) =>
        user.Identity?.IsAuthenticated == true &&
        (user.IsInRole("admin") || user.HasClaim("permission", permission));
}
