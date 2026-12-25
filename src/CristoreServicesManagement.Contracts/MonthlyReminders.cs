namespace CristoreServicesManagement.Contracts;

/// <summary>M25: the month's run as the settings card shows it. Status: sending, done or blocked.</summary>
public sealed record MonthlyRunSummary(int Year, int Month, string Status, int Queued, int Skipped, int? Sent, int? Failed, string? Message);

/// <summary>M25 settings: Monthly balance reminders. Day 1-28, Time HH:mm EAT. NextRunEat is null when off.</summary>
public sealed record MonthlyReminderSettingsView(bool Enabled, int Day, string Time, int? TemplateId, string? TemplateTitle,
    MonthlyRunSummary? LastRun, DateTime? NextRunEat, string Version);

public sealed record MonthlyReminderSettingsUpdate(bool Enabled, int Day, string Time, int? TemplateId, string Version);
