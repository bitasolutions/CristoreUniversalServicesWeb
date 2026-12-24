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

/// <summary>One transaction returned by the Safaricom pull API (times are EAT).</summary>
public sealed record PullTransaction(string TransactionId, DateTime TrxDate, string? Msisdn, string? BillReference, string Amount);

/// <summary>Safaricom M-Pesa pull API: signs in with the consumer key/secret and lists a shortcode's payments between two EAT times.</summary>
public interface ISafaricomPullClient
{
    /// <summary>Throws <see cref="PullFailedException"/> (or HttpRequestException) when Safaricom refuses or cannot be reached.</summary>
    Task<IReadOnlyList<PullTransaction>> Query(string baseUrl, string key, string secret, string shortCode, DateTime startEat, DateTime endEat, CancellationToken ct);
}

/// <summary>A pull that Safaricom refused; the message is safe to show and log (no keys or tokens).</summary>
public sealed class PullFailedException(string message) : Exception(message);

/// <summary>M22 settings for payment links: Paybill / Buy Goods, till, pull, Equity login, and generating the link secret.</summary>
public interface IPaymentLinkSettingsStore
{
    Task<CristoreServicesManagement.Contracts.PaymentLinkSettingsView> PaymentLinkSettings(CancellationToken ct);
    /// <summary>newEquityPasswordHash is null to keep the stored password. Refused when the M-Pesa API settings row does not exist.</summary>
    Task<CristoreServicesManagement.Contracts.PaymentLinkSettingsView> SavePaymentLinkSettings(CristoreServicesManagement.Contracts.PaymentLinkSettingsUpdate update,
        string? newEquityPasswordHash, Actor actor, CancellationToken ct);
    /// <summary>Generates and stores (as a hash) a new link secret, which stops the old links at once. Returns the secret, shown once.</summary>
    Task<string> NewPaymentLink(Actor actor, CancellationToken ct);
}
