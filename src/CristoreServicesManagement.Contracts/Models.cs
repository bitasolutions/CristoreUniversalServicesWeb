namespace CristoreServicesManagement.Contracts;

public sealed record LoginRequest(string Username, string Password, string? TenantCode = null);
public sealed record TenantSessionView(Guid Id, string Code, string Name);
public sealed record SessionView(long Id, string Username, string[] Permissions, string Role = "user", TenantSessionView? Tenant = null, bool MustChangePassword = false);
// Canonical desktop dbo.estate (estate_no, estate, start_no, charges). See docs/modules/M03-estates-plan.md.
public sealed record EstateInput(string Code, string Name, int StartNo, decimal Charges);
public sealed record EstateView(int Id, string Code, string Name, int StartNo, decimal Charges);
/// <summary>Original = values as last loaded; the update is rejected with 409 if the row changed since.</summary>
public sealed record EstateUpdate(EstateInput Original, EstateInput Changes);
public sealed record CustomerInput(long EstateId, string Name, string Contact, DateTime BillingStartDate,
    decimal OpeningAmount, DateTime OpeningDate, string Currency, string OpeningReason);
public sealed record CustomerView(long Id, string AccountNumber, long EstateId, string Name, string Contact, DateTime BillingStartDate);
public sealed record OpeningView(long CustomerId, decimal Amount, DateTime BusinessDate, string Currency,
    string Reason, string Provenance, string Actor, DateTime RecordedUtc, string CorrelationId);
public sealed record CustomerDetail(CustomerView Customer, OpeningView Opening);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record AccountView(long Id, string Username, string RoleName);
