using JobRunner.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JobRunner.Workers;

public sealed class SchedulerService : BackgroundService
{
    private readonly JobScheduler _scheduler;
    private readonly ILogger<SchedulerService> _logger;

    public SchedulerService(JobScheduler scheduler, ILogger<SchedulerService> logger)
    {
        _scheduler = scheduler;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Scheduler service started, waiting for backfill signals");

        try
        {
            await foreach (var _ in _scheduler.BackfillSignal.ReadAllAsync(stoppingToken))
            {
                _scheduler.Backfill();
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown
        }
    }
}
