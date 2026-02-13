using JobRunner.Models;
using JobRunner.Services;

namespace JobRunner.Tests;

public class JobFileParserTests
{
    [Fact]
    public void ValidHighPriority_ParsesCorrectly()
    {
        var result = JobFileParser.TryParse("High-BuildApp.sh", out var descriptor);

        Assert.True(result);
        Assert.Equal("BuildApp", descriptor.Name);
        Assert.Equal(JobPriority.High, descriptor.Priority);
    }

    [Fact]
    public void ValidLowPriority_ParsesCorrectly()
    {
        var result = JobFileParser.TryParse("Low-CleanUp.sh", out var descriptor);

        Assert.True(result);
        Assert.Equal("CleanUp", descriptor.Name);
        Assert.Equal(JobPriority.Low, descriptor.Priority);
    }

    [Fact]
    public void CaseInsensitivePriority_ParsesCorrectly()
    {
        var result = JobFileParser.TryParse("high-Deploy.sh", out var descriptor);

        Assert.True(result);
        Assert.Equal("Deploy", descriptor.Name);
        Assert.Equal(JobPriority.High, descriptor.Priority);
    }

    [Fact]
    public void JobNameWithHyphens_ParsesCorrectly()
    {
        var result = JobFileParser.TryParse("High-my-long-job-name.sh", out var descriptor);

        Assert.True(result);
        Assert.Equal("my-long-job-name", descriptor.Name);
        Assert.Equal(JobPriority.High, descriptor.Priority);
    }

    [Fact]
    public void InvalidNoPriority_ReturnsFalse()
    {
        var result = JobFileParser.TryParse("BuildApp.sh", out _);

        Assert.False(result);
    }

    [Fact]
    public void InvalidWrongPriority_ReturnsFalse()
    {
        var result = JobFileParser.TryParse("Medium-BuildApp.sh", out _);

        Assert.False(result);
    }

    [Fact]
    public void InvalidNotSh_ReturnsFalse()
    {
        var result = JobFileParser.TryParse("High-BuildApp.txt", out _);

        Assert.False(result);
    }

    [Fact]
    public void InvalidEmptyName_ReturnsFalse()
    {
        var result = JobFileParser.TryParse("High-.sh", out _);

        Assert.False(result);
    }

    [Fact]
    public void FullPathInput_ParsesCorrectly()
    {
        var result = JobFileParser.TryParse(@"C:\some\path\Low-TestJob.sh", out var descriptor);

        Assert.True(result);
        Assert.Equal("TestJob", descriptor.Name);
        Assert.Equal(JobPriority.Low, descriptor.Priority);
    }
}
