using System.Data.Common;
using CristoreServicesManagement.Application.Tenancy;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;

public sealed class SqlTenantConnectionFactory(ITenantRegistry registry, ITenantContextAccessor accessor,
    TenantConnectionSettings settings) : ITenantConnectionFactory
{
    public async Task<DbConnection> OpenAsync(CancellationToken ct)
    {
        var context = accessor.Current ?? throw new TenantRoutingException(TenantRoutingFailure.MissingTenant);
        // Re-read the registry for each new connection, including tenant disablement/binding changes.
        var tenant = await registry.FindByIdAsync(context.Id, ct);
        if (tenant is null || !tenant.Enabled) throw new TenantRoutingException(TenantRoutingFailure.TenantUnavailable);
        if (!tenant.Code.Equals(context.Code, StringComparison.Ordinal) || tenant.BindingVersion != context.BindingVersion)
            throw new TenantRoutingException(TenantRoutingFailure.ContextAlreadyBound);
        var configuration = settings.ForTenant(tenant);
        var connection = new SqlConnection(configuration.ConnectionString);
        try
        {
            await connection.OpenAsync(ct);
            var actual = await connection.QuerySingleAsync<DatabaseIdentity>(new CommandDefinition(
                "SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')) ServerName,DB_NAME() DatabaseName", cancellationToken: ct));
            if (!string.Equals(actual.ServerName, tenant.DatabaseServerName, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(actual.DatabaseName, tenant.DatabaseName, StringComparison.OrdinalIgnoreCase))
                throw new TenantRoutingException(TenantRoutingFailure.DatabaseBindingMismatch);
            return connection;
        }
        catch (Exception ex)
        {
            await connection.DisposeAsync();
            if (ex is SqlException or InvalidOperationException)
                throw new TenantRoutingException(TenantRoutingFailure.DatabaseUnavailable);
            throw;
        }
    }

    private sealed record DatabaseIdentity(string ServerName, string DatabaseName);
}
