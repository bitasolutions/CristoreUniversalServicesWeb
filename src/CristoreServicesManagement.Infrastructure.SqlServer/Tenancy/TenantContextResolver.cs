using System.Text.RegularExpressions;
using CristoreServicesManagement.Application.Tenancy;

namespace CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;

public sealed partial class TenantContextResolver(ITenantRegistry registry, TenantContextAccessor accessor) : ITenantContextResolver
{
    public async Task<TenantContext> ResolveByCodeAsync(string code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code)) throw new TenantRoutingException(TenantRoutingFailure.MissingTenant);
        var normalized = code.Trim().ToLowerInvariant();
        if (!CodePattern().IsMatch(normalized)) throw new TenantRoutingException(TenantRoutingFailure.InvalidTenant);
        return Bind(await registry.FindByCodeAsync(normalized, ct));
    }

    public async Task<TenantContext> ResolveByIdAsync(Guid id, CancellationToken ct)
    {
        if (id == Guid.Empty) throw new TenantRoutingException(TenantRoutingFailure.MissingTenant);
        return Bind(await registry.FindByIdAsync(id, ct));
    }

    private TenantContext Bind(TenantRegistration? tenant)
    {
        if (tenant is null || !tenant.Enabled) throw new TenantRoutingException(TenantRoutingFailure.TenantUnavailable);
        if (tenant.Id == Guid.Empty || string.IsNullOrWhiteSpace(tenant.BindingVersion))
            throw new TenantRoutingException(TenantRoutingFailure.ConfigurationInvalid);
        var context = new TenantContext(tenant.Id, tenant.Code, tenant.Name, tenant.BindingVersion);
        accessor.Bind(context);
        return context;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,49}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
