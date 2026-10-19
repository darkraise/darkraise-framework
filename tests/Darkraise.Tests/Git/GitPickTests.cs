using Darkraise.Git.Branching;
using Darkraise.Git.Errors;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class GitPickTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private Task<string> SubjectsAsync(string repository, int count) =>
        _environment.GitAsync(repository, "log", $"-{count}", "--format=%s");

    [Fact]
    public async Task Commits_are_picked_in_the_order_given()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "picks", commits["base"]);
        await _environment.CommitFileAsync(repository, "u.txt", "u\n", "unrelated");
        await _environment.CommitFileAsync(repository, "v.txt", "v\n", "second unrelated");
        var second = await BranchingFixture.HeadAsync(_environment, repository);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var result = await GitBranching.CherryPickAsync(
            _environment.Runner,
            layout,
            [second, commits["topic 2"]],
            noCommit: false
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("topic 2\nsecond unrelated\nmain 2", await SubjectsAsync(repository, 3));
    }

    [Fact]
    public async Task A_range_is_picked_oldest_first()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "picks", commits["base"]);

        var result = await GitBranching.CherryPickAsync(
            _environment.Runner,
            layout,
            [$"{commits["base"]}..topic"],
            noCommit: false
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("topic 2\ntopic 1\nbase", await SubjectsAsync(repository, 3));
    }

    [Fact]
    public async Task No_commit_stages_the_picks_and_leaves_nothing_in_progress()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "picks", commits["base"]);

        var result = await GitBranching.CherryPickAsync(
            _environment.Runner,
            layout,
            [commits["topic 1"], commits["topic 2"]],
            noCommit: true
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(commits["base"], await BranchingFixture.HeadAsync(_environment, repository));
        Assert.Equal("M  f.txt\nA  t.txt", await BranchingFixture.StatusAsync(_environment, repository));
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
    }

    [Fact]
    public async Task A_conflict_leaves_the_sequence_in_progress()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var result = await GitBranching.CherryPickAsync(
            _environment.Runner,
            layout,
            [commits["topic 2"], commits["topic 1"]],
            noCommit: false
        );

        Assert.Equal(GitErrorKind.Conflict, result.Error);
        Assert.Equal("topic 2\nmain 2", await SubjectsAsync(repository, 2));
        var state = OperationStateReader.Read(layout);
        Assert.Equal((OperationKind.CherryPick, commits["topic 1"]), (state.Kind, state.StoppedAt));
    }

    [Fact]
    public async Task A_conflict_without_committing_still_reports_the_cherry_pick()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var result = await GitBranching.CherryPickAsync(
            _environment.Runner,
            layout,
            [commits["topic 1"], commits["topic 2"]],
            noCommit: true
        );

        Assert.Equal(GitErrorKind.Conflict, result.Error);
        Assert.Equal(OperationKind.CherryPick, OperationStateReader.Read(layout).Kind);
        Assert.Contains("UU f.txt", await BranchingFixture.StatusAsync(_environment, repository));
    }

    [Fact]
    public async Task A_pick_that_changes_nothing_stops_as_nothing_to_commit()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "cherry-pick", commits["topic 2"]);

        var result = await GitBranching.CherryPickAsync(_environment.Runner, layout, [commits["topic 2"]], noCommit: false);

        Assert.Equal(GitErrorKind.NothingToCommit, result.Error);
        Assert.Contains("The previous cherry-pick is now empty", result.Run.StandardError);
        Assert.Equal(OperationKind.CherryPick, OperationStateReader.Read(layout).Kind);
    }

    [Fact]
    public async Task A_merge_commit_and_blocking_local_changes_are_refused()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "--no-edit", "-X", "theirs", "topic");
        var merge = await BranchingFixture.HeadAsync(_environment, repository);
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        await File.WriteAllTextAsync(Path.Combine(repository, "f.txt"), "dirty\n");

        var mergeCommit = await GitBranching.CherryPickAsync(_environment.Runner, layout, [merge], noCommit: false);
        var blocked = await GitBranching.CherryPickAsync(_environment.Runner, layout, ["topic~1"], noCommit: false);

        Assert.Contains("is a merge but no -m option was given", mergeCommit.Run.StandardError);
        Assert.Contains("Your local changes to the following files would be overwritten by merge", blocked.Run.StandardError);
        Assert.All(new[] { mergeCommit, blocked }, result => Assert.Equal(GitErrorKind.Unknown, result.Error));
    }

    [Fact]
    public async Task Commits_are_reverted_in_the_order_given()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var result = await GitBranching.RevertAsync(
            _environment.Runner,
            layout,
            [commits["main 2"], commits["main 1"]],
            noCommit: false
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("Revert \"main 1\"\nRevert \"main 2\"\nmain 2", await SubjectsAsync(repository, 3));
        Assert.Equal("base\n", await File.ReadAllTextAsync(Path.Combine(repository, "f.txt")));
    }

    [Fact]
    public async Task A_revert_conflict_and_a_revert_without_commit_report_the_revert()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var conflict = await GitBranching.RevertAsync(_environment.Runner, layout, [commits["main 1"]], noCommit: false);
        var conflictState = OperationStateReader.Read(layout);
        await _environment.GitAsync(repository, "revert", "--abort");
        var staged = await GitBranching.RevertAsync(
            _environment.Runner,
            layout,
            [commits["main 2"], commits["main 1"]],
            noCommit: true
        );

        Assert.Equal(GitErrorKind.Conflict, conflict.Error);
        Assert.Equal((OperationKind.Revert, commits["main 1"]), (conflictState.Kind, conflictState.StoppedAt));
        Assert.True(staged.Success, staged.Run.StandardError);
        Assert.Equal(commits["main 2"], await BranchingFixture.HeadAsync(_environment, repository));
        Assert.Equal("M  f.txt", await BranchingFixture.StatusAsync(_environment, repository));
        Assert.Equal(OperationKind.Revert, OperationStateReader.Read(layout).Kind);
    }

    [Fact]
    public async Task An_empty_list_is_rejected_before_git_runs()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        await Assert.ThrowsAsync<ArgumentException>(() => GitBranching.CherryPickAsync(_environment.Runner, layout, [], false));
        await Assert.ThrowsAsync<ArgumentException>(() => GitBranching.RevertAsync(_environment.Runner, layout, [""], false));
    }

    public void Dispose() => _environment.Dispose();
}
