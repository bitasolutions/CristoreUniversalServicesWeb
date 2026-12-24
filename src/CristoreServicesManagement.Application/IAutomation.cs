using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Application;

/// <summary>Records every automatic action (who it happened to, when, and how it ended).</summary>
public interface IAutomationLog
{
    Task Write(AutomationLogEntry entry, CancellationToken ct);
}

public interface IAutomationStore
{
    /// <summary>From/to are EAT business dates, inclusive; both default to today.</summary>
    Task<AutomationLogPage> Log(DateTime? from, DateTime? to, string? kind, string? search, int skip, int take, CancellationToken ct);
    Task<AutomationSettingsView> Settings(CancellationToken ct);
    /// <summary>The company letter cannot change once a number has been issued.</summary>
    Task<AutomationSettingsView> SaveSettings(AutomationSettingsUpdate update, Actor actor, CancellationToken ct);
    /// <summary>Numbers every customer without a system account number, oldest customer first.</summary>
    Task<AssignNumbersResult> AssignNumbers(Actor actor, CancellationToken ct);
    /// <summary>SMS one customer their system account number using the ACCOUNT NUMBER template; null when the customer does not exist.</summary>
    Task<AccountNumberSmsResult?> SendAccountNumber(int customerId, Actor actor, CancellationToken ct);
}
