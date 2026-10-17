using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitProgressParserTests
{
    [Theory]
    [InlineData("Receiving objects:  45% (450/1000), 1.20 MiB | 2.00 MiB/s", "Receiving objects", 45)]
    [InlineData("remote: Counting objects: 100% (3/3), done.", "Counting objects", 100)]
    [InlineData("Resolving deltas: 100% (2/2), done.", "Resolving deltas", 100)]
    [InlineData("Writing objects:   7% (1/14)", "Writing objects", 7)]
    public void TryParse_reads_phase_and_percent(string line, string phase, int percent)
    {
        Assert.True(GitProgressParser.TryParse(line, out var progress));
        Assert.Equal(phase, progress.Phase);
        Assert.Equal(percent, progress.Percent);
        Assert.Equal(line, progress.Line);
    }

    [Theory]
    [InlineData("Cloning into 'repo'...")]
    [InlineData("fatal: repository not found")]
    [InlineData("")]
    [InlineData("Receiving objects: \u0664\u0665% (450/1000)")]
    public void TryParse_ignores_lines_without_a_percentage(string line)
    {
        Assert.False(GitProgressParser.TryParse(line, out var progress));
        Assert.Null(progress);
    }
}
