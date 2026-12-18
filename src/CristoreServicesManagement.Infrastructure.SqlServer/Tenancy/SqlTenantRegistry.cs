using CristoreServicesManagement.Application.Tenancy;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;

public sealed class SqlTenantRegistry(TenantConnectionSettings settings) : ITenantRegistry
{
    private const string Columns = "Id,Code,Name,ConnectionName,DatabaseServerName,DatabaseName,Enabled,CONVERT(varchar(16),[Version],2) BindingVersion";

    public async Task<IReadOnlyList<TenantRegistration>> ListActiveAsync(CancellationToken ct)
    {
        var master = settings.Master();
        try
        {
            await using var connection = new SqlConnection(master.ConnectionString);
            await connection.OpenAsync(ct);
            return (await connection.QueryAsync<TenantRegistration>(new CommandDefinition(
                $"SELECT {Columns} FROM platform.Tenants WHERE Enabled=1 ORDER BY Code", cancellationToken: ct))).AsList();
        }
        catch (SqlException) { throw new TenantRoutingException(TenantRoutingFailure.CatalogUnavailable); }
        catch (InvalidOperationException) { throw new TenantRoutingException(TenantRoutingFailure.CatalogUnavailable); }
    }

    public Task<TenantRegistration?> FindByCodeAsync(string code, CancellationToken ct) =>
        FindAsync($"SELECT {Columns} FROM platform.Tenants WHERE Code=@code", new { code }, ct);

    public Task<TenantRegistration?> FindByIdAsync(Guid id, CancellationToken ct) =>
        FindAsync($"SELECT {Columns} FROM platform.Tenants WHERE Id=@id", new { id }, ct);

    private async Task<TenantRegistration?> FindAsync(string sql, object parameters, CancellationToken ct)
    {
        var master = settings.Master();
        try
        {
            await using var connection = new SqlConnection(master.ConnectionString);
            await connection.OpenAsync(ct);
            return await connection.QuerySingleOrDefaultAsync<TenantRegistration>(new CommandDefinition(sql, parameters, cancellationToken: ct));
        }
        catch (SqlException) { throw new TenantRoutingException(TenantRoutingFailure.CatalogUnavailable); }
        catch (InvalidOperationException) { throw new TenantRoutingException(TenantRoutingFailure.CatalogUnavailable); }
    }
}
