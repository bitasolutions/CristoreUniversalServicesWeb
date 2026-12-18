namespace CristoreServicesManagement.Application.Tenancy;

// Server-owned metadata only. Never put SQL credentials in a tenant context or response.
public sealed record TenantContext(Guid Id, string Code, string Name, string BindingVersion);

public sealed record TenantRegistration(Guid Id, string Code, string Name, string ConnectionName,
    string DatabaseServerName, string DatabaseName, bool Enabled, string BindingVersion);

public interface ITenantRegistry
{
    Task<IReadOnlyList<TenantRegistration>> ListActiveAsync(CancellationToken ct);
    Task<TenantRegistration?> FindByCodeAsync(string code, CancellationToken ct);
    Task<TenantRegistration?> FindByIdAsync(Guid id, CancellationToken ct);
}

public interface ITenantContextAccessor
{
    TenantContext? Current { get; }
}

public interface ITenantContextResolver
{
    Task<TenantContext> ResolveByCodeAsync(string code, CancellationToken ct);
    Task<TenantContext> ResolveByIdAsync(Guid id, CancellationToken ct);
}

public interface ITenantConnectionFactory
{
    // A caller must resolve tenant context first. No default database or implicit tenant.
    Task<System.Data.Common.DbConnection> OpenAsync(CancellationToken ct);
}
