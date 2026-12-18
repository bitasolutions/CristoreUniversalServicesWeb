namespace CristoreServicesManagement.Contracts;

public sealed record LoginRequest(string Username, string Password, string? TenantCode = null);
public sealed record TenantSessionView(Guid Id, string Code, string Name);
public sealed record SessionView(long Id, string Username, string[] Permissions, string Role = "user", TenantSessionView? Tenant = null, bool MustChangePassword = false);
// Canonical desktop dbo.estate (estate_no, estate, start_no, charges). See docs/modules/M03-estates-plan.md.
public sealed record EstateInput(string Code, string Name, int StartNo, decimal Charges);
public sealed record EstateView(int Id, string Code, string Name, int StartNo, decimal Charges);
/// <summary>Original = values as last loaded; the update is rejected with 409 if the row changed since.</summary>
public sealed record EstateUpdate(EstateInput Original, EstateInput Changes);
// Canonical desktop dbo.customer. See docs/modules/M04-customers-plan.md.
// OpeningBalance is used on create only (read-only afterwards; corrections belong to M05).
public sealed record CustomerInput(string Name, string MpesaName, string Contact1, string? Contact2, string Status, DateTime AccountDate,
    string Category, int? EstateId, string? HouseNo, string? Road, int PaymentPeriod, decimal Charges, DateTime? PreviousPayDate,
    decimal OpeningBalance, bool SmsAllowed, bool WhatsAppAllowed, string FirstPaymentMonth);
/// <summary>HouseCode = dbo.customer.estate_no (estate code + number); HouseNo = gate_house_no.</summary>
public sealed record CustomerView(int Id, string Account, string Name, string? MpesaName, string Contact1, string Contact2, string Status,
    DateTime AccountDate, string Category, int? EstateId, string? EstateName, string HouseCode, string HouseNo, string? Road, int? PaymentPeriod,
    decimal Charges, DateTime? PreviousPayDate, decimal CurrentBalance, bool SmsAllowed, bool WhatsAppAllowed, string FirstPaymentMonth);
public sealed record CustomerUpdate(CustomerInput Original, CustomerInput Changes);
public sealed record CustomerPage(IReadOnlyList<CustomerView> Items, int Total);
/// <summary>NextAccount is indicative only; the server assigns the real account at save.</summary>
public sealed record CustomerDefaults(string NextAccount, DateTime Today, string FirstPaymentMonth);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record AccountView(long Id, string Username, string RoleName);
