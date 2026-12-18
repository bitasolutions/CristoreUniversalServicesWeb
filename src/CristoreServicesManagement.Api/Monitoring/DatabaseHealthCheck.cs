using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using CristoreServicesManagement.Infrastructure.SqlServer;

namespace CristoreServicesManagement.Api.Monitoring;

public sealed class DatabaseHealthCheck(IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var connectionString = configuration.GetConnectionString("Application");
        if (string.IsNullOrWhiteSpace(connectionString)) return HealthCheckResult.Unhealthy();
        try
        {
            var settings = new SqlConnectionStringBuilder(connectionString);
            if (!ApplicationDatabase.IsAllowed(settings.InitialCatalog)) return HealthCheckResult.Unhealthy();
            settings.ConnectTimeout = 3;
            await using var connection = new SqlConnection(settings.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 3;
            command.CommandText = "SELECT CASE WHEN OBJECT_ID(N'app.Users',N'U') IS NOT NULL AND OBJECT_ID(N'app.Customers',N'U') IS NOT NULL AND OBJECT_ID(N'app.OpeningBalances',N'U') IS NOT NULL THEN 1 ELSE 0 END";
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 1 ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
        catch (Exception ex) when (ex is SqlException or ArgumentException or InvalidOperationException)
        {
            // Public reports never expose connection strings or SQL errors.
            return HealthCheckResult.Unhealthy();
        }
    }
}
