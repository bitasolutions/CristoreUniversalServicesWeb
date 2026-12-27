namespace CristoreServicesManagement.Contracts;

/// <summary>M28 "Match several": unmatched M-Pesa payments by entry date and search. Month null = each customer's first unpaid month.</summary>
public sealed record BulkMatchQuery(DateTime? From, DateTime? To, string? Search, int? Month);

/// <summary>One proposed match. Ready = exactly one customer and a month to post to; otherwise Reason says why not.</summary>
public sealed record BulkMatchRow(int Id, string TransactionNumber, DateTime? EntryDate, string? Payer, string? Tel, decimal? Amount, bool FromApi,
    string? Account, string? CustomerName, int Year, int? Month, bool Ready, string Reason, int MatchRevision);

/// <summary>A ticked row. Month null = the first unpaid month at the moment it is posted.</summary>
public sealed record BulkMatchItem(int Id, string Account, int? Month, string ExpectedTransactionNumber, decimal ExpectedAmount, int ExpectedMatchRevision);

public sealed record BulkMatchRequest(IReadOnlyList<BulkMatchItem> Items);

public sealed record BulkMatchSkip(int Id, string TransactionNumber, string Reason);

/// <summary>Receipts: null when receipts on manual matching are off; otherwise how many are being sent and which were not (with why).</summary>
public sealed record BulkMatchResult(int Matched, IReadOnlyList<BulkMatchSkip> Skipped, BulkReceiptSummary? Receipts = null);
public sealed record BulkReceiptSummary(int Sending, IReadOnlyList<BulkMatchSkip> NotSent);
