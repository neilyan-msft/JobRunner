using JobRunner.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JobRunner.Workers;

public sealed class ConsoleInputService : BackgroundService
{
    private readonly JobScheduler _scheduler;
    private readonly ILogger<ConsoleInputService> _logger;

    public ConsoleInputService(JobScheduler scheduler, ILogger<ConsoleInputService> logger)
    {
        _scheduler = scheduler;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Console input ready. Commands: Status, Kill <id>");

        await Task.Yield(); // Don't block startup

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var line = await Task.Run(() => Console.ReadLine(), stoppingToken);
                if (line is null)
                    break;

                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed))
                    continue;

                if (trimmed.Equals("Status", StringComparison.OrdinalIgnoreCase))
                {
                    PrintStatus();
                }
                else if (trimmed.StartsWith("Kill ", StringComparison.OrdinalIgnoreCase))
                {
                    HandleKill(trimmed[5..].Trim());
                }
                else
                {
                    Console.WriteLine("Unknown command. Available: Status, Kill <id>");
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void PrintStatus()
    {
        var (running, waiting) = _scheduler.GetStatus();

        Console.WriteLine();
        Console.WriteLine("=== Running Jobs ===");
        if (running.Count == 0)
        {
            Console.WriteLine("  (none)");
        }
        else
        {
            Console.WriteLine("  {0,-6} {1,-25} {2,-8} {3}", "ID", "Name", "Priority", "Elapsed");
            Console.WriteLine("  {0,-6} {1,-25} {2,-8} {3}", "------", "-------------------------", "--------", "-----------");
            foreach (var job in running)
            {
                Console.WriteLine("  {0,-6} {1,-25} {2,-8} {3:hh\\:mm\\:ss}",
                    job.Id, job.Name, job.Priority, job.Elapsed);
            }
        }

        Console.WriteLine();
        Console.WriteLine("=== Waiting Jobs ===");
        if (waiting.Count == 0)
        {
            Console.WriteLine("  (none)");
        }
        else
        {
            Console.WriteLine("  {0,-25} {1,-8} {2}", "Name", "Priority", "Wait Time");
            Console.WriteLine("  {0,-25} {1,-8} {2}", "-------------------------", "--------", "-----------");
            foreach (var job in waiting)
            {
                Console.WriteLine("  {0,-25} {1,-8} {2:hh\\:mm\\:ss}",
                    job.Name, job.Priority, job.WaitTime);
            }
        }

        Console.WriteLine();
    }

    private void HandleKill(string idStr)
    {
        if (!int.TryParse(idStr, out var id))
        {
            Console.WriteLine("Invalid job ID. Usage: Kill <id>");
            return;
        }

        if (_scheduler.KillJob(id))
        {
            Console.WriteLine($"Job #{id} has been terminated.");
        }
        else
        {
            Console.WriteLine($"No running job with ID #{id} found.");
        }
    }
}
