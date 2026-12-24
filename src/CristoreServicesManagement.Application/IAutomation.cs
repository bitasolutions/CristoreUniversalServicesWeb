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
}
