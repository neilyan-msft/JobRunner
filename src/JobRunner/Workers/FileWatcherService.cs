using JobRunner.Configuration;
using JobRunner.Models;
using JobRunner.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobRunner.Workers;

public sealed class FileWatcherService : BackgroundService
{
    private readonly JobScheduler _scheduler;
    private readonly JobRunnerOptions _options;
    private readonly ILogger<FileWatcherService> _logger;

    public FileWatcherService(
        JobScheduler scheduler,
        IOptions<JobRunnerOptions> options,
        ILogger<FileWatcherService> logger)
    {
        _scheduler = scheduler;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Directory.CreateDirectory(_options.JobPoolPath);
        Directory.CreateDirectory(_options.JobOutputPath);

        // Scan existing files on startup
        foreach (var file in Directory.GetFiles(_options.JobPoolPath, "*.sh"))
        {
            ProcessFile(file);
        }

        // Watch for new files
        using var watcher = new FileSystemWatcher(_options.JobPoolPath, "*.sh")
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime,
            EnableRaisingEvents = true
        };

        watcher.Created += (_, e) =>
        {
            // Small delay to let file finish writing
            Thread.Sleep(200);
            ProcessFile(e.FullPath);
        };

        watcher.Renamed += (_, e) =>
        {
            Thread.Sleep(200);
            ProcessFile(e.FullPath);
        };

        // Keep alive until shutdown
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Shutdown requested
        }
    }

    private void ProcessFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
                return;

            if (!JobFileParser.TryParse(filePath, out var descriptor))
            {
                _logger.LogWarning("Ignoring invalid job file: {FileName}", Path.GetFileName(filePath));
                return;
            }

            // Move file to output directory to prevent re-processing
            var outputDir = Path.Combine(_options.JobOutputPath, descriptor.Name);
            Directory.CreateDirectory(outputDir);
            var destPath = Path.Combine(outputDir, "script.sh");
            File.Move(filePath, destPath, overwrite: true);

            var movedDescriptor = new JobDescriptor(descriptor.Name, descriptor.Priority, destPath);
            _scheduler.SubmitJob(movedDescriptor);

            _logger.LogInformation("Picked up job '{Name}' ({Priority})", descriptor.Name, descriptor.Priority);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing file {FilePath}", filePath);
        }
    }
}
