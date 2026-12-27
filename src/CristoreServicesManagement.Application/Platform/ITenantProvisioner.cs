using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Application.Platform;

/// <summary>Creates company databases from the desktop baseline plus the tenant migrations, and registers them in the master.</summary>
public interface ITenantProvisioner
{
    /// <summary>False when this server has no ConnectionStrings:Provisioning (creating companies is switched off).</summary>
    bool Available { get; }
    Task<IReadOnlyList<PlatformTenantView>> ListAsync(CancellationToken ct);
    Task<ProvisionResult> CreateAsync(CreateTenantInput input, CancellationToken ct);
    /// <summary>Reruns setup for a company that is not ready yet; null when the id is unknown.</summary>
    Task<ProvisionResult?> RetryAsync(Guid id, CancellationToken ct);
}

/// <summary>Thrown when creating companies is not configured on this server.</summary>
public sealed class ProvisioningUnavailableException() : Exception(Text)
{
    public const string Text = "Creating companies is not available on this server.";
}
