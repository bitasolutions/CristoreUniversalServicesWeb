namespace CristoreServicesManagement.Contracts;

// M26 automation simulator. Mode: "paybill" | "buygoods" | null (the company's own).
public sealed record SimulatedPaymentInput(string? Mode, decimal Amount, string? Phone, string? Name, string? Account,
    DateTime? PaidAtEat, bool AsIfAutoMatch, bool AsIfReceipts);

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
