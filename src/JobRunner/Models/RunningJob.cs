using System.Diagnostics;

namespace JobRunner.Models;

public sealed class RunningJob
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required JobPriority Priority { get; init; }
    public required Process Process { get; init; }
    public required CancellationTokenSource Cts { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public required string OutputDir { get; init; }
    public required Task OutputComplete { get; init; }
}
