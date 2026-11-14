using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

// Each test stops a real operation on a conflict, aborts it, and checks the repository is back where it started.
public sealed class GitOperationControlTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    // A command expected to stop on a conflict exits non-zero, so it bypasses GitAsync's exit check.
    private async Task ExpectStopAsync(string repository, params string[] arguments)
    {
        var result = await _environment.Runner.RunAsync(new GitInvocation(repository, arguments) { IsRead = false });
        Assert.NotEqual(0, result.ExitCode);
    }

    // main: base - main 1 - main 2 (both rewrite f.txt); topic: base - topic 1 (rewrites f.txt) - topic 2.
    private async Task<(string Repository, Dictionary<string, string> Commits)> BuildDivergedAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var commits = new Dictionary<string, string>
        {
            ["base"] = await _environment.CommitFileAsync(repository, "f.txt", "base\n", "base"),
        };
        await _environment.GitAsync(repository, "branch", "topic");
        commits["main 1"] = await _environment.CommitFileAsync(repository, "f.txt", "main 1\n", "main 1");
        commits["main 2"] = await _environment.CommitFileAsync(repository, "f.txt", "main 2\n", "main 2");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        commits["topic 1"] = await _environment.CommitFileAsync(repository, "f.txt", "topic\n", "topic 1");
        commits["topic 2"] = await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic 2");
        return (repository, commits);
    }

    private async Task AbortsBackToAsync(string repository, OperationKind kind, string branch, string head)
    {
        var layout = await LayoutAsync(repository);
        Assert.Equal(kind, OperationStateReader.Read(layout).Kind);

        var result = await GitOperationControl.AbortAsync(_environment.Runner, layout, kind);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal(branch, await _environment.GitAsync(repository, "branch", "--show-current"));
        Assert.Equal(head, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
        Assert.Equal("", await _environment.GitAsync(repository, "status", "--porcelain"));
    }

    [Fact]
    public async Task A_conflicted_merge_is_aborted()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "merge", "topic");

        await AbortsBackToAsync(repository, OperationKind.Merge, "main", commits["main 2"]);
    }

    [Theory]
    [InlineData("--merge")]
    [InlineData("--apply")]
    public async Task A_stopped_rebase_is_aborted_with_either_backend(string backend)
    {
        var (repository, commits) = await BuildDivergedAsync();
        await ExpectStopAsync(repository, "rebase", backend, "main");

        await AbortsBackToAsync(repository, OperationKind.Rebase, "topic", commits["topic 2"]);
    }

    [Fact]
    public async Task A_stopped_cherry_pick_sequence_is_aborted()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "cherry-pick", commits["topic 1"], commits["topic 2"]);

        await AbortsBackToAsync(repository, OperationKind.CherryPick, "main", commits["main 2"]);
    }

    [Fact]
    public async Task A_conflicted_revert_is_aborted()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "revert", "--no-edit", commits["main 1"]);

        await AbortsBackToAsync(repository, OperationKind.Revert, "main", commits["main 2"]);
    }

    [Fact]
    public async Task A_bisect_session_is_reset_to_where_it_started()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "bisect", "start");
        await _environment.GitAsync(repository, "bisect", "bad");
        await _environment.GitAsync(repository, "bisect", "good", commits["base"]);

        await AbortsBackToAsync(repository, OperationKind.Bisect, "main", commits["main 2"]);
    }

    [Fact]
    public async Task Aborting_with_nothing_in_progress_fails_and_none_is_rejected()
    {
        var (repository, _) = await BuildDivergedAsync();
        var layout = await LayoutAsync(repository);

        var result = await GitOperationControl.AbortAsync(_environment.Runner, layout, OperationKind.Merge);

        Assert.Equal(GitErrorKind.Unknown, result.Error);
        Assert.Contains("There is no merge to abort", result.Run.StandardError);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            GitOperationControl.AbortAsync(_environment.Runner, layout, OperationKind.None)
        );
    }

    public void Dispose() => _environment.Dispose();
}
