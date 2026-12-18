using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;

namespace CristoreServicesManagement.Api.Tenancy;

public static class TenantRoutingRegistration
{
    public static IServiceCollection AddTenantRouting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped(_ => new TenantConnectionSettings(configuration.GetConnectionString));
        services.AddScoped<ITenantRegistry, SqlTenantRegistry>();
        services.AddScoped<TenantContextAccessor>();
        services.AddScoped<ITenantContextAccessor>(sp => sp.GetRequiredService<TenantContextAccessor>());
        services.AddScoped<ITenantContextResolver, TenantContextResolver>();
        services.AddScoped<ITenantConnectionFactory, SqlTenantConnectionFactory>();
        return services;
    }
}
