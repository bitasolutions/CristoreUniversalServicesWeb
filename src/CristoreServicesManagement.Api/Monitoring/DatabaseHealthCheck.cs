using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using CristoreServicesManagement.Infrastructure.SqlServer;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;
using CristoreServicesManagement.Application.Tenancy;

namespace CristoreServicesManagement.Api.Monitoring;

public sealed class DatabaseHealthCheck(IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var settings = new TenantConnectionSettings(configuration.GetConnectionString).Master();
            settings.ConnectTimeout = 3;
            await using var connection = new SqlConnection(settings.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 3;
            command.CommandText = "SELECT CASE WHEN OBJECT_ID(N'platform.Tenants',N'U') IS NOT NULL AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'platform.Tenants') AND name=N'CK_PlatformTenants_Code_v2' AND is_disabled=0 AND is_not_trusted=0) THEN 1 ELSE 0 END";
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 1 ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
        catch (Exception ex) when (ex is SqlException or ArgumentException or InvalidOperationException or TenantRoutingException)
        {
            // Public reports never expose connection strings or SQL errors.
            return HealthCheckResult.Unhealthy();
        }
    }
}
