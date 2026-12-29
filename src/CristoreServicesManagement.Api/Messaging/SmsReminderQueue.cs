using CristoreServicesManagement.Api.Platform;
using System.Threading.Channels;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;

namespace CristoreServicesManagement.Api.Messaging;

/// <summary>
/// Server-side sending of confirmed SMS reminder lists. Each tenant is drained in its own DI scope bound to that
/// tenant by id, so connections, the SMS gateway settings and recipients never cross tenants. Claims are durable and
/// serialised in SQL (billing lock + UPDLOCK), so a recipient is attempted at most once even with several senders.
/// </summary>
public sealed class SmsReminderQueue(IServiceScopeFactory scopes, ILogger<SmsReminderQueue> logger)
{
    private readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly HashSet<Guid> failing = [];
    /// <summary>Owner rule: lists with more than 10 messages waiting are sent with the provider's bulk request.</summary>
    public const int BulkThreshold = 10;
    /// <summary>Most getdlr calls per tenant per pass (the provider answers one message per request).</summary>
    public const int DeliveryChecksPerPass = 200;

    /// <summary>Starts a drain soon instead of at the next poll (called after a list is confirmed).</summary>
    public void Wake() => wake.Writer.TryWrite(true);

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
                if (failing.Remove(tenant.Id)) logger.LogInformation("SMS reminder sending resumed for tenant {Tenant}.", tenant.Code);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Logged once per outage so an unmigrated or offline tenant does not flood the log every poll.
                if (failing.Add(tenant.Id)) logger.LogWarning(e, "SMS reminder sending is paused for tenant {Tenant}.", tenant.Code);
            }
        }
    }

    /// <summary>Sends every Pending recipient of the tenant's queued lists. Returns the number of recipients processed.</summary>
    public async Task<int> DrainTenant(Guid tenantId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ITenantContextResolver>().ResolveByIdAsync(tenantId, ct);
        // Owner 29 Dec 2026: an expired licence pauses queued reminder batches until peter renews it.
        if (await LicenceGate.Expired(scope.ServiceProvider, tenantId, ct)) return 0;
        var store = scope.ServiceProvider.GetRequiredService<ISmsReminderStore>();
        var processed = 0;
        foreach (var batch in await store.QueuedBatches(ct))
            while (!ct.IsCancellationRequested)
            {
                // More than BulkThreshold waiting: one sendbulk request (up to 1000); otherwise one message at a time.
                if (await store.PendingCount(batch, ct) > BulkThreshold)
                {
                    var handled = await store.DispatchBulk(batch, 1000, ct);
                    if (handled == 0) break;
                    processed += handled;
                }
                else if (await store.DispatchNext(batch, ct)) processed++;
                else break;
            }
        await store.CheckDeliveries(DeliveryChecksPerPass, ct);
        return processed;
    }
}

public sealed class SmsReminderDispatcher(SmsReminderQueue queue, ILogger<SmsReminderDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await queue.DrainAll(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning(e, "SMS reminder queue pass failed."); }
            await queue.WaitAsync(Poll, stoppingToken);
        }
    }
}
