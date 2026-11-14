using Darkraise.Git.Branching;
using Darkraise.Git.Errors;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class GitRebaseResetTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private Task<string> SubjectsAsync(string repository, int count) =>
        _environment.GitAsync(repository, "log", $"-{count}", "--format=%s");

    [Fact]
    public async Task A_branch_is_rebased_onto_its_upstream()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "side", commits["base"]);
        await _environment.CommitFileAsync(repository, "s.txt", "s\n", "side 1");

        var result = await GitBranching.RebaseAsync(_environment.Runner, layout, new RebaseRequest("main"));

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("side 1\nmain 2\nmain 1", await SubjectsAsync(repository, 3));
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
    }

    [Fact]
    public async Task Onto_replays_only_the_commits_after_the_upstream()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);

        var result = await GitBranching.RebaseAsync(
            _environment.Runner,
            layout,
            new RebaseRequest(commits["topic 1"]) { Onto = "main" }
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("topic 2\nmain 2\nmain 1", await SubjectsAsync(repository, 3));
    }

    [Fact]
    public async Task A_conflict_leaves_a_rebase_in_progress()
    {
        var (_, layout, commits) = await BranchingFixture.DivergedAsync(_environment);

        var result = await GitBranching.RebaseAsync(_environment.Runner, layout, new RebaseRequest("main"));

        Assert.Equal(GitErrorKind.Conflict, result.Error);
        var state = OperationStateReader.Read(layout);
        Assert.Equal((OperationKind.Rebase, 1, 2), (state.Kind, state.Step, state.Total));
        Assert.Equal(commits["topic 1"], state.StoppedAt);
        Assert.Equal("topic", state.HeadName);
    }

    [Fact]
    public async Task Local_changes_are_refused_unless_auto_stashed_whatever_the_config_says()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "side", commits["base"]);
        await _environment.CommitFileAsync(repository, "s.txt", "s\n", "side 1");
        await File.WriteAllTextAsync(Path.Combine(repository, "s.txt"), "dirty\n");
        await _environment.GitAsync(repository, "config", "rebase.autoStash", "true");

        var refused = await GitBranching.RebaseAsync(_environment.Runner, layout, new RebaseRequest("main"));
        var stashed = await GitBranching.RebaseAsync(_environment.Runner, layout, new RebaseRequest("main") { AutoStash = true });

        Assert.Equal(GitErrorKind.Unknown, refused.Error);
        Assert.Contains("cannot rebase: You have unstaged changes", refused.Run.StandardError);
        Assert.True(stashed.Success, stashed.Run.StandardError);
        Assert.Equal("side 1\nmain 2\nmain 1", await SubjectsAsync(repository, 3));
        Assert.Equal("dirty\n", await File.ReadAllTextAsync(Path.Combine(repository, "s.txt")));
    }

    [Fact]
    public async Task An_unknown_upstream_is_refused()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        var result = await GitBranching.RebaseAsync(_environment.Runner, layout, new RebaseRequest("no-such-branch"));

        Assert.Equal(GitErrorKind.Unknown, result.Error);
        Assert.Contains("invalid upstream 'no-such-branch'", result.Run.StandardError);
    }

    [Theory]
    [InlineData(ResetMode.Soft, "M  f.txt")]
    [InlineData(ResetMode.Mixed, " M f.txt")]
    [InlineData(ResetMode.Hard, "")]
    public async Task Each_reset_mode_keeps_what_it_promises(ResetMode mode, string status)
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var result = await GitBranching.ResetAsync(_environment.Runner, layout, "HEAD~1", mode);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(commits["main 1"], await BranchingFixture.HeadAsync(_environment, repository));
        Assert.Equal(status, await BranchingFixture.StatusAsync(_environment, repository));
    }

    [Fact]
    public async Task A_target_that_is_also_a_file_name_is_read_as_a_revision()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "tag", "f.txt", commits["base"]);

        var result = await GitBranching.ResetAsync(_environment.Runner, layout, "f.txt", ResetMode.Hard);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(commits["base"], await BranchingFixture.HeadAsync(_environment, repository));
    }

    [Fact]
    public async Task An_unknown_target_and_a_soft_reset_inside_a_merge_are_refused()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await BranchingFixture.RawAsync(_environment, repository, "merge", "--no-edit", "topic");

        var unknown = await GitBranching.ResetAsync(_environment.Runner, layout, "no-such-commit", ResetMode.Hard);
        var soft = await GitBranching.ResetAsync(_environment.Runner, layout, "HEAD", ResetMode.Soft);

        Assert.Contains("Failed to resolve 'no-such-commit' as a valid revision", unknown.Run.StandardError);
        Assert.Contains("Cannot do a soft reset in the middle of a merge", soft.Run.StandardError);
        Assert.Equal(OperationKind.Merge, OperationStateReader.Read(layout).Kind);
    }

    public void Dispose() => _environment.Dispose();
}
