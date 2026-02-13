using System.Diagnostics;
using JobRunner.Configuration;
using JobRunner.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace JobRunner.Tests;

/// <summary>
/// A JobExecutor that creates lightweight processes (ping -n 999 localhost on Windows)
/// instead of bash, to avoid Git Bash resource exhaustion in test suites.
/// </summary>
public sealed class MockJobExecutor : JobExecutor
{
    public MockJobExecutor(string outputBase)
        : base(
            Options.Create(new JobRunnerOptions
            {
                JobOutputPath = outputBase,
                ShellPath = GetLightweightCommand()
            }),
            NullLogger<JobExecutor>.Instance)
    {
    }

    private static string GetLightweightCommand() =>
        OperatingSystem.IsWindows() ? "cmd.exe" : "sleep";

    /// <summary>
    /// Creates a script that will run as a long-running lightweight process.
    /// On Windows we use cmd /c ping which doesn't require bash.
    /// </summary>
    public static string CreateLongRunningScript(string dir, string jobName)
    {
        var outputDir = Path.Combine(dir, jobName);
        Directory.CreateDirectory(outputDir);
        var scriptPath = Path.Combine(outputDir, "script.sh");
        // Content doesn't matter - we override StartJob
        File.WriteAllText(scriptPath, "placeholder");
        return scriptPath;
    }

    public override (Process Process, string OutputDir, Task OutputComplete) StartJob(string jobName, string scriptPath)
    {
        var outputDir = Path.GetDirectoryName(scriptPath)!;
        Directory.CreateDirectory(outputDir);

        var stdoutPath = Path.Combine(outputDir, "stdout.log");
        var stderrPath = Path.Combine(outputDir, "stderr.log");
        File.WriteAllText(stdoutPath, "");
        File.WriteAllText(stderrPath, "");

        ProcessStartInfo psi;
        if (OperatingSystem.IsWindows())
        {
            psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 999 127.0.0.1 > nul",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
        }
        else
        {
            psi = new ProcessStartInfo
            {
                FileName = "sleep",
                Arguments = "999",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
        }

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.Start();

        // Drain stdout/stderr to prevent blocking but don't write to files
        var drainStdout = Task.Run(async () => { try { while (await process.StandardOutput.ReadLineAsync() is not null) { } } catch { } });
        var drainStderr = Task.Run(async () => { try { while (await process.StandardError.ReadLineAsync() is not null) { } } catch { } });

        return (process, outputDir, Task.WhenAll(drainStdout, drainStderr));
    }
}
