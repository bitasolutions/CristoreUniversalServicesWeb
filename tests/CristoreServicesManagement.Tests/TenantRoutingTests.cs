using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;

namespace CristoreServicesManagement.Tests;

public class TenantRoutingTests
{
    private static readonly TenantRegistration Tenant = new(Guid.NewGuid(), "tenant-a", "A", "TenantOne", "server", "TenantDatabase", true, "01");

    [Theory]
    [InlineData("tenant-a")]
    [InlineData("tenant_a")]
    [InlineData(" TENANT-A ")]
    public async Task NormalizesValidCandidateCodes(string code)
    {
        var registry = new Registry(Tenant with { Code = code.Trim().ToLowerInvariant() });
        var accessor = new TenantContextAccessor();
        var result = await new TenantContextResolver(registry, accessor).ResolveByCodeAsync(code, default);
        Assert.Equal(code.Trim().ToLowerInvariant(), result.Code);
        Assert.Same(result, accessor.Current);
    }

    [Theory]
    [InlineData("", TenantRoutingFailure.MissingTenant)]
    [InlineData(" ", TenantRoutingFailure.MissingTenant)]
    [InlineData("a@b", TenantRoutingFailure.InvalidTenant)]
    [InlineData("_abc", TenantRoutingFailure.InvalidTenant)]
    [InlineData("é", TenantRoutingFailure.InvalidTenant)]
    [InlineData("a\nb", TenantRoutingFailure.InvalidTenant)]
    public async Task InvalidCandidatesNeverReadRegistry(string code, TenantRoutingFailure failure)
    {
        var registry = new Registry(Tenant);
        var resolver = new TenantContextResolver(registry, new TenantContextAccessor());
        Assert.Equal(failure, (await Assert.ThrowsAsync<TenantRoutingException>(() => resolver.ResolveByCodeAsync(code, default))).Failure);
        Assert.Equal(0, registry.Reads);
    }

    [Fact]
    public async Task UnknownDisabledAndSwitchingFailClosed()
    {
        var registry = new Registry(Tenant);
        var accessor = new TenantContextAccessor();
        var resolver = new TenantContextResolver(registry, accessor);
        Assert.Equal(TenantRoutingFailure.TenantUnavailable, (await Assert.ThrowsAsync<TenantRoutingException>(() => resolver.ResolveByCodeAsync("missing", default))).Failure);
        await resolver.ResolveByCodeAsync(Tenant.Code, default);
        registry.Value = Tenant with { Id = Guid.NewGuid(), Code = "tenant-b" };
        Assert.Equal(TenantRoutingFailure.ContextAlreadyBound, (await Assert.ThrowsAsync<TenantRoutingException>(() => resolver.ResolveByCodeAsync("tenant-b", default))).Failure);
        Assert.Equal(Tenant.Id, accessor.Current!.Id);
        registry.Value = Tenant with { Enabled = false };
        Assert.Equal(TenantRoutingFailure.TenantUnavailable, (await Assert.ThrowsAsync<TenantRoutingException>(() => resolver.ResolveByIdAsync(Tenant.Id, default))).Failure);
    }

    [Fact]
    public async Task ConnectionsRequireContextAndRejectRemappedBindingBeforeOpeningSql()
    {
        var registry = new Registry(Tenant);
        var accessor = new TenantContextAccessor();
        var factory = new SqlTenantConnectionFactory(registry, accessor, Settings());
        Assert.Equal(TenantRoutingFailure.MissingTenant, (await Assert.ThrowsAsync<TenantRoutingException>(() => factory.OpenAsync(default))).Failure);
        await new TenantContextResolver(registry, accessor).ResolveByCodeAsync(Tenant.Code, default);
        registry.Value = Tenant with { BindingVersion = "02" };
        Assert.Equal(TenantRoutingFailure.ContextAlreadyBound, (await Assert.ThrowsAsync<TenantRoutingException>(() => factory.OpenAsync(default))).Failure);
    }

