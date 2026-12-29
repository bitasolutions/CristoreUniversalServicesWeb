using CristoreServicesManagement.Api.Platform;
using System.Threading.Channels;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;

namespace CristoreServicesManagement.Api.Messaging;

/// <summary>
/// M24: sends each active company's queued payment receipts in its own DI scope bound to that company by id, so messages,
/// SMS settings and numbers never cross companies. A match wakes it early; otherwise it polls every 15 seconds.
/// </summary>
public sealed class ReceiptQueue(IServiceScopeFactory scopes, ILogger<ReceiptQueue> logger)
{
    private const int Batch = 100;
    private readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly HashSet<Guid> failing = [];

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
                if (failing.Remove(tenant.Id)) logger.LogInformation("Payment receipt sending resumed for tenant {Tenant}.", tenant.Code);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Logged once per outage so an unmigrated or offline tenant does not flood the log every poll.
                if (failing.Add(tenant.Id)) logger.LogWarning(e, "Payment receipt sending is paused for tenant {Tenant}.", tenant.Code);
            }
        }
    }

    /// <summary>Sends the tenant's pending receipts (at most one batch). Returns rows handled.</summary>
    public async Task<int> DrainTenant(Guid tenantId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ITenantContextResolver>().ResolveByIdAsync(tenantId, ct);
        // Owner 29 Dec 2026: an expired licence holds receipts and thank-yous (they go out after renewal).
        if (await LicenceGate.Expired(scope.ServiceProvider, tenantId, ct)) return 0;
        return await scope.ServiceProvider.GetRequiredService<IReceiptStore>().SendPending(Batch, ct);
    }
}

public sealed class ReceiptDispatcher(ReceiptQueue queue, ILogger<ReceiptDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await queue.DrainAll(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning(e, "Payment receipt queue pass failed."); }
            await queue.WaitAsync(Poll, stoppingToken);
        }
    }
}
