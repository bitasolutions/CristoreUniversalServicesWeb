namespace CristoreServicesManagement.Contracts;

/// <summary>What kind of automatic action an automation log row records.</summary>
public static class AutomationKinds
{
    public const string Numbers = "numbers";
    public const string AccountSms = "account-sms";
}

/// <summary>One automatic action: Status is done, skipped or failed.</summary>
public sealed record AutomationLogEntry(string Kind, string Status, int? CustomerId, string? Account, string? Phone, string? Reference, string Message, long? ActorId);
public sealed record AutomationLogView(long Id, DateTime RecordedUtc, string Kind, string Status, int? CustomerId, string? Account, string? CustomerName,
    string? Phone, string? Reference, string Message);
public sealed record AutomationLogPage(IReadOnlyList<AutomationLogView> Items, int Total);
