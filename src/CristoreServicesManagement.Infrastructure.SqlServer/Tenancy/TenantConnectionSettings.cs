using CristoreServicesManagement.Application.Tenancy;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;

// The callback reads server configuration only. Do not construct it from request data.
public sealed class TenantConnectionSettings(Func<string, string?> readConnectionString)
{
    /// <summary>Provisioned tenants share this server-only connection string; their registered database name is filled in.</summary>
    public const string TemplateConnectionName = "TenantTemplate";

    public SqlConnectionStringBuilder Master()
    {
        var settings = Read("Master");
        if (!IsBusinessDatabaseName(settings.InitialCatalog) ||
            settings.InitialCatalog.Equals("universal", StringComparison.OrdinalIgnoreCase) ||
            settings.InitialCatalog.Equals("CristoreServicesManagement_Test", StringComparison.OrdinalIgnoreCase))
            throw new TenantRoutingException(TenantRoutingFailure.ConfigurationInvalid);
        return settings;
    }

    public SqlConnectionStringBuilder ForTenant(TenantRegistration tenant)
    {
        if (string.IsNullOrWhiteSpace(tenant.ConnectionName) ||
            tenant.ConnectionName.Equals("Master", StringComparison.OrdinalIgnoreCase) ||
            !IsBusinessDatabaseName(tenant.DatabaseName))
            throw new TenantRoutingException(TenantRoutingFailure.ConfigurationInvalid);
        SqlConnectionStringBuilder settings;
        if (tenant.ConnectionName.Equals(TemplateConnectionName, StringComparison.OrdinalIgnoreCase))
        {
            settings = Read(TemplateConnectionName, requireDatabase: false);
            if (!string.IsNullOrEmpty(settings.InitialCatalog) && !settings.InitialCatalog.Equals("master", StringComparison.OrdinalIgnoreCase))
                throw new TenantRoutingException(TenantRoutingFailure.ConfigurationInvalid);
            settings.InitialCatalog = tenant.DatabaseName;
        }
        else settings = Read(tenant.ConnectionName);
        if (!settings.InitialCatalog.Equals(tenant.DatabaseName, StringComparison.OrdinalIgnoreCase) ||
            settings.InitialCatalog.Equals(Master().InitialCatalog, StringComparison.OrdinalIgnoreCase))
            throw new TenantRoutingException(TenantRoutingFailure.DatabaseBindingMismatch);
        return settings;
    }

    public static bool IsBusinessDatabaseName(string name) =>
        !string.IsNullOrWhiteSpace(name) &&
        name.Equals(name.Trim(), StringComparison.Ordinal) &&
        !new[] { "master", "model", "msdb", "tempdb" }.Contains(name, StringComparer.OrdinalIgnoreCase) &&
        !name.StartsWith("CristoreServicesManagement_Legacy", StringComparison.OrdinalIgnoreCase);

    private SqlConnectionStringBuilder Read(string name, bool requireDatabase = true)
    {
        var value = readConnectionString(name);
        if (string.IsNullOrWhiteSpace(value)) throw new TenantRoutingException(TenantRoutingFailure.ConfigurationInvalid);
        try
        {
            var settings = new SqlConnectionStringBuilder(value);
            if (string.IsNullOrWhiteSpace(settings.DataSource) || (requireDatabase && string.IsNullOrWhiteSpace(settings.InitialCatalog)) ||
                !string.IsNullOrWhiteSpace(settings.AttachDBFilename))
                throw new TenantRoutingException(TenantRoutingFailure.ConfigurationInvalid);
            return settings;
        }
        catch (ArgumentException) { throw new TenantRoutingException(TenantRoutingFailure.ConfigurationInvalid); }
    }
}
