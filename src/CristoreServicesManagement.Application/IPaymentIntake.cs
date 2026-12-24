namespace CristoreServicesManagement.Application;

/// <summary>M22 payment intake for the current tenant: the link check, the inbox and its processing.</summary>
public interface IPaymentIntakeStore
{
    /// <summary>True when the secret matches this company's stored link hash (false when no link has been generated).</summary>
    Task<bool> LinkMatches(string secret, CancellationToken ct);
    /// <summary>Stores the raw payment in dbo.payment_inbox; false (no error) when (source, transaction id) is already there.</summary>
    Task<bool> Receive(string source, string transactionId, string? shortCode, string payloadJson, CancellationToken ct);
    /// <summary>Writes up to max pending inbox rows into dbo.mpesa_details (duplicates skipped, failures retried 5 times). Returns rows handled.</summary>
    Task<int> ProcessPending(int max, CancellationToken ct);
    /// <summary>The Equity Bank login (username and password hash), or null when none is set.</summary>
    Task<EquityAccount?> FindEquityAccount(CancellationToken ct);
    /// <summary>Replaces the Equity token: only its hash is stored, with its expiry (UTC).</summary>
    Task SaveEquityToken(byte[] tokenHash, DateTime expiresUtc, CancellationToken ct);
    /// <summary>True when the token is this company's current, unexpired Equity token.</summary>
    Task<bool> EquityTokenValid(string token, CancellationToken ct);
    /// <summary>Name of the customer whose system account number or ID number matches; empty when none does.</summary>
    Task<string> EquityCustomerName(string? billNumber, CancellationToken ct);
}

public sealed record EquityAccount(string Username, string PasswordHash);

/// <summary>Wakes the inbox processor early after a payment is received.</summary>
public interface IPaymentInboxSignal
{
    void Signal();
}

/// <summary>Placeholder for the password hasher of the Equity Bank login (dbo.equity_api_auth).</summary>
public sealed record EquityCredential(string Username);
