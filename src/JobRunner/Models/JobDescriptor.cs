namespace JobRunner.Models;

public sealed record JobDescriptor(string Name, JobPriority Priority, string SourceFilePath);
