using Darkraise.Git.Branching;
using Darkraise.Git.Errors;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

// Each test stops a real operation on f.txt, resolves it (or not), and continues, skips or aborts it.
public sealed class GitSequencerTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task ResolveAsync(string repository)
    {
        await File.WriteAllTextAsync(Path.Combine(repository, "f.txt"), "resolved\n");
        await _environment.GitAsync(repository, "add", "f.txt");
    }

    private Task<string> SubjectsAsync(string repository, int count) =>
        _environment.GitAsync(repository, "log", $"-{count}", "--format=%s");

    [Fact]
    public async Task A_resolved_merge_continues_into_a_merge_commit()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await BranchingFixture.RawAsync(_environment, repository, "merge", "--no-edit", "topic");

        var unresolved = await GitBranching.ContinueAsync(_environment.Runner, layout, OperationKind.Merge);
        await ResolveAsync(repository);
        var resolved = await GitBranching.ContinueAsync(_environment.Runner, layout, OperationKind.Merge);

        Assert.Equal(GitErrorKind.Conflict, unresolved.Error);
        Assert.True(resolved.Success, resolved.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal(
            $"{commits["main 2"]} {commits["topic 2"]}",
            await _environment.GitAsync(repository, "log", "-1", "--format=%P")
        );
        Assert.Equal("Merge branch 'topic'", await SubjectsAsync(repository, 1));
    }

    [Fact]
    public async Task A_resolved_rebase_continues_to_the_end()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        await BranchingFixture.RawAsync(_environment, repository, "rebase", "main");

        var unresolved = await GitBranching.ContinueAsync(_environment.Runner, layout, OperationKind.Rebase);
        await ResolveAsync(repository);
        var resolved = await GitBranching.ContinueAsync(_environment.Runner, layout, OperationKind.Rebase);

        Assert.Equal(GitErrorKind.Conflict, unresolved.Error);
        Assert.True(resolved.Success, resolved.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal("topic", await BranchingFixture.BranchAsync(_environment, repository));
        Assert.Equal("topic 2\ntopic 1\nmain 2", await SubjectsAsync(repository, 3));
    }

    [Fact]
    public async Task A_rebase_step_is_skipped()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        await BranchingFixture.RawAsync(_environment, repository, "rebase", "main");

        var result = await GitBranching.SkipAsync(_environment.Runner, layout, OperationKind.Rebase);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal("topic 2\nmain 2\nmain 1", await SubjectsAsync(repository, 3));
    }

    [Fact]
    public async Task A_cherry_pick_sequence_continues_after_a_resolved_step()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await BranchingFixture.RawAsync(_environment, repository, "cherry-pick", commits["topic 1"], commits["topic 2"]);

        await ResolveAsync(repository);
        var result = await GitBranching.ContinueAsync(_environment.Runner, layout, OperationKind.CherryPick);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal("topic 2\ntopic 1\nmain 2", await SubjectsAsync(repository, 3));
    }

    [Fact]
    public async Task A_cherry_pick_step_is_skipped_and_the_rest_applied()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await BranchingFixture.RawAsync(_environment, repository, "cherry-pick", commits["topic 1"], commits["topic 2"]);

        var result = await GitBranching.SkipAsync(_environment.Runner, layout, OperationKind.CherryPick);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal("topic 2\nmain 2", await SubjectsAsync(repository, 2));
    }

    [Fact]
    public async Task A_resolved_revert_continues()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await BranchingFixture.RawAsync(_environment, repository, "revert", "--no-edit", commits["main 1"]);

        await ResolveAsync(repository);
        var result = await GitBranching.ContinueAsync(_environment.Runner, layout, OperationKind.Revert);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal("Revert \"main 1\"", await SubjectsAsync(repository, 1));
    }

    [Fact]
    public async Task A_revert_step_is_skipped()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await BranchingFixture.RawAsync(_environment, repository, "revert", "--no-edit", commits["main 1"]);

        var result = await GitBranching.SkipAsync(_environment.Runner, layout, OperationKind.Revert);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal(commits["main 2"], await BranchingFixture.HeadAsync(_environment, repository));
    }

    [Fact]
    public async Task Abort_restores_the_branch_through_the_operation_control()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await BranchingFixture.RawAsync(_environment, repository, "merge", "--no-edit", "topic");

        var result = await GitBranching.AbortAsync(_environment.Runner, layout, OperationKind.Merge);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(new[] { "merge", "--abort" }, result.Run.Arguments.TakeLast(2));
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal(commits["main 2"], await BranchingFixture.HeadAsync(_environment, repository));
        Assert.Equal("", await BranchingFixture.StatusAsync(_environment, repository));
    }

    [Fact]
    public async Task Continuing_with_nothing_in_progress_is_gits_failure()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        var merge = await GitBranching.ContinueAsync(_environment.Runner, layout, OperationKind.Merge);
        var rebase = await GitBranching.ContinueAsync(_environment.Runner, layout, OperationKind.Rebase);

        Assert.Contains("There is no merge in progress", merge.Run.StandardError);
        Assert.Contains("no rebase in progress", rebase.Run.StandardError);
        Assert.All(new[] { merge, rebase }, result => Assert.Equal(GitErrorKind.Unknown, result.Error));
    }

    [Theory]
    [InlineData(OperationKind.None)]
    [InlineData(OperationKind.Bisect)]
    public async Task Kinds_without_a_continue_are_rejected(OperationKind kind)
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            GitBranching.ContinueAsync(_environment.Runner, layout, kind)
        );
    }

    [Theory]
    [InlineData(OperationKind.None)]
    [InlineData(OperationKind.Merge)]
    [InlineData(OperationKind.Bisect)]
    public async Task Kinds_without_steps_to_skip_are_rejected(OperationKind kind)
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => GitBranching.SkipAsync(_environment.Runner, layout, kind));
    }

    public void Dispose() => _environment.Dispose();
}
