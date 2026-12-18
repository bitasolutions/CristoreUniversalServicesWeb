using CristoreServicesManagement.Application.Tenancy;

namespace CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;

public sealed class TenantContextAccessor : ITenantContextAccessor
{
    public TenantContext? Current { get; private set; }

    internal void Bind(TenantContext context)
    {
        if (Current is not null && Current != context)
            throw new TenantRoutingException(TenantRoutingFailure.ContextAlreadyBound);
        Current ??= context;
    }
}
