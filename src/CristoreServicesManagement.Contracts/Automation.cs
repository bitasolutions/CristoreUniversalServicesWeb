namespace CristoreServicesManagement.Contracts;

/// <summary>What kind of automatic action an automation log row records.</summary>
public static class AutomationKinds
{
    public const string Numbers = "numbers";
    public const string AccountSms = "account-sms";
    /// <summary>M22: a payment received through a payment link or pull, written to mpesa_details (or a duplicate / failure).</summary>
    public const string Intake = "intake";
    /// <summary>M22: one scheduled M-Pesa pull run.</summary>
    public const string Pull = "pull";
    /// <summary>M24: one automatic matching attempt of an API payment.</summary>
    public const string Match = "match";
    /// <summary>M24: one payment receipt or thank-you SMS.</summary>
    public const string Receipt = "receipt";
    /// <summary>M25: one monthly balance reminder (per customer) or one monthly run summary.</summary>
    public const string Reminder = "reminder";
}

/// <summary>One automatic action: Status is done, skipped or failed.</summary>
public sealed record AutomationLogEntry(string Kind, string Status, int? CustomerId, string? Account, string? Phone, string? Reference, string Message, long? ActorId);
public sealed record AutomationLogView(long Id, DateTime RecordedUtc, string Kind, string Status, int? CustomerId, string? Account, string? CustomerName,
    string? Phone, string? Reference, string Message);
public sealed record AutomationLogPage(IReadOnlyList<AutomationLogView> Items, int Total);

/// <summary>Company letter (K for K1, K2...), whether customers need an ID number, and the numbering state.</summary>
public sealed record AutomationSettingsView(string? AccountPrefix, bool PrefixLocked, bool RequireIdNo, int NextNumber, int CustomersWithoutNumber, string Version);
public sealed record AutomationSettingsInput(string? AccountPrefix, bool RequireIdNo);
public sealed record AutomationSettingsUpdate(string? Version, AutomationSettingsInput Changes);
public sealed record AssignNumbersResult(int Assigned, string? First, string? Last, AutomationSettingsView Settings);

/// <summary>Sent = accepted by the SMS API (delivery is not confirmed).</summary>
public sealed record AccountNumberSmsResult(bool Sent, string? Mobile, string Message, string Description);
