using CristoreServicesManagement.Application.Tenancy;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;

// The callback reads server configuration only. Do not construct it from request data.
public sealed class TenantConnectionSettings(Func<string, string?> readConnectionString)
{
    /// <summary>
    /// Provisioned tenants share this server-only connection string; their registered database name is filled in. The registry
    /// keeps connection names unique, so each one is registered as "TenantTemplate:&lt;code&gt;" (see <see cref="TemplateConnectionFor"/>).
    /// </summary>
    public const string TemplateConnectionName = "TenantTemplate";

    public static string TemplateConnectionFor(string code) => TemplateConnectionName + ":" + code;

    private static bool UsesTemplate(string connectionName) =>
        connectionName.Equals(TemplateConnectionName, StringComparison.OrdinalIgnoreCase) ||
        connectionName.StartsWith(TemplateConnectionName + ":", StringComparison.OrdinalIgnoreCase);

    public SqlConnectionStringBuilder Master()
    {
        var settings = Read("Master");
        if (!IsBusinessDatabaseName(settings.InitialCatalog) ||
            settings.InitialCatalog.Equals("universal", StringComparison.OrdinalIgnoreCase) ||
            settings.InitialCatalog.Equals("CristoreServicesManagement_Test", StringComparison.OrdinalIgnoreCase))
            throw new TenantRoutingException(TenantRoutingFailure.ConfigurationInvalid);
        return settings;
    }

    /// <summary>
    /// The server-level identity allowed to create databases (tenant provisioning); null when this server has none, which
    /// switches creating companies off. Never a tenant or master runtime identity.
    /// </summary>
    public SqlConnectionStringBuilder? Provisioning()
    {
        if (string.IsNullOrWhiteSpace(readConnectionString("Provisioning"))) return null;
        var settings = Read("Provisioning", requireDatabase: false);
        settings.InitialCatalog = "master";
        return settings;
    }

    public SqlConnectionStringBuilder ForTenant(TenantRegistration tenant)
    {
        if (string.IsNullOrWhiteSpace(tenant.ConnectionName) ||
            tenant.ConnectionName.Equals("Master", StringComparison.OrdinalIgnoreCase) ||
            !IsBusinessDatabaseName(tenant.DatabaseName))
            throw new TenantRoutingException(TenantRoutingFailure.ConfigurationInvalid);
        SqlConnectionStringBuilder settings;
        if (UsesTemplate(tenant.ConnectionName))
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
