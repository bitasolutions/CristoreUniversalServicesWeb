using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;

namespace CristoreServicesManagement.Api.Tenancy;

// Identical numeric user IDs in different databases must not share CSRF authority.
public sealed class TenantAntiforgeryData : IAntiforgeryAdditionalDataProvider
{
    public string GetAdditionalData(HttpContext context) => Binding(context.User);
    public bool ValidateAdditionalData(HttpContext context, string additionalData) =>
        string.Equals(Binding(context.User), additionalData, StringComparison.Ordinal);

    private static string Binding(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true
        ? user.FindFirstValue(TenantSession.TenantIdClaim) + ":" + user.FindFirstValue(TenantSession.BindingClaim)
        : "anonymous";
}
