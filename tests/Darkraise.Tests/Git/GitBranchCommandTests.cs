using Darkraise.Git.Branching;
using Darkraise.Git.Errors;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitBranchCommandTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task A_branch_is_created_with_or_without_switching_to_it()
    {
        var (repository, layout, _, commits) = await BranchingFixture.WithRemoteAsync(_environment);

        var stay = await GitBranching.CreateBranchAsync(_environment.Runner, layout, "fix", commits["base"], checkout: false);
        var move = await GitBranching.CreateBranchAsync(_environment.Runner, layout, "feature", "origin/main", checkout: true);

        Assert.True(stay.Success, stay.Run.StandardError);
        Assert.True(move.Success, move.Run.StandardError);
        Assert.Equal(commits["base"], await _environment.GitAsync(repository, "rev-parse", "refs/heads/fix"));
        Assert.Equal("feature", await BranchingFixture.BranchAsync(_environment, repository));
        Assert.Equal(commits["main 2"], await BranchingFixture.HeadAsync(_environment, repository));
        // Branching off a remote branch does not make it the new branch's upstream.
        var upstream = await BranchingFixture.RawAsync(_environment, repository, "config", "branch.feature.merge");
        Assert.Equal(1, upstream.ExitCode);
    }

    [Fact]
    public async Task Creating_refuses_an_existing_or_invalid_name_and_an_unknown_start()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        var existing = await GitBranching.CreateBranchAsync(_environment.Runner, layout, "main", "topic", checkout: false);
        var invalid = await GitBranching.CreateBranchAsync(_environment.Runner, layout, "bad name", "topic", checkout: false);
        var unknown = await GitBranching.CreateBranchAsync(_environment.Runner, layout, "x", "no-such-start", checkout: true);

        Assert.Contains("a branch named 'main' already exists", existing.Run.StandardError);
        Assert.Contains("'bad name' is not a valid branch name", invalid.Run.StandardError);
        Assert.Contains("invalid reference: no-such-start", unknown.Run.StandardError);
        Assert.All(new[] { existing, invalid, unknown }, result => Assert.Equal(GitErrorKind.Unknown, result.Error));
    }

    [Fact]
    public async Task The_current_branch_is_renamed()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        var renamed = await GitBranching.RenameBranchAsync(_environment.Runner, layout, "topic", "renamed");
        var taken = await GitBranching.RenameBranchAsync(_environment.Runner, layout, "renamed", "main");
        var missing = await GitBranching.RenameBranchAsync(_environment.Runner, layout, "no-such-branch", "other");

        Assert.True(renamed.Success, renamed.Run.StandardError);
        Assert.Equal("renamed", await BranchingFixture.BranchAsync(_environment, repository));
        Assert.Contains("a branch named 'main' already exists", taken.Run.StandardError);
        Assert.Contains("no branch named 'no-such-branch'", missing.Run.StandardError);
    }

    [Fact]
    public async Task Deleting_returns_the_tip_so_the_branch_can_be_restored()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "branch", "merged", commits["main 1"]);

        var (result, tip) = await GitBranching.DeleteBranchAsync(_environment.Runner, layout, "merged", force: false);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(commits["main 1"], tip);
        Assert.Equal(
            1,
            (
                await BranchingFixture.RawAsync(_environment, repository, "rev-parse", "-q", "--verify", "refs/heads/merged")
            ).ExitCode
        );
        await _environment.GitAsync(repository, "branch", "merged", tip!);
        Assert.Equal(commits["main 1"], await _environment.GitAsync(repository, "rev-parse", "refs/heads/merged"));
    }

    [Fact]
    public async Task An_unmerged_branch_needs_force()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var (refused, refusedTip) = await GitBranching.DeleteBranchAsync(_environment.Runner, layout, "topic", force: false);
        var (forced, forcedTip) = await GitBranching.DeleteBranchAsync(_environment.Runner, layout, "topic", force: true);

        Assert.Equal(GitErrorKind.Unknown, refused.Error);
        Assert.Contains("the branch 'topic' is not fully merged", refused.Run.StandardError);
        Assert.Null(refusedTip);
        Assert.True(forced.Success, forced.Run.StandardError);
        Assert.Equal(commits["topic 2"], forcedTip);
    }

    [Fact]
    public async Task The_checked_out_branch_and_a_missing_branch_are_not_deleted()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        var (current, currentTip) = await GitBranching.DeleteBranchAsync(_environment.Runner, layout, "topic", force: true);
        var (missing, missingTip) = await GitBranching.DeleteBranchAsync(
            _environment.Runner,
            layout,
            "no-such-branch",
            force: true
        );

        Assert.Contains("cannot delete branch 'topic' used by worktree at", current.Run.StandardError);
        Assert.Contains("branch 'no-such-branch' not found", missing.Run.StandardError);
        Assert.Null(currentTip);
        Assert.Null(missingTip);
    }

    [Fact]
    public async Task A_remote_branch_is_deleted_with_its_tracking_ref()
    {
        var (repository, layout, remote, _) = await BranchingFixture.WithRemoteAsync(_environment);

        var result = await GitBranching.DeleteRemoteBranchAsync(_environment.Runner, layout, "origin", "topic");

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("refs/heads/main", await _environment.GitAsync(remote, "for-each-ref", "--format=%(refname)", "refs/heads"));
        Assert.Equal(
            1,
            (
                await BranchingFixture.RawAsync(
                    _environment,
                    repository,
                    "rev-parse",
                    "-q",
                    "--verify",
                    "refs/remotes/origin/topic"
                )
            ).ExitCode
        );
    }

    [Fact]
    public async Task A_remote_that_forbids_deletion_refuses()
    {
        var (_, layout, remote, _) = await BranchingFixture.WithRemoteAsync(_environment);
        await _environment.GitAsync(remote, "config", "receive.denyDeletes", "true");

        var result = await GitBranching.DeleteRemoteBranchAsync(_environment.Runner, layout, "origin", "topic");

        Assert.Equal(GitErrorKind.Unknown, result.Error);
        Assert.Contains("[remote rejected] topic (deletion prohibited)", result.Run.StandardError);
    }

    [Fact]
    public async Task The_upstream_is_set_and_removed()
    {
        var (repository, layout, _, _) = await BranchingFixture.WithRemoteAsync(_environment);

        var set = await GitBranching.SetUpstreamAsync(_environment.Runner, layout, "topic", "origin/topic");
        var merge = await _environment.GitAsync(repository, "config", "branch.topic.merge");
        var remote = await _environment.GitAsync(repository, "config", "branch.topic.remote");
        var unset = await GitBranching.SetUpstreamAsync(_environment.Runner, layout, "topic", null);
        var again = await GitBranching.SetUpstreamAsync(_environment.Runner, layout, "topic", null);
        var missing = await GitBranching.SetUpstreamAsync(_environment.Runner, layout, "topic", "origin/no-such-branch");

        Assert.True(set.Success, set.Run.StandardError);
        Assert.Equal(("refs/heads/topic", "origin"), (merge, remote));
        Assert.True(unset.Success, unset.Run.StandardError);
        Assert.Equal(1, (await BranchingFixture.RawAsync(_environment, repository, "config", "branch.topic.merge")).ExitCode);
        Assert.Contains("branch 'topic' has no upstream information", again.Run.StandardError);
        Assert.Contains("the requested upstream branch 'origin/no-such-branch' does not exist", missing.Run.StandardError);
    }

    [Fact]
    public async Task A_sha256_repository_reports_the_full_tip_of_a_deleted_branch()
    {
        var repository = await _environment.InitRepositoryAsync("sha256", "--object-format=sha256");
        var head = await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        await _environment.GitAsync(repository, "branch", "topic");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);

        var (deleted, tip) = await GitBranching.DeleteBranchAsync(_environment.Runner, open.Layout, "topic", force: false);

        Assert.True(deleted.Success, deleted.Run.StandardError);
        Assert.Equal(64, head.Length);
        Assert.Equal(head, tip);
    }

    public void Dispose() => _environment.Dispose();

    [Theory]
    [InlineData(
        "Deleted branch merged (was 0123456789abcdef0123456789abcdef01234567).\n",
        "0123456789abcdef0123456789abcdef01234567"
    )]
    [InlineData(
        "Deleted branch a/b (was 0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef).\n",
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"
    )]
    [InlineData(
        "Deleted branch merged (was 0123456789abcdef0123456789abcdef01234567).\r\n",
        "0123456789abcdef0123456789abcdef01234567"
    )]
    [InlineData("Deleted branch merged (was 0123456).\n", null)]
    [InlineData("", null)]
    public void The_deleted_tip_is_read_from_gits_report(string output, string? expected) =>
        Assert.Equal(expected, GitBranching.DeletedTip(output));
}
