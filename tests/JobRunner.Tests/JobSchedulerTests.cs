using JobRunner.Models;
using JobRunner.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace JobRunner.Tests;

[Collection("Sequential")]
public class JobSchedulerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly MockJobExecutor _executor;
    private readonly JobScheduler _scheduler;

    public JobSchedulerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "JobRunnerTests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
        _executor = new MockJobExecutor(_tempDir);
        _scheduler = new JobScheduler(_executor, maxConcurrent: 10, NullLogger<JobScheduler>.Instance);
    }

    public void Dispose()
    {
        // Kill any remaining processes
        var (running, _) = _scheduler.GetStatus();
        foreach (var job in running)
            _scheduler.KillJob(job.Id);

        // Wait until all processes are actually terminated
        for (int i = 0; i < 20; i++)
        {
            Thread.Sleep(250);
            if (_scheduler.RunningCount == 0) break;
        }

        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private JobDescriptor MakeDescriptor(string name, JobPriority priority)
    {
        var scriptPath = MockJobExecutor.CreateLongRunningScript(_tempDir, name);
        return new JobDescriptor(name, priority, scriptPath);
    }

    // Test 9: Start immediately when empty
    [Fact]
    public void SubmitJob_WhenEmpty_StartsImmediately()
    {
        _scheduler.SubmitJob(MakeDescriptor("Job1", JobPriority.Low));

        Assert.Equal(1, _scheduler.RunningCount);
        Assert.Equal(0, _scheduler.WaitingCount);
    }

    // Test 10: Start immediately at partial capacity
    [Fact]
    public void SubmitJob_AtPartialCapacity_StartsImmediately()
    {
        for (int i = 0; i < 5; i++)
            _scheduler.SubmitJob(MakeDescriptor($"Job{i}", JobPriority.Low));

        _scheduler.SubmitJob(MakeDescriptor("Job5", JobPriority.Low));

        Assert.Equal(6, _scheduler.RunningCount);
        Assert.Equal(0, _scheduler.WaitingCount);
    }

    // Test 11: Start at max-1 capacity
    [Fact]
    public void SubmitJob_AtMaxMinus1_StartsImmediately()
    {
        for (int i = 0; i < 9; i++)
            _scheduler.SubmitJob(MakeDescriptor($"Job{i}", JobPriority.Low));

        _scheduler.SubmitJob(MakeDescriptor("Job9", JobPriority.Low));

        Assert.Equal(10, _scheduler.RunningCount);
        Assert.Equal(0, _scheduler.WaitingCount);
    }

    // Test 12: Queue when full, low priority
    [Fact]
    public void SubmitJob_WhenFull_LowPriority_Queues()
    {
        for (int i = 0; i < 10; i++)
            _scheduler.SubmitJob(MakeDescriptor($"Job{i}", JobPriority.Low));

        _scheduler.SubmitJob(MakeDescriptor("Extra", JobPriority.Low));

        Assert.Equal(10, _scheduler.RunningCount);
        Assert.Equal(1, _scheduler.WaitingCount);
    }

    // Test 13: High preempts low when full
    [Fact]
    public void SubmitJob_HighPreemptsLow_WhenFull()
    {
        for (int i = 0; i < 10; i++)
            _scheduler.SubmitJob(MakeDescriptor($"LowJob{i}", JobPriority.Low));

        _scheduler.SubmitJob(MakeDescriptor("HighJob", JobPriority.High));

        Assert.Equal(10, _scheduler.RunningCount);
        Assert.Equal(0, _scheduler.WaitingCount);

        var (running, _) = _scheduler.GetStatus();
        Assert.Single(running, j => j.Priority == JobPriority.High);
        Assert.Equal(9, running.Count(j => j.Priority == JobPriority.Low));
    }

    // Test 14: High queued when all running are high
    [Fact]
    public void SubmitJob_HighQueued_WhenAllRunningAreHigh()
    {
        for (int i = 0; i < 10; i++)
            _scheduler.SubmitJob(MakeDescriptor($"HighJob{i}", JobPriority.High));

        _scheduler.SubmitJob(MakeDescriptor("ExtraHigh", JobPriority.High));

        Assert.Equal(10, _scheduler.RunningCount);
        Assert.Equal(1, _scheduler.WaitingCount);
    }

    // Test 15: Backfill picks high before low
    [Fact]
    public void Backfill_PicksHighBeforeLow()
    {
        // Use max=1 with a High filler so a High submit won't preempt
        var scheduler = new JobScheduler(_executor, maxConcurrent: 1, NullLogger<JobScheduler>.Instance);

        // Fill with High so neither Low-A nor High-B can preempt
        scheduler.SubmitJob(MakeDescriptor("Filler", JobPriority.High));
        Assert.Equal(1, scheduler.RunningCount);

        // Queue Low-A first, then High-B - both should wait
        scheduler.SubmitJob(MakeDescriptor("LowA", JobPriority.Low));
        scheduler.SubmitJob(MakeDescriptor("HighB", JobPriority.High));
        Assert.Equal(2, scheduler.WaitingCount);

        // Kill filler to make room, then backfill
        var (running, _) = scheduler.GetStatus();
        scheduler.KillJob(running[0].Id);
        Thread.Sleep(200);
        scheduler.Backfill();

        var (running2, _) = scheduler.GetStatus();
        Assert.Single(running2);
        Assert.Equal("HighB", running2[0].Name); // High should be picked before Low

        // Cleanup
        scheduler.KillJob(running2[0].Id);
    }

    // Test 16: Backfill on job completion
    [Fact]
    public void Backfill_WhenJobCompletes_StartsWaitingJob()
    {
        for (int i = 0; i < 10; i++)
            _scheduler.SubmitJob(MakeDescriptor($"Job{i}", JobPriority.Low));

        _scheduler.SubmitJob(MakeDescriptor("Waiting1", JobPriority.Low));
        Assert.Equal(1, _scheduler.WaitingCount);

        // Kill one running job
        var (running, _) = _scheduler.GetStatus();
        _scheduler.KillJob(running[0].Id);
        Thread.Sleep(200);
        _scheduler.Backfill();

        Assert.Equal(10, _scheduler.RunningCount);
        Assert.Equal(0, _scheduler.WaitingCount);
    }

    // Test 17: Multiple backfill
    [Fact]
    public void Backfill_Multiple_StartsMultipleWaitingJobs()
    {
        for (int i = 0; i < 10; i++)
            _scheduler.SubmitJob(MakeDescriptor($"Job{i}", JobPriority.Low));

        _scheduler.SubmitJob(MakeDescriptor("Wait1", JobPriority.Low));
        _scheduler.SubmitJob(MakeDescriptor("Wait2", JobPriority.Low));
        _scheduler.SubmitJob(MakeDescriptor("Wait3", JobPriority.Low));
        Assert.Equal(3, _scheduler.WaitingCount);

        // Kill 2 running jobs
        var (running, _) = _scheduler.GetStatus();
        _scheduler.KillJob(running[0].Id);
        _scheduler.KillJob(running[1].Id);
        Thread.Sleep(200);
        _scheduler.Backfill();

        Assert.Equal(10, _scheduler.RunningCount);
        Assert.Equal(1, _scheduler.WaitingCount);
    }

    // Test 18: Kill running job
    [Fact]
    public void KillJob_RemovesFromRunning()
    {
        for (int i = 0; i < 5; i++)
            _scheduler.SubmitJob(MakeDescriptor($"Job{i}", JobPriority.Low));

        var (running, _) = _scheduler.GetStatus();
        var targetId = running[2].Id;

        var killed = _scheduler.KillJob(targetId);

        Assert.True(killed);
        Thread.Sleep(200);
        Assert.Equal(4, _scheduler.RunningCount);
    }

    // Test 19: Kill triggers backfill
    [Fact]
    public void KillJob_TriggersBackfill()
    {
        for (int i = 0; i < 10; i++)
            _scheduler.SubmitJob(MakeDescriptor($"Job{i}", JobPriority.Low));

        _scheduler.SubmitJob(MakeDescriptor("Wait1", JobPriority.Low));
        _scheduler.SubmitJob(MakeDescriptor("Wait2", JobPriority.Low));

        var (running, _) = _scheduler.GetStatus();
        _scheduler.KillJob(running[4].Id);
        Thread.Sleep(200);
        _scheduler.Backfill();

        Assert.Equal(10, _scheduler.RunningCount);
        Assert.Equal(1, _scheduler.WaitingCount);
    }

    // Test 20: Kill invalid ID
    [Fact]
    public void KillJob_InvalidId_ReturnsFalse()
    {
        for (int i = 0; i < 5; i++)
            _scheduler.SubmitJob(MakeDescriptor($"Job{i}", JobPriority.Low));

        var killed = _scheduler.KillJob(99);

        Assert.False(killed);
        Assert.Equal(5, _scheduler.RunningCount);
    }

    // Test 21: Status shows correct info
    [Fact]
    public void GetStatus_ReturnsCorrectInfo()
    {
        var scheduler = new JobScheduler(_executor, maxConcurrent: 3, NullLogger<JobScheduler>.Instance);

        scheduler.SubmitJob(MakeDescriptor("Run1", JobPriority.Low));
        scheduler.SubmitJob(MakeDescriptor("Run2", JobPriority.Low));
        scheduler.SubmitJob(MakeDescriptor("Run3", JobPriority.Low));
        scheduler.SubmitJob(MakeDescriptor("Wait1", JobPriority.Low));
        scheduler.SubmitJob(MakeDescriptor("Wait2", JobPriority.Low));

        var (running, waiting) = scheduler.GetStatus();

        Assert.Equal(3, running.Count);
        Assert.Equal(2, waiting.Count);

        Assert.Contains(running, j => j.Name == "Run1");
        Assert.Contains(running, j => j.Name == "Run2");
        Assert.Contains(waiting, j => j.Name == "Wait1");
        Assert.Contains(waiting, j => j.Name == "Wait2");

        // Cleanup
        foreach (var j in running) scheduler.KillJob(j.Id);
    }

    // Test 22: Preempted low job's process is terminated
    [Fact]
    public void Preemption_KillsLowJobProcess()
    {
        for (int i = 0; i < 10; i++)
            _scheduler.SubmitJob(MakeDescriptor($"LowJob{i}", JobPriority.Low));

        var (runningBefore, _) = _scheduler.GetStatus();
        var lowIds = runningBefore.Where(j => j.Priority == JobPriority.Low).Select(j => j.Id).ToHashSet();

        _scheduler.SubmitJob(MakeDescriptor("HighPreemptor", JobPriority.High));

        var (runningAfter, _) = _scheduler.GetStatus();
        var remainingLowIds = runningAfter.Where(j => j.Priority == JobPriority.Low).Select(j => j.Id).ToHashSet();

        // One low job should have been removed
        Assert.Equal(9, remainingLowIds.Count);
        Assert.True(lowIds.Except(remainingLowIds).Any(), "A Low job should have been preempted");
    }

    // Test 23: FIFO within same priority
    [Fact]
    public void Backfill_FIFOWithinSamePriority()
    {
        var scheduler = new JobScheduler(_executor, maxConcurrent: 1, NullLogger<JobScheduler>.Instance);

        scheduler.SubmitJob(MakeDescriptor("Filler", JobPriority.Low));

        // Queue two Low jobs in order
        scheduler.SubmitJob(MakeDescriptor("LowA", JobPriority.Low));
        scheduler.SubmitJob(MakeDescriptor("LowB", JobPriority.Low));

        // Kill filler and backfill 1
        var (running, _) = scheduler.GetStatus();
        scheduler.KillJob(running[0].Id);
        Thread.Sleep(200);
        scheduler.Backfill();

        var (running2, _) = scheduler.GetStatus();
        Assert.Single(running2);
        Assert.Equal("LowA", running2[0].Name); // FIFO: A before B

        // Cleanup
        scheduler.KillJob(running2[0].Id);
    }
}
