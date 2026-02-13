using System.Text.RegularExpressions;
using JobRunner.Models;

namespace JobRunner.Services;

public static partial class JobFileParser
{
    [GeneratedRegex(@"^(High|Low)-(.+)\.sh$", RegexOptions.IgnoreCase)]
    private static partial Regex FileNameRegex();

    public static bool TryParse(string filePath, out JobDescriptor descriptor)
    {
        descriptor = default!;
        var fileName = Path.GetFileName(filePath);
        var match = FileNameRegex().Match(fileName);

        if (!match.Success)
            return false;

        var priorityStr = match.Groups[1].Value;
        var name = match.Groups[2].Value;

        if (string.IsNullOrWhiteSpace(name))
            return false;

        if (!Enum.TryParse<JobPriority>(priorityStr, ignoreCase: true, out var priority))
            return false;

        descriptor = new JobDescriptor(name, priority, filePath);
        return true;
    }
}
