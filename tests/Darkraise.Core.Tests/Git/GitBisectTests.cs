using System.Text.RegularExpressions;
using Darkraise.Git.Bisect;
using Darkraise.Git.Errors;
using Darkraise.Git.Layout;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed partial class GitBisectTests : IDisposable
{
    // Git 2.52 and earlier print "<sha> is the first bad commit"; later versions quote the term: "is the first 'bad' commit".
    [GeneratedRegex(@"\A(?<sha>[0-9a-f]{40}) is the first '?bad'? commit(\r?\n|\z)")]
    private static partial Regex FirstBad();

    private readonly GitTestEnvironment _environment = new();

    // c1 to c8 on main; c5 adds bug.txt, so every commit from c5 on is bad.
    private async Task<(string Repository, RepositoryLayout Layout, string[] Commits)> HistoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var commits = new string[8];
        for (var i = 1; i <= 8; i++)
        {
            if (i == 5)
            {
                await File.WriteAllTextAsync(Path.Combine(repository, "bug.txt"), "bug\n");
                await _environment.GitAsync(repository, "add", "bug.txt");
            }
            commits[i - 1] = await _environment.CommitFileAsync(repository, "n.txt", $"{i}\n", $"c{i}");
        }
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return (repository, open.Layout, commits);
    }

    [Fact]
    public async Task A_session_finds_the_first_bad_commit_and_reset_returns_to_the_branch()
    {
        var (repository, layout, commits) = await HistoryAsync();

        var start = await GitBisect.StartAsync(_environment.Runner, layout, commits[7], commits[0]);
        var during = OperationStateReader.Read(layout);
        GitOperationResult mark;
        var steps = 0;
        do
        {
            var bad = File.Exists(Path.Combine(repository, "bug.txt"));
            mark = await GitBisect.MarkAsync(_environment.Runner, layout, bad ? BisectMark.Bad : BisectMark.Good);
            Assert.True(mark.Success, mark.Run.StandardError);
            Assert.True(++steps < 10, "bisect did not converge");
        } while (!FirstBad().IsMatch(mark.Run.OutputText));
        var reset = await GitBisect.ResetAsync(_environment.Runner, layout);

        Assert.True(start.Success, start.Run.StandardError);
        Assert.Equal((OperationKind.Bisect, "main"), (during.Kind, during.HeadName));
        Assert.Equal(commits[4], FirstBad().Match(mark.Run.OutputText).Groups["sha"].Value);
        Assert.True(reset.Success, reset.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal("main", await _environment.GitAsync(repository, "branch", "--show-current"));
        Assert.Equal(commits[7], await _environment.GitAsync(repository, "rev-parse", "HEAD"));
    }

    [Fact]
    public async Task Marking_a_named_revision_narrows_the_range()
    {
        var (repository, layout, commits) = await HistoryAsync();
        await GitBisect.StartAsync(_environment.Runner, layout, commits[7], commits[0]);

        var good = await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Good, commits[3]);
        var bad = await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Bad, commits[5]);
        var last = File.Exists(Path.Combine(repository, "bug.txt"))
            ? await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Bad)
            : await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Good);

        Assert.True(good.Success, good.Run.StandardError);
        Assert.True(bad.Success, bad.Run.StandardError);
        Assert.Equal(commits[4], FirstBad().Match(last.Run.OutputText).Groups["sha"].Value);
        await GitBisect.ResetAsync(_environment.Runner, layout);
    }

    [Fact]
    public async Task Skipping_moves_to_another_commit()
    {
        var (repository, layout, commits) = await HistoryAsync();
        await GitBisect.StartAsync(_environment.Runner, layout, commits[7], commits[0]);
        var before = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var skip = await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Skip);

        Assert.True(skip.Success, skip.Run.StandardError);
        Assert.NotEqual(before, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
        Assert.Equal(OperationKind.Bisect, OperationStateReader.Read(layout).Kind);
        await GitBisect.ResetAsync(_environment.Runner, layout);
    }

    [Fact]
    public async Task Marking_without_a_session_fails()
    {
        var (_, layout, _) = await HistoryAsync();

        var result = await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Good);

        Assert.False(result.Success);
        Assert.Contains("git bisect start", result.Run.StandardError + result.Run.OutputText);
    }

    [Fact]
    public async Task A_revision_starting_with_a_dash_or_empty_is_refused()
    {
        var (_, layout, commits) = await HistoryAsync();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitBisect.StartAsync(_environment.Runner, layout, "--no-checkout", commits[0])
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Good, "--first-parent")
        );
        await Assert.ThrowsAsync<ArgumentException>(() => GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Good, ""));
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
    }

    public void Dispose() => _environment.Dispose();
}
