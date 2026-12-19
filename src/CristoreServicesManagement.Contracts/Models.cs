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
/// <summary>Whether another customer already uses a tel number as tel or second tel (owner rule: refused on save).</summary>
public sealed record PhoneCheck(bool InUse, string? Account, string? Name);

// M05 opening balances: one canonical dbo.balance year row (Id = idbalance). See docs/modules/M05-opening-balances-plan.md.
// Paid = sum of the twelve month columns (amounts paid per month). Statement* describe the OB/{account} line, if any.
public sealed record BalanceRowView(int Id, string Account, string? Name, string? HouseCode, int? EstateId, string? EstateName, int Year,
    decimal Charges, decimal Bf, decimal OpeningBalance, decimal CBalance, decimal Paid, decimal? CustomerCharges,
    decimal? StatementAmount = null, int? StatementYear = null, int? FirstYear = null, int? LastYear = null);
public sealed record BalancePage(IReadOnlyList<BalanceRowView> Items, int Total);
/// <summary>Values as last loaded; a correction is rejected with 409 if the row changed since.</summary>
public sealed record BalanceSnapshot(decimal Charges, decimal Bf, decimal OpeningBalance, decimal CBalance, decimal Paid);
public sealed record OpeningBalanceChange(BalanceSnapshot Original, decimal? Annual, decimal? Bf, decimal Charges, string Reason);
public sealed record BalanceChargesChange(BalanceSnapshot Original, decimal Charges, string Reason);

// M06 tenant settings: canonical dbo.company_details and dbo.tblsmssettings (one row each). Secrets are write-only:
// views carry only *Set flags; inputs carry New* values (null or empty = keep the stored secret). Version = opaque stale-check token.
public sealed record CompanySettingsView(int Id, string Name, string Address, string Contact, string Email, string Footer1, string Footer2, string Lnm,
    bool SendPaymentReceipt, bool AutoClear, bool EnableWhatsApp, bool MpesaApi, string ServerUrl, bool UseWhatApi, string WhatApiBaseUrl,
    bool WhatApiKeySet, string InstanceName, string SenderNo, bool CurrentMonthAsStartMonth, bool UseSmsGatewayApp, bool HasLogo, string Version);
/// <summary>LogoBase64: a new PNG/JPEG/BMP logo (max 1 MB), or null to keep the stored logo. Required when no company row exists yet.</summary>
public sealed record CompanySettingsInput(string Name, string Address, string Contact, string? Email, string? Footer1, string? Footer2, string? Lnm,
    bool SendPaymentReceipt, bool AutoClear, bool EnableWhatsApp, bool MpesaApi, string? ServerUrl, bool UseWhatApi, string? WhatApiBaseUrl,
    string? NewWhatApiKey, string? InstanceName, string? SenderNo, bool CurrentMonthAsStartMonth, bool UseSmsGatewayApp, string? LogoBase64 = null);
public sealed record CompanySettingsUpdate(string? Version, CompanySettingsInput Changes);
/// <summary>ApiKeyEditable is false until the desktop-compatible cipher is configured on the server.</summary>
public sealed record SmsSettingsView(int Id, string ComNo, int? Baud, int? GsmTimeOut, string ApiAddress, bool ApiKeySet, bool ApiKeyEditable,
    string SenderId, string PartnerId, int? Mode, int? Pin, string WhatsApp, string Version);
public sealed record SmsSettingsInput(string? ComNo, int? Baud, int? GsmTimeOut, string? ApiAddress, string? NewApiKey, string? SenderId,
    string? PartnerId, int? Mode, int? Pin, string? WhatsApp);
public sealed record SmsSettingsUpdate(string? Version, SmsSettingsInput Changes);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record AccountView(long Id, string Username, string RoleName);
