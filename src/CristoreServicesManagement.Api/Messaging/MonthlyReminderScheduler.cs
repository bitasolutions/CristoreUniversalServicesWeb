using CristoreServicesManagement.Api.Platform;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;

namespace CristoreServicesManagement.Api.Messaging;

/// <summary>
/// M25 monthly balance reminders. Each pass visits every active tenant in its own DI scope bound to that tenant by id:
/// it closes finished runs, then queues this month's list when the tenant switched reminders on and the day and time
/// have come. A tenant with the setting off is read and left alone. Sending is done by <see cref="SmsReminderQueue"/>.
/// </summary>
public sealed class MonthlyReminderScheduler(IServiceScopeFactory scopes, SmsReminderQueue queue, ILogger<MonthlyReminderScheduler> logger)
{
    private readonly HashSet<Guid> failing = [];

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
                if (failing.Remove(tenant.Id)) logger.LogInformation("Monthly reminders resumed for tenant {Tenant}.", tenant.Code);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Logged once per outage so an unmigrated or offline tenant does not flood the log every pass.
                if (failing.Add(tenant.Id)) logger.LogWarning(e, "Monthly reminders are paused for tenant {Tenant}.", tenant.Code);
            }
        }
    }

    public async Task<MonthlyRunOutcome> DrainTenant(Guid tenantId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ITenantContextResolver>().ResolveByIdAsync(tenantId, ct);
        // Owner 29 Dec 2026: an expired licence pauses monthly reminders until peter renews it.
        if (await LicenceGate.Expired(scope.ServiceProvider, tenantId, ct)) return MonthlyRunOutcome.NotDue;
        var store = scope.ServiceProvider.GetRequiredService<IMonthlyReminderStore>();
        await store.FinishRuns(ct);
        var outcome = await store.RunDue(ct);
        if (outcome == MonthlyRunOutcome.Started) queue.Wake();
        return outcome;
    }
}

public sealed class MonthlyReminderDispatcher(MonthlyReminderScheduler scheduler, ILogger<MonthlyReminderDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan Poll = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await scheduler.DrainAll(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning(e, "Monthly reminder pass failed."); }
            try { await Task.Delay(Poll, stoppingToken); }
            catch (OperationCanceledException) { }
        }
    }
}
