namespace CristoreServicesManagement.Contracts;

public sealed record LoginRequest(string Username, string Password);
public sealed record SessionView(long Id, string Username, string[] Permissions);
public sealed record EstateInput(string Code, string Name, decimal DefaultCharge);
public sealed record EstateView(long Id, string Code, string Name, decimal DefaultCharge);
public sealed record CustomerInput(long EstateId, string Name, string Contact, DateTime BillingStartDate,
    decimal OpeningAmount, DateTime OpeningDate, string Currency, string OpeningReason);
public sealed record CustomerView(long Id, string AccountNumber, long EstateId, string Name, string Contact, DateTime BillingStartDate);
public sealed record OpeningView(long CustomerId, decimal Amount, DateTime BusinessDate, string Currency,
    string Reason, string Provenance, string Actor, DateTime RecordedUtc, string CorrelationId);
public sealed record CustomerDetail(CustomerView Customer, OpeningView Opening);
