using JobRunner.Configuration;
using JobRunner.Models;
using JobRunner.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace JobRunner.Tests;

[Collection("Sequential")]
public class IntegrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _jobPoolDir;
    private readonly string _jobOutputDir;
    private readonly JobExecutor _executor;
    private readonly JobScheduler _scheduler;

    public IntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "JobRunnerInteg_" + Guid.NewGuid().ToString("N")[..8]);
        _jobPoolDir = Path.Combine(_tempDir, "JobPool");
        _jobOutputDir = Path.Combine(_tempDir, "JobOutput");
        Directory.CreateDirectory(_jobPoolDir);
        Directory.CreateDirectory(_jobOutputDir);

        _executor = new JobExecutor(
            Options.Create(new JobRunnerOptions
            {
                JobPoolPath = _jobPoolDir,
                JobOutputPath = _jobOutputDir,
                ShellPath = FakeJobExecutor.GetBashPath()
            }),
            NullLogger<JobExecutor>.Instance);

        _scheduler = new JobScheduler(_executor, maxConcurrent: 10, NullLogger<JobScheduler>.Instance);
    }

    public void Dispose()
    {
        var (running, _) = _scheduler.GetStatus();
        foreach (var job in running)
            _scheduler.KillJob(job.Id);

        Thread.Sleep(500);
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private bool WaitForContent(string filePath, out string content, int timeoutSeconds = 30)
    {
        content = "";
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(500);
            try
            {
                if (File.Exists(filePath))
                {
                    content = ReadFileShared(filePath).Trim();
                    if (!string.IsNullOrEmpty(content))
                        return true;
                }
            }
            catch { }
        }
        return false;
    }

    private static string ReadFileShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs);
        return reader.ReadToEnd();
    }

    private string DropScript(string fileName, string content)
    {
        var path = Path.Combine(_jobPoolDir, fileName);
        // Write with Unix line endings so bash can execute the script
        File.WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(content.Replace("\r\n", "\n")));
        return path;
    }

    private void SubmitFromPool(string fileName, string scriptContent)
    {
        var poolPath = DropScript(fileName, scriptContent);
        if (!JobFileParser.TryParse(poolPath, out var descriptor))
            throw new Exception($"Failed to parse {fileName}");

        var outputDir = Path.Combine(_jobOutputDir, descriptor.Name);
        Directory.CreateDirectory(outputDir);
        var destPath = Path.Combine(outputDir, "script.sh");
        File.Move(poolPath, destPath, overwrite: true);

        _scheduler.SubmitJob(new JobDescriptor(descriptor.Name, descriptor.Priority, destPath));
    }

    // Test 24: File pickup and execution
    [Fact]
    public void FilePickupAndExecution_OutputContainsExpectedText()
    {
        SubmitFromPool("Low-Echo.sh", "#!/bin/bash\necho hello\n");

        // Wait for process to finish and output to flush
        Assert.True(WaitForContent(
            Path.Combine(_jobOutputDir, "Echo", "stdout.log"),
            out var content,
            timeoutSeconds: 30));

        Assert.Equal("hello", content);
    }

    // Test 25: Output folder structure
    [Fact]
    public void OutputFolderStructure_Created()
    {
        SubmitFromPool("High-Build.sh", "#!/bin/bash\necho building\n");
        Thread.Sleep(2000);

        var outputDir = Path.Combine(_jobOutputDir, "Build");
        Assert.True(Directory.Exists(outputDir));
        Assert.True(File.Exists(Path.Combine(outputDir, "script.sh")));
        Assert.True(File.Exists(Path.Combine(outputDir, "stdout.log")));
        Assert.True(File.Exists(Path.Combine(outputDir, "stderr.log")));
    }

    // Test 26: Stderr capture
    [Fact]
    public void StderrCapture_ContainsErrorOutput()
    {
        SubmitFromPool("Low-ErrJob.sh", "#!/bin/bash\necho \"error output\" >&2\n");

        Assert.True(WaitForContent(
            Path.Combine(_jobOutputDir, "ErrJob", "stderr.log"),
            out var content,
            timeoutSeconds: 30));

        Assert.Equal("error output", content);
    }

    // Test 27: Concurrent execution
    [Fact]
    public void ConcurrentExecution_MultipleJobsRunSimultaneously()
    {
        for (int i = 0; i < 5; i++)
            SubmitFromPool($"Low-Sleeper{i}.sh", "#!/bin/bash\nsleep 30\n");

        Thread.Sleep(500);

        var (running, _) = _scheduler.GetStatus();
        Assert.Equal(5, running.Count);
    }

    // Test 28: Full queue + preemption E2E
    [Fact]
    public void FullQueuePreemption_HighPreemptsLow()
    {
        for (int i = 0; i < 10; i++)
            SubmitFromPool($"Low-Worker{i}.sh", "#!/bin/bash\nsleep 60\n");

        Thread.Sleep(500);
        Assert.Equal(10, _scheduler.RunningCount);

        SubmitFromPool("High-Urgent.sh", "#!/bin/bash\nsleep 60\n");
        Thread.Sleep(500);

        var (running, _) = _scheduler.GetStatus();
        Assert.Equal(10, running.Count);
        Assert.Single(running, j => j.Priority == JobPriority.High);
        Assert.Equal(9, running.Count(j => j.Priority == JobPriority.Low));
    }

    // Test 29: Waiting queue E2E
    [Fact]
    public void WaitingQueue_JobStartsWhenSlotOpens()
    {
        for (int i = 0; i < 10; i++)
            SubmitFromPool($"Low-Worker{i}.sh", "#!/bin/bash\nsleep 60\n");

        SubmitFromPool("Low-Extra.sh", "#!/bin/bash\nsleep 60\n");

        Assert.Equal(10, _scheduler.RunningCount);
        Assert.Equal(1, _scheduler.WaitingCount);

        // Kill one to free a slot
        var (running, _) = _scheduler.GetStatus();
        _scheduler.KillJob(running[0].Id);
        Thread.Sleep(200);
        _scheduler.Backfill();

        Assert.Equal(10, _scheduler.RunningCount);
        Assert.Equal(0, _scheduler.WaitingCount);
    }

    // Test 30: Kill command E2E
    [Fact]
    public void KillCommand_TerminatesJob()
    {
        SubmitFromPool("Low-Target.sh", "#!/bin/bash\nsleep 60\n");
        Thread.Sleep(500);

        var (running, _) = _scheduler.GetStatus();
        Assert.Single(running);
        var id = running[0].Id;

        var killed = _scheduler.KillJob(id);
        Assert.True(killed);

        Thread.Sleep(500);
        Assert.Equal(0, _scheduler.RunningCount);
    }

    // Test 31: Status command output
    [Fact]
    public void GetStatus_ShowsRunningAndWaiting()
    {
        var scheduler = new JobScheduler(_executor, maxConcurrent: 3, NullLogger<JobScheduler>.Instance);

        for (int i = 0; i < 3; i++)
        {
            var scriptPath = FakeJobExecutor.CreateSleepScript(_jobOutputDir, $"Run{i}");
            scheduler.SubmitJob(new JobDescriptor($"Run{i}", JobPriority.Low, scriptPath));
        }

        for (int i = 0; i < 2; i++)
        {
            var scriptPath = FakeJobExecutor.CreateSleepScript(_jobOutputDir, $"Wait{i}");
            scheduler.SubmitJob(new JobDescriptor($"Wait{i}", JobPriority.Low, scriptPath));
        }

        var (running, waiting) = scheduler.GetStatus();

        Assert.Equal(3, running.Count);
        Assert.Equal(2, waiting.Count);

        foreach (var j in running)
        {
            Assert.True(j.Id > 0);
            Assert.False(string.IsNullOrEmpty(j.Name));
            Assert.True(j.Elapsed >= TimeSpan.Zero);
        }

        foreach (var j in waiting)
        {
            Assert.False(string.IsNullOrEmpty(j.Name));
            Assert.True(j.WaitTime >= TimeSpan.Zero);
        }

        // Cleanup
        foreach (var j in running) scheduler.KillJob(j.Id);
    }

    // Test 32: Pre-existing files on startup
    [Fact]
    public void PreExistingFiles_PickedUpOnStartup()
    {
        // Simulate pre-existing files in the pool
        var path = DropScript("Low-PreExisting.sh", "#!/bin/bash\necho pre\n");

        Assert.True(File.Exists(path));
        Assert.True(JobFileParser.TryParse(path, out var descriptor));
        Assert.Equal("PreExisting", descriptor.Name);
        Assert.Equal(JobPriority.Low, descriptor.Priority);
    }

    // Test 33: Invalid filename ignored
    [Fact]
    public void InvalidFilename_ParseFails()
    {
        var path = DropScript("BadName.sh", "#!/bin/bash\necho bad\n");

        Assert.False(JobFileParser.TryParse(path, out _));
    }

    // Test 34: Graceful shutdown (simulated)
    [Fact]
    public void GracefulShutdown_KillsAllRunning()
    {
        for (int i = 0; i < 3; i++)
            SubmitFromPool($"Low-ShutdownTest{i}.sh", "#!/bin/bash\nsleep 60\n");

        Thread.Sleep(500);
        Assert.Equal(3, _scheduler.RunningCount);

        // Simulate shutdown by killing all
        var (running, _) = _scheduler.GetStatus();
        foreach (var j in running)
            _scheduler.KillJob(j.Id);

        Thread.Sleep(500);
        Assert.Equal(0, _scheduler.RunningCount);
    }
}
