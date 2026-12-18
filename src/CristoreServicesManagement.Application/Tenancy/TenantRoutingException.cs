namespace CristoreServicesManagement.Application.Tenancy;

public enum TenantRoutingFailure
{
    MissingTenant,
    InvalidTenant,
    TenantUnavailable,
    CatalogUnavailable,
    ConfigurationInvalid,
    ContextAlreadyBound,
    DatabaseBindingMismatch
}

public sealed class TenantRoutingException(TenantRoutingFailure failure)
    : Exception(failure switch
    {
        TenantRoutingFailure.MissingTenant => "A tenant must be resolved before database access.",
        TenantRoutingFailure.InvalidTenant => "The tenant identifier is invalid.",
        TenantRoutingFailure.TenantUnavailable => "The tenant is unavailable.",
        TenantRoutingFailure.CatalogUnavailable => "The tenant catalog is unavailable.",
        TenantRoutingFailure.ConfigurationInvalid => "Tenant routing configuration is invalid.",
        TenantRoutingFailure.ContextAlreadyBound => "Tenant context cannot change within an operation.",
        _ => "The configured database does not match the tenant registration."
    })
{
    public TenantRoutingFailure Failure { get; } = failure;
}
