namespace CristoreServicesManagement.Contracts;

/// <summary>
/// A company in the master registry. Ready = enabled; a company whose setup failed stays not ready until Retry setup succeeds.
/// Licence fields (owner 29 Dec 2026) are null until peter sets a licence.
/// </summary>
public sealed record PlatformTenantView(Guid Id, string Code, string Name, string DatabaseName, bool Ready, DateTime CreatedUtc,
    DateTime? LicenceEndsOn = null, decimal? LicenceCharge = null, int? LicencePeriodMonths = null);

/// <summary>DatabaseName is optional; it defaults to Cristore_ plus the code. The first licence is optional (the page asks for it).</summary>
public sealed record CreateTenantInput(string Code, string Name, string? DatabaseName,
    DateTime? LicenceEndsOn = null, decimal? LicenceCharge = null, int? LicencePeriodMonths = null);

/// <summary>Steps lists the setup steps that finished, in order; FailedStep and Error say where and why setup stopped.</summary>
public sealed record ProvisionResult(PlatformTenantView Tenant, IReadOnlyList<string> Steps, string? FailedStep, string? Error);

/// <summary>Peter renews or reactivates a company: the new end date (last usable day), its charge and billing period.</summary>
public sealed record LicenceInput(DateTime EndsOn, decimal Charge, int PeriodMonths, string? Note);

public sealed record LicenceHistoryView(DateTime? OldEndsOn, DateTime NewEndsOn, decimal Charge, int PeriodMonths, string? Note, string RecordedBy, DateTime RecordedUtc);

/// <summary>The signed-in company's licence. State: NotSet, Active, EndsSoon or Expired (view only).</summary>
public sealed record LicenceView(string State, DateTime? EndsOn, int? DaysLeft);
