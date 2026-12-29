using System.Security.Claims;
using System.Text.RegularExpressions;
using CristoreServicesManagement.Api.Tenancy;
using CristoreServicesManagement.Application.Platform;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;

namespace CristoreServicesManagement.Api.Platform;

/// <summary>
/// Owner 29 Dec 2026 (read-only when expired): a company whose licence has passed may still sign in, view, print and export,
/// but every change is refused by the server. Peter's platform area stays open so he can reactivate it.
/// </summary>
public static partial class LicenceGate
{
    /// <summary>Changes that stay allowed: signing in/out and own password, peter's platform area, payment links, and requests that only look.</summary>
    public static bool AllowedWhenExpired(PathString path) =>
        path.StartsWithSegments("/api/auth") || path.StartsWithSegments("/api/platform") ||
        // Payment links (Safaricom/banks): payments are always stored, licence or not.
        path.StartsWithSegments(Payments.PaymentEndpoints.Prefix) || ReadOnlyPost().IsMatch(path.Value ?? "");

    [GeneratedRegex(@"^/api/(imports/(estates|customers)/check|mpesa/payments/bulk-match/preview|sms-reminders/preview|sms-reminders/batches/[0-9a-fA-F-]{36}/stop)/?$")]
    private static partial Regex ReadOnlyPost();

    public static DateTime Today(IServiceProvider services) => BusinessTime.Today(services.GetRequiredService<TimeProvider>().GetUtcNow());

    public static async Task<LicenceView> View(IServiceProvider services, Guid tenantId, CancellationToken ct)
    {
        var endsOn = await services.GetRequiredService<ILicenceStore>().EndsOn(tenantId, ct);
        var today = Today(services);
        return new(LicenceRules.State(endsOn, today).ToString(), endsOn, LicenceRules.DaysLeft(endsOn, today));
    }

    /// <summary>For background work (matching, receipts, reminders): true when the company's licence has passed.</summary>
    public static async Task<bool> Expired(IServiceProvider services, Guid tenantId, CancellationToken ct) =>
        LicenceRules.State(await services.GetRequiredService<ILicenceStore>().EndsOn(tenantId, ct), Today(services)) == LicenceState.Expired;

    public static IApplicationBuilder UseLicenceGate(this IApplicationBuilder app) => app.Use(async (HttpContext ctx, Func<Task> next) =>
    {
        if (ctx.Request.Method is not ("GET" or "HEAD" or "OPTIONS") && ctx.User.Identity?.IsAuthenticated == true &&
            ctx.Request.Path.StartsWithSegments("/api") && !AllowedWhenExpired(ctx.Request.Path) &&
            Guid.TryParse(ctx.User.FindFirstValue(TenantSession.TenantIdClaim), out var tenantId))
        {
            var endsOn = await ctx.RequestServices.GetRequiredService<ILicenceStore>().EndsOn(tenantId, ctx.RequestAborted);
            if (LicenceRules.State(endsOn, Today(ctx.RequestServices)) == LicenceState.Expired)
            {
                await Results.Problem(statusCode: 403, title: LicenceRules.ExpiredMessage(endsOn!.Value), type: "licence-expired").ExecuteAsync(ctx);
                return;
            }
        }
        await next();
    });

    public static void MapLicence(this WebApplication app, RouteGroupBuilder platform)
    {
        app.MapGet("/api/licence", async (HttpContext ctx, CancellationToken ct) =>
            Results.Ok(await View(ctx.RequestServices, Guid.Parse(ctx.User.FindFirstValue(TenantSession.TenantIdClaim)!), ct)))
            .RequireAuthorization();
        platform.MapGet("/tenants/{id:guid}/licence-history", async (Guid id, ILicenceStore store, CancellationToken ct) => Results.Ok(await store.History(id, ct)));
        platform.MapPost("/tenants/{id:guid}/licence", async (Guid id, LicenceInput input, ILicenceStore store, HttpContext ctx, CancellationToken ct) =>
            await store.Renew(id, input, ctx.User.Identity!.Name!, ct) is { } tenant ? Results.Ok(tenant) : Results.NotFound());
    }
}
