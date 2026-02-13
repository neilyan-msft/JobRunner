using System.Diagnostics;
using JobRunner.Configuration;
using JobRunner.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace JobRunner.Tests;

/// <summary>
/// A JobExecutor that spawns real long-running processes (sleep) for testing scheduling logic.
/// </summary>
public sealed class FakeJobExecutor : JobExecutor
{
    private readonly string _outputBase;

    public FakeJobExecutor(string outputBase)
        : base(
            Options.Create(new JobRunnerOptions
            {
                JobOutputPath = outputBase,
                ShellPath = GetBashPath()
            }),
            NullLogger<JobExecutor>.Instance)
    {
        _outputBase = outputBase;
    }

    public static string GetBashPath()
    {
        // Try common bash locations on Windows
        if (OperatingSystem.IsWindows())
        {
            var gitBash = @"C:\Program Files\Git\bin\bash.exe";
            if (File.Exists(gitBash)) return gitBash;

            var gitBash86 = @"C:\Program Files (x86)\Git\bin\bash.exe";
            if (File.Exists(gitBash86)) return gitBash86;
        }
        return "bash";
    }

    /// <summary>
    /// Creates a minimal .sh script in a temp location that just sleeps.
    /// </summary>
    private static void WriteUnixScript(string path, string content)
    {
        File.WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(content.Replace("\r\n", "\n")));
    }

    public static string CreateSleepScript(string dir, string jobName, int sleepSeconds = 300)
    {
        var outputDir = Path.Combine(dir, jobName);
        Directory.CreateDirectory(outputDir);
        var scriptPath = Path.Combine(outputDir, "script.sh");
        WriteUnixScript(scriptPath, $"#!/bin/bash\nsleep {sleepSeconds}\n");
        return scriptPath;
    }

    public static string CreateEchoScript(string dir, string jobName, string message = "hello")
    {
        var outputDir = Path.Combine(dir, jobName);
        Directory.CreateDirectory(outputDir);
        var scriptPath = Path.Combine(outputDir, "script.sh");
        WriteUnixScript(scriptPath, $"#!/bin/bash\necho \"{message}\"\n");
        return scriptPath;
    }
}
