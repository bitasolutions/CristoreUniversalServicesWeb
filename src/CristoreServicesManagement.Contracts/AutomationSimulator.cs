namespace CristoreServicesManagement.Contracts;

// M26 automation simulator. Mode: "paybill" | "buygoods" | null (the company's own).
// SmsTo: real runs only (required there) — every receipt / thank-you SMS for the simulated payment goes to this number.
public sealed record SimulatedPaymentInput(string? Mode, decimal Amount, string? Phone, string? Name, string? Account,
    DateTime? PaidAtEat, bool AsIfAutoMatch, bool AsIfReceipts, string? SmsTo = null);

/// <summary>Key: received | matched | posted | acknowledgement. State: done | skipped | not-reached | failed.</summary>
public sealed record SimulationStep(string Key, string State, string Message);
public sealed record SimulatedCandidate(string Account, string Name);
public sealed record SimulatedPosting(string Account, string Name, int Year, int Month, decimal Amount, decimal? OwedBefore, decimal? OwedAfter);
/// <summary>Kind: receipt | thanks. Status: pending (would be sent) | skipped (Error says why).</summary>
public sealed record SimulatedReceipt(string Kind, string Status, string? Phone, string Message, string? Error);
public sealed record SimulatedLogLine(string Kind, string Status, string? Account, string Message);
public sealed record PaymentSimulation(string TransactionId, bool Paybill, IReadOnlyList<SimulationStep> Steps,
    string? MatchReason, IReadOnlyList<SimulatedCandidate> Candidates, SimulatedPosting? Posting,
    IReadOnlyList<SimulatedReceipt> Receipts, IReadOnlyList<SimulatedLogLine> Log);

/// <summary>Random scenarios: Mode "paybill" | "buygoods" (required); the two pretend switches apply to every payment.</summary>
public sealed record ScenarioInput(string? Mode, bool AsIfAutoMatch, bool AsIfReceipts, string? SmsTo = null);
/// <summary>Case: Exact | More | Less | Another way | No match. Account/Name/Owed: the picked customer (null for No match).</summary>
public sealed record PaymentScenario(string Case, string? Account, string? Name, decimal? Owed, SimulatedPaymentInput Input, PaymentSimulation Result);
/// <summary>Note: why some cases are missing (too few customers), else null.</summary>
public sealed record ScenarioRun(bool Paybill, IReadOnlyList<PaymentScenario> Items, string? Note);

public sealed record ReasonCount(string Reason, int Count);
/// <summary>Rows: the first 200 of the list this month's automatic run would queue.</summary>
public sealed record MonthlyReminderPreview(bool Enabled, int? TemplateId, string? TemplateTitle, string? BlockedReason,
    int Owing, int Eligible, int Skipped, IReadOnlyList<ReasonCount> SkipReasons, IReadOnlyList<SmsReminderRecipient> Rows);
/// <summary>Allowed: real simulated payments (any company while the simulator is on). RemindersAllowed: Run reminders now (allow-listed databases only).</summary>
public sealed record RealRunStatus(bool Allowed, string? Reason, bool RemindersAllowed = false);
/// <summary>Random scenarios saved for real: queued through the real path (the company's own settings and Paybill/Buy Goods).</summary>
public sealed record QueuedScenario(string Case, string? Account, string? Name, decimal? Owed, SimulatedPaymentInput Input, string TransactionId);
public sealed record ScenarioQueued(bool Paybill, IReadOnlyList<QueuedScenario> Items, string? Note);
/// <summary>Stage: waiting | unmatched | matched | failed | undone. Receipt*: the queued receipt / thank-you SMS, if any.</summary>
public sealed record SimulatedPaymentStatus(string TransactionId, string Stage, string? Account, int? Year, int? Month,
    string? ReceiptStatus, string? ReceiptPhone, string? ReceiptError, string? LastLog);
public sealed record UndoFailure(string TransactionId, string Reason);
/// <summary>Pending: still being processed, left for a later undo.</summary>
public sealed record UndoResult(int Undone, IReadOnlyList<UndoFailure> Failed, int Pending);
public sealed record TestPaymentQueued(string TransactionId);
/// <summary>Outcome: started | already-ran | off | blocked | nothing-owed.</summary>
public sealed record ReminderRunNowResult(string Outcome, string Message);
public sealed record PullNowResult(int Fetched);
