namespace CristoreServicesManagement.Worker;

public sealed class Worker(ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        logger.LogInformation("Worker started independently. Financial and external dispatch jobs are disabled.");
        try
        {
            do { logger.LogInformation("Worker heartbeat {Utc}", DateTimeOffset.UtcNow); }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
