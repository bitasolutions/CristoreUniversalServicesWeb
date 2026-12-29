using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Application.Platform;

/// <summary>Company licences in the master registry (owner 29 Dec 2026). Only peter's platform endpoints change them.</summary>
public interface ILicenceStore
{
    /// <summary>The company's licence end date; null when none is set (or the registry has no licence columns yet).</summary>
    Task<DateTime?> EndsOn(Guid tenantId, CancellationToken ct);
    Task<IReadOnlyList<LicenceHistoryView>> History(Guid tenantId, CancellationToken ct);
    /// <summary>Sets the licence and records it; null when the company is unknown.</summary>
    Task<PlatformTenantView?> Renew(Guid tenantId, LicenceInput input, string recordedBy, CancellationToken ct);
}
