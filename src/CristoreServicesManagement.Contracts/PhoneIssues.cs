namespace CristoreServicesManagement.Contracts;

/// <summary>M28 "Phone numbers to fix": Kind is "shared" (on 2+ customers), "same-twice" (tel = second tel) or "format" (not 0 + 9 digits).</summary>
public sealed record PhoneIssue(string Number, string Kind, IReadOnlyList<PhoneIssueCustomer> Customers);

public sealed record PhoneIssueCustomer(int Id, string Account, string Name, string? Contact1, string? Contact2);

public sealed record PhoneConvertSkip(int Id, string Account, string Number, string Reason);

public sealed record PhoneConvertResult(int Converted, IReadOnlyList<PhoneConvertSkip> Skipped);
