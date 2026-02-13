namespace JobRunner.Configuration;

public sealed class JobRunnerOptions
{
    public const string SectionName = "JobRunner";

    public string JobPoolPath { get; set; } = "JobPool";
    public string JobOutputPath { get; set; } = "JobOutput";
    public int MaxConcurrentJobs { get; set; } = 10;
    public string ShellPath { get; set; } = "bash";
}
