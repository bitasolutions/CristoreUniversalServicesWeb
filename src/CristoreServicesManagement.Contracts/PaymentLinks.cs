namespace CristoreServicesManagement.Contracts;

/// <summary>M22 payment links settings. Secrets (link secret, Equity password, tokens) are never returned.</summary>
public sealed record PaymentLinkSettingsView(bool IsPaybill, string? TillNumber, bool PullEnabled, bool LinkSet, string? EquityUsername,
    bool EquityPasswordSet, string? EquityBillerCode, string Version, bool AutoMatch = false);

/// <summary>Blank NewEquityPassword keeps the stored one; a blank EquityUsername removes the Equity login. AutoMatch null (an older browser copy) keeps the stored value.</summary>
public sealed record PaymentLinkSettingsUpdate(string? Version, bool IsPaybill, string? TillNumber, bool PullEnabled, string? EquityUsername,
    string? NewEquityPassword, string? EquityBillerCode, bool? AutoMatch = null);

/// <summary>The company's links, shown once when generated. EquityBase is the address Equity Bank appends its paths to.</summary>
public sealed record PaymentLinksCreated(string C2bValidate, string C2bConfirm, string FamilyNotify, string EquityBase);
