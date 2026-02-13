namespace JobRunner.Models;

public sealed class WaitingJob
{
    public required string Name { get; init; }
    public required JobPriority Priority { get; init; }
    public required string ScriptPath { get; init; }
    public required long SequenceNumber { get; init; }
    public required DateTimeOffset EnqueuedAt { get; init; }
}
