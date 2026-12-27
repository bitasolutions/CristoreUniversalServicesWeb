namespace CristoreServicesManagement.Contracts;

/// <summary>A company in the master registry. Ready = enabled; a company whose setup failed stays not ready until Retry setup succeeds.</summary>
public sealed record PlatformTenantView(Guid Id, string Code, string Name, string DatabaseName, bool Ready, DateTime CreatedUtc);

/// <summary>DatabaseName is optional; it defaults to Cristore_ plus the code.</summary>
public sealed record CreateTenantInput(string Code, string Name, string? DatabaseName);

/// <summary>Steps lists the setup steps that finished, in order; FailedStep and Error say where and why setup stopped.</summary>
public sealed record ProvisionResult(PlatformTenantView Tenant, IReadOnlyList<string> Steps, string? FailedStep, string? Error);
