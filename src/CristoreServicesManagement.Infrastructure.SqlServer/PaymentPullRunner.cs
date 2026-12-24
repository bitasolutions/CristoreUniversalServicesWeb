using System.Globalization;
using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M22: one pull run for the current tenant. Only when pull is switched on and the consumer key/secret are set; asks Safaricom
/// for the last hour and puts each payment in the inbox as source "pull" (stored in the C2B field layout the processor reads).
/// One automation log line per run; failures are logged, never thrown.
/// </summary>
public sealed class PaymentPullRunner(ITenantConnectionFactory connections, IDesktopSecretProtector protector, ISafaricomPullClient client,
    IPaymentIntakeStore store, IPaymentInboxSignal signal, IAutomationLog log, TimeProvider clock)
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(60);

    private sealed record Config(string? Key, string? Secret, string? Shortcode, string? HoCode, bool PullEnabled);

    /// <summary>Returns the number of new payments put in the inbox.</summary>
    public async Task<int> Run(string safaricomBaseUrl, CancellationToken ct)
    {
        Config? config;
        await using (var c = (SqlConnection)await connections.OpenAsync(ct))
            config = await c.QuerySingleOrDefaultAsync<Config>(new CommandDefinition(
                "SELECT TOP (1) [Key], Secret, Shortcode, HoCode, PullEnabled FROM dbo.tblMpesaApiAuth ORDER BY Id", cancellationToken: ct));
        if (config is not { PullEnabled: true }) return 0;
        if (string.IsNullOrWhiteSpace(config.Key) || string.IsNullOrWhiteSpace(config.Secret)) return await Failed("Enter the M-Pesa API key and secret first.", ct);

        var shortCode = string.IsNullOrWhiteSpace(config.Shortcode) ? config.HoCode?.Trim() : config.Shortcode.Trim();
        if (string.IsNullOrEmpty(shortCode)) return await Failed("Set the M-Pesa shortcode first.", ct);
        if (!protector.Configured) return await Failed("Pull needs the server's desktop-compatible key cipher, which is not configured yet.", ct);
        string key, secret;
        try { key = protector.Unprotect(config.Key); secret = protector.Unprotect(config.Secret); }
        catch (Exception e) when (e is ArgumentException or FormatException or System.Security.Cryptography.CryptographicException)
        { return await Failed("The M-Pesa API key or secret could not be opened. Save them again in Settings.", ct); }

        var end = BusinessTime.Now(clock.GetUtcNow());
        IReadOnlyList<PullTransaction> items;
        try { items = await client.Query(safaricomBaseUrl, key, secret, shortCode, end - Window, end, ct); }
        catch (PullFailedException e) { return await Failed(e.Message, ct); }
        catch (HttpRequestException) { return await Failed("Safaricom could not be reached.", ct); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return await Failed("Safaricom did not answer in time.", ct); }

        var added = 0;
        foreach (var item in items)
        {
            var paidAt = item.TrxDate == DateTime.MinValue ? end : item.TrxDate;
            try { PaymentIntakeRules.FromPull(item.TransactionId, paidAt, item.Msisdn, item.BillReference, item.Amount, shortCode); }
            catch (ArgumentException) { continue; }
            var payload = JsonSerializer.Serialize(new Dictionary<string, string?>
            {
                ["TransactionType"] = "Pull", ["TransID"] = item.TransactionId, ["TransTime"] = paidAt.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
                ["TransAmount"] = item.Amount, ["BusinessShortCode"] = shortCode, ["BillRefNumber"] = item.BillReference, ["MSISDN"] = item.Msisdn
            });
            if (await store.Receive(PaymentSources.Pull, item.TransactionId, shortCode, payload, ct)) added++;
        }
        if (added > 0) signal.Signal();
        await log.Write(new AutomationLogEntry(AutomationKinds.Pull, "done", null, null, null, shortCode, $"{added} new of {items.Count}", null), ct);
        return added;
    }

    private async Task<int> Failed(string message, CancellationToken ct)
    {
        await log.Write(new AutomationLogEntry(AutomationKinds.Pull, "failed", null, null, null, null, message, null), ct);
        return 0;
    }
}
