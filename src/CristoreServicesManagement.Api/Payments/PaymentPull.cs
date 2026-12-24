using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Infrastructure.SqlServer;

namespace CristoreServicesManagement.Api.Payments;

/// <summary>M22: runs the M-Pesa pull for each active company, each in its own scope bound to that company by id.</summary>
public sealed class PaymentPull(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<PaymentPull> logger)
{
    public const string DefaultSafaricomBaseUrl = "https://api.safaricom.co.ke";
    private readonly HashSet<Guid> failing = [];

    private string BaseUrl => configuration["PaymentIntake:SafaricomBaseUrl"] is { Length: > 0 } url ? url : DefaultSafaricomBaseUrl;

    public async Task RunAll(CancellationToken ct)
    {
        IReadOnlyList<TenantRegistration> tenants;
        using (var scope = scopes.CreateScope())
            tenants = await scope.ServiceProvider.GetRequiredService<ITenantRegistry>().ListActiveAsync(ct);
        foreach (var tenant in tenants)
        {
            try
            {
                await RunTenant(tenant.Id, ct);
                if (failing.Remove(tenant.Id)) logger.LogInformation("M-Pesa pull resumed for tenant {Tenant}.", tenant.Code);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                if (failing.Add(tenant.Id)) logger.LogWarning(e, "M-Pesa pull is paused for tenant {Tenant}.", tenant.Code);
            }
        }
    }

    /// <summary>One pull run for the tenant. Returns the number of new payments put in its inbox.</summary>
    public async Task<int> RunTenant(Guid tenantId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ITenantContextResolver>().ResolveByIdAsync(tenantId, ct);
        return await scope.ServiceProvider.GetRequiredService<PaymentPullRunner>().Run(BaseUrl, ct);
    }
}

public sealed class PaymentPullDispatcher(PaymentPull pull, ILogger<PaymentPullDispatcher> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try { await pull.RunAll(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning(e, "M-Pesa pull pass failed."); }
        }
        while (await WaitNext(timer, stoppingToken));
    }

    private static async Task<bool> WaitNext(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
