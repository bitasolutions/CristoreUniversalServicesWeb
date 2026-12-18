using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Infrastructure.SqlServer.Migrations;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Api.Tenancy;

public static class DevelopmentMigrationExtensions
{
    public static bool ShouldRun(IHostEnvironment environment, IConfiguration configuration) =>
        environment.IsDevelopment() && configuration.GetValue<bool>("DevelopmentMigrations:Enabled");

    public static async Task ApplyDevelopmentMigrationsAsync(this WebApplication app)
    {
        if (!ShouldRun(app.Environment, app.Configuration)) return;
        var ct = app.Lifetime.ApplicationStopping;
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("StartupMigrations");
        using (var scope = app.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<TenantConnectionSettings>();
            await using var master = new SqlConnection(settings.Master().ConnectionString);
            await master.OpenAsync(ct);
            logger.LogInformation("Applying Development master migrations before accepting requests.");
            await scope.ServiceProvider.GetRequiredService<SqlDatabaseMigrator>().ApplyMasterAsync(master,
                message => logger.LogInformation("Master: {Migration}", message), ct);
        }

        IReadOnlyList<TenantRegistration> tenants;
        using (var scope = app.Services.CreateScope())
            tenants = await scope.ServiceProvider.GetRequiredService<ITenantRegistry>().ListActiveAsync(ct);
        foreach (var tenant in tenants)
        {
            // A fresh scope/context for each tenant; never reuse an already bound connection.
            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ITenantContextResolver>().ResolveByIdAsync(tenant.Id, ct);
            await using var connection = (SqlConnection)await scope.ServiceProvider.GetRequiredService<ITenantConnectionFactory>().OpenAsync(ct);
            logger.LogInformation("Applying Development migrations for tenant {TenantCode} ({TenantId}).", tenant.Code, tenant.Id);
            await scope.ServiceProvider.GetRequiredService<SqlDatabaseMigrator>().ApplyTenantAsync(connection,
                message => logger.LogInformation("Tenant {TenantCode}: {Migration}", tenant.Code, message), ct);
        }
        logger.LogInformation("Development migrations completed for {TenantCount} active tenant(s).", tenants.Count);
    }
}
