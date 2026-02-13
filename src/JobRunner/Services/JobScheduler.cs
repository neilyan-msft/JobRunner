using System.Threading.Channels;
using JobRunner.Configuration;
using JobRunner.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobRunner.Services;

public sealed class JobScheduler
{
    private readonly object _lock = new();
    private readonly Dictionary<int, RunningJob> _runningJobs = new();
    private readonly PriorityQueue<WaitingJob, (JobPriority Priority, long Sequence)> _waitingQueue = new();
    private readonly JobExecutor _executor;
    private readonly ILogger<JobScheduler> _logger;
    private readonly int _maxConcurrent;
    private int _nextJobId;
    private long _nextSequence;

    private readonly Channel<byte> _backfillSignal = Channel.CreateBounded<byte>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public ChannelReader<byte> BackfillSignal => _backfillSignal.Reader;

    public JobScheduler(JobExecutor executor, IOptions<JobRunnerOptions> options, ILogger<JobScheduler> logger)
    {
        _executor = executor;
        _logger = logger;
        _maxConcurrent = options.Value.MaxConcurrentJobs;
    }

    // For testing: constructor that accepts maxConcurrent directly
    internal JobScheduler(JobExecutor executor, int maxConcurrent, ILogger<JobScheduler> logger)
    {
        _executor = executor;
        _logger = logger;
        _maxConcurrent = maxConcurrent;
    }

    public void SubmitJob(JobDescriptor descriptor)
    {
        lock (_lock)
        {
            if (_runningJobs.Count < _maxConcurrent)
            {
                StartJobLocked(descriptor);
                return;
            }

            // Preemption: High priority can preempt a Low priority running job
            if (descriptor.Priority == JobPriority.High)
            {
                var lowJob = _runningJobs.Values
                    .Where(j => j.Priority == JobPriority.Low)
                    .OrderBy(_ => Random.Shared.Next())
                    .FirstOrDefault();

                if (lowJob is not null)
                {
                    _logger.LogWarning(
                        "Preempting Low-priority job #{Id} '{Name}' for High-priority job '{NewName}'",
                        lowJob.Id, lowJob.Name, descriptor.Name);

                    KillJobLocked(lowJob);
                    StartJobLocked(descriptor);
                    return;
                }
            }

            // Queue the job
            var seq = _nextSequence++;
            var waiting = new WaitingJob
            {
                Name = descriptor.Name,
                Priority = descriptor.Priority,
                ScriptPath = descriptor.SourceFilePath,
                SequenceNumber = seq,
                EnqueuedAt = DateTimeOffset.UtcNow
            };
            _waitingQueue.Enqueue(waiting, (waiting.Priority, seq));
            _logger.LogInformation("Queued job '{Name}' (priority={Priority}, position in queue)", descriptor.Name, descriptor.Priority);
        }
    }

    public void Backfill()
    {
        lock (_lock)
        {
            while (_runningJobs.Count < _maxConcurrent && _waitingQueue.Count > 0)
            {
                var waiting = _waitingQueue.Dequeue();
                var descriptor = new JobDescriptor(waiting.Name, waiting.Priority, waiting.ScriptPath);
                StartJobLocked(descriptor);
            }
        }
    }

    public bool KillJob(int jobId)
    {
        lock (_lock)
        {
            if (!_runningJobs.TryGetValue(jobId, out var job))
                return false;

            KillJobLocked(job);
            SignalBackfill();
            return true;
        }
    }

    public (IReadOnlyList<RunningJobInfo> Running, IReadOnlyList<WaitingJobInfo> Waiting) GetStatus()
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow;

            var running = _runningJobs.Values
                .OrderBy(j => j.Id)
                .Select(j => new RunningJobInfo(j.Id, j.Name, j.Priority, now - j.StartedAt))
                .ToList();

            var waiting = new List<WaitingJobInfo>();
            // PriorityQueue doesn't expose ordered enumeration, so we snapshot unordered
            foreach (var (element, priority) in _waitingQueue.UnorderedItems)
            {
                waiting.Add(new WaitingJobInfo(element.Name, element.Priority, now - element.EnqueuedAt));
            }
            waiting.Sort((a, b) =>
            {
                var cmp = a.Priority.CompareTo(b.Priority);
                return cmp != 0 ? cmp : b.WaitTime.CompareTo(a.WaitTime); // longest wait first within same priority
            });

            return (running, waiting);
        }
    }

    // Expose counts for testing
    internal int RunningCount { get { lock (_lock) return _runningJobs.Count; } }
    internal int WaitingCount { get { lock (_lock) return _waitingQueue.Count; } }

    private void StartJobLocked(JobDescriptor descriptor)
    {
        var id = ++_nextJobId;
        var (process, outputDir, outputComplete) = _executor.StartJob(descriptor.Name, descriptor.SourceFilePath);
        var cts = new CancellationTokenSource();

        var runningJob = new RunningJob
        {
            Id = id,
            Name = descriptor.Name,
            Priority = descriptor.Priority,
            Process = process,
            Cts = cts,
            StartedAt = DateTimeOffset.UtcNow,
            OutputDir = outputDir,
            OutputComplete = outputComplete
        };

        _runningJobs[id] = runningJob;

        // Monitor for process exit
        _ = MonitorProcessAsync(runningJob);

        _logger.LogInformation("Job #{Id} '{Name}' ({Priority}) started (pid={Pid})",
            id, descriptor.Name, descriptor.Priority, process.Id);
    }

    private async Task MonitorProcessAsync(RunningJob job)
    {
        try
        {
            await job.Process.WaitForExitAsync(job.Cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Job was killed/preempted
        }
        finally
        {
            lock (_lock)
            {
                _runningJobs.Remove(job.Id);
            }

            // Wait for output capture to complete before disposing
            try { await job.OutputComplete.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }

            var exitCode = -1;
            try { exitCode = job.Process.ExitCode; } catch { }
            _logger.LogInformation("Job #{Id} '{Name}' exited with code {ExitCode}", job.Id, job.Name, exitCode);

            job.Process.Dispose();
            job.Cts.Dispose();

            SignalBackfill();
        }
    }

    private void KillJobLocked(RunningJob job)
    {
        _runningJobs.Remove(job.Id);

        try
        {
            job.Cts.Cancel();
            job.Process.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error killing job #{Id}", job.Id);
        }

        _logger.LogInformation("Killed job #{Id} '{Name}'", job.Id, job.Name);
    }

    private void SignalBackfill()
    {
        _backfillSignal.Writer.TryWrite(0);
    }
}

public readonly record struct RunningJobInfo(int Id, string Name, JobPriority Priority, TimeSpan Elapsed);
public readonly record struct WaitingJobInfo(string Name, JobPriority Priority, TimeSpan WaitTime);
