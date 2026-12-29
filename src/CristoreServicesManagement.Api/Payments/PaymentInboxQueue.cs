using CristoreServicesManagement.Api.Platform;
using System.Threading.Channels;
using CristoreServicesManagement.Api.Messaging;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;

namespace CristoreServicesManagement.Api.Payments;

/// <summary>
/// M22: processes each active company's payment inbox in its own DI scope bound to that company by id, so a payment is only
/// ever written to the database of the company whose link received it. A received payment wakes the processor early.
/// </summary>
public sealed class PaymentInboxQueue(IServiceScopeFactory scopes, ILogger<PaymentInboxQueue> logger, ReceiptQueue receipts) : IPaymentInboxSignal
{
    private const int Batch = 100;
    private readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly HashSet<Guid> failing = [];

    public void Signal() => wake.Writer.TryWrite(true);

    public async Task WaitAsync(TimeSpan poll, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(poll);
        try { await wake.Reader.ReadAsync(timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    public async Task DrainAll(CancellationToken ct)
    {
        IReadOnlyList<TenantRegistration> tenants;
        using (var scope = scopes.CreateScope())
            tenants = await scope.ServiceProvider.GetRequiredService<ITenantRegistry>().ListActiveAsync(ct);
        foreach (var tenant in tenants)
        {
            try
            {
                await DrainTenant(tenant.Id, ct);
                if (failing.Remove(tenant.Id)) logger.LogInformation("Payment processing resumed for tenant {Tenant}.", tenant.Code);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Logged once per outage so an unmigrated or offline tenant does not flood the log every poll.
                if (failing.Add(tenant.Id)) logger.LogWarning(e, "Payment processing is paused for tenant {Tenant}.", tenant.Code);
            }
        }
    }

    /// <summary>
    /// Processes the tenant's pending inbox rows (one pass, at most one batch), then M24 automatic matching of stored payments.
    /// Matching runs in its own transactions after intake, so a billing problem never stops a payment being recorded. Returns rows handled.
    /// </summary>
    public async Task<int> DrainTenant(Guid tenantId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ITenantContextResolver>().ResolveByIdAsync(tenantId, ct);
        var stored = await scope.ServiceProvider.GetRequiredService<IPaymentIntakeStore>().ProcessPending(Batch, ct);
        var matched = 0;
        // Owner 29 Dec 2026: an expired licence still stores payments (above) but leaves matching until peter renews it.
        if (!await LicenceGate.Expired(scope.ServiceProvider, tenantId, ct))
        try { matched = await scope.ServiceProvider.GetRequiredService<IAutoMatchStore>().MatchPending(Batch, ct); }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Intake above has committed; only matching is affected, and the rows stay pending for the next pass.
            logger.LogWarning(e, "Automatic matching failed for tenant {TenantId}.", tenantId);
        }
        // Receipts and thank-yous queued by intake or matching go out soon instead of at the next poll.
        if (stored + matched > 0) receipts.Wake();
        return stored + matched;
    }
}

public sealed class PaymentInboxDispatcher(PaymentInboxQueue queue, ILogger<PaymentInboxDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await queue.DrainAll(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning(e, "Payment inbox pass failed."); }
            await queue.WaitAsync(Poll, stoppingToken);
        }
    }
}