    [Fact]
    public void SecretReferencesNeverFallBackToApplicationOrMaster()
    {
        Assert.Equal(TenantRoutingFailure.ConfigurationInvalid, Assert.Throws<TenantRoutingException>(() => Settings().ForTenant(Tenant with { ConnectionName = "missing" })).Failure);
        Assert.Equal(TenantRoutingFailure.ConfigurationInvalid, Assert.Throws<TenantRoutingException>(() => Settings().ForTenant(Tenant with { ConnectionName = "Master" })).Failure);
        Assert.Equal(TenantRoutingFailure.DatabaseBindingMismatch, Assert.Throws<TenantRoutingException>(() => Settings().ForTenant(Tenant with { DatabaseName = "OtherDatabase" })).Failure);
    }

    [Fact]
    public void TemplateConnectionUsesTheRegisteredDatabase()
    {
        var settings = Template("Server=server;Integrated Security=true").ForTenant(Tenant with { ConnectionName = TenantConnectionSettings.TemplateConnectionName, DatabaseName = "NewCo_Db" });
        Assert.Equal("NewCo_Db", settings.InitialCatalog);
        Assert.Equal("server", settings.DataSource);
        Assert.Equal("NewCo_Db", Template("Server=server;Database=master;Integrated Security=true").ForTenant(Tenant with { ConnectionName = "TenantTemplate", DatabaseName = "NewCo_Db" }).InitialCatalog);
        // The registry keeps connection names unique, so each provisioned company is registered as TenantTemplate:<code>.
        Assert.Equal("NewCo_Db", Template("Server=server;Integrated Security=true").ForTenant(Tenant with { ConnectionName = TenantConnectionSettings.TemplateConnectionFor("newco"), DatabaseName = "NewCo_Db" }).InitialCatalog);
    }

    [Fact]
    public void TemplateConnectionRefusesTheMasterDatabaseAndATemplateWithADatabase()
    {
        var template = Template("Server=server;Integrated Security=true");
        Assert.Equal(TenantRoutingFailure.DatabaseBindingMismatch, Assert.Throws<TenantRoutingException>(() => template.ForTenant(Tenant with { ConnectionName = "TenantTemplate", DatabaseName = "RegistryDatabase" })).Failure);
        Assert.Equal(TenantRoutingFailure.ConfigurationInvalid, Assert.Throws<TenantRoutingException>(() => template.ForTenant(Tenant with { ConnectionName = "TenantTemplate", DatabaseName = "msdb" })).Failure);
        Assert.Equal(TenantRoutingFailure.ConfigurationInvalid, Assert.Throws<TenantRoutingException>(() =>
            Template("Server=server;Database=TenantDatabase;Integrated Security=true").ForTenant(Tenant with { ConnectionName = "TenantTemplate", DatabaseName = "NewCo_Db" })).Failure);
        Assert.Equal(TenantRoutingFailure.ConfigurationInvalid, Assert.Throws<TenantRoutingException>(() =>
            Settings().ForTenant(Tenant with { ConnectionName = "TenantTemplate", DatabaseName = "NewCo_Db" })).Failure);
    }

    private static TenantConnectionSettings Template(string template) => new(name => name switch
    {
        "Master" => "Server=server;Database=RegistryDatabase;Integrated Security=true",
        "TenantTemplate" => template,
        _ => null
    });

    private static TenantConnectionSettings Settings() => new(name => name switch
    {
        "Master" => "Server=server;Database=RegistryDatabase;Integrated Security=true",
        "TenantOne" => "Server=server;Database=TenantDatabase;Integrated Security=true",
        "Application" => "Server=server;Database=universal;Integrated Security=true",
        _ => null
    });

    private sealed class Registry(TenantRegistration value) : ITenantRegistry
    {
        public Task<IReadOnlyList<TenantRegistration>> ListActiveAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<TenantRegistration>>(Value.Enabled ? [Value] : []);
        public TenantRegistration Value { get; set; } = value;
        public int Reads { get; private set; }
        public Task<TenantRegistration?> FindByCodeAsync(string code, CancellationToken ct) { Reads++; return Task.FromResult<TenantRegistration?>(code == Value.Code ? Value : null); }
        public Task<TenantRegistration?> FindByIdAsync(Guid id, CancellationToken ct) { Reads++; return Task.FromResult<TenantRegistration?>(id == Value.Id ? Value : null); }
    }
}
