using System.Diagnostics;
using JobRunner.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobRunner.Services;

public class JobExecutor
{
    private readonly JobRunnerOptions _options;
    private readonly ILogger<JobExecutor> _logger;

    public JobExecutor(IOptions<JobRunnerOptions> options, ILogger<JobExecutor> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public virtual (Process Process, string OutputDir, Task OutputComplete) StartJob(string jobName, string scriptPath)
    {
        var outputDir = Path.GetFullPath(Path.Combine(_options.JobOutputPath, jobName));
        Directory.CreateDirectory(outputDir);

        var destScript = Path.Combine(outputDir, "script.sh");
        if (scriptPath != destScript)
            File.Move(scriptPath, destScript, overwrite: true);

        var stdoutPath = Path.Combine(outputDir, "stdout.log");
        var stderrPath = Path.Combine(outputDir, "stderr.log");

        var psi = new ProcessStartInfo
        {
            FileName = _options.ShellPath,
            Arguments = $"\"{destScript.Replace('\\', '/')}\"",
            WorkingDirectory = outputDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.Start();

        var stdoutTask = CaptureOutputAsync(process.StandardOutput, stdoutPath);
        var stderrTask = CaptureOutputAsync(process.StandardError, stderrPath);
        var outputComplete = Task.WhenAll(stdoutTask, stderrTask);

        _logger.LogInformation("Started process {Pid} for job '{Name}'", process.Id, jobName);

        return (process, outputDir, outputComplete);
    }

    private static async Task CaptureOutputAsync(StreamReader reader, string filePath)
    {
        try
        {
            await using var writer = new StreamWriter(filePath, append: false);
            while (await reader.ReadLineAsync() is { } line)
            {
                await writer.WriteLineAsync(line);
                await writer.FlushAsync();
            }
        }
        catch (ObjectDisposedException)
        {
            // Process was killed; ignore.
        }
    }
}
