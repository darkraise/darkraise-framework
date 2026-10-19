using Darkraise.Git.Branching;
using Darkraise.Git.Errors;

namespace Darkraise.Tests.Git;

public sealed class GitCheckoutTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task A_branch_is_checked_out()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);

        var result = await GitBranching.CheckoutAsync(_environment.Runner, layout, new CheckoutRequest("main"));

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("main", await BranchingFixture.BranchAsync(_environment, repository));
        Assert.Equal(commits["main 2"], await BranchingFixture.HeadAsync(_environment, repository));
    }

    [Fact]
    public async Task A_commit_is_checked_out_detached()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);

        var result = await GitBranching.CheckoutAsync(
            _environment.Runner,
            layout,
            new CheckoutRequest(commits["main 1"]) { Detach = true }
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("", await BranchingFixture.BranchAsync(_environment, repository));
        Assert.Equal(commits["main 1"], await BranchingFixture.HeadAsync(_environment, repository));
    }

    [Fact]
    public async Task A_new_branch_tracks_its_start_only_when_asked()
    {
        var (repository, layout, _, commits) = await BranchingFixture.WithRemoteAsync(_environment);

        var tracking = await GitBranching.CheckoutAsync(
            _environment.Runner,
            layout,
            new CheckoutRequest("origin/main") { NewBranch = "local-main", Track = true }
        );
        var plain = await GitBranching.CheckoutAsync(
            _environment.Runner,
            layout,
            new CheckoutRequest("origin/main") { NewBranch = "feature" }
        );

        Assert.True(tracking.Success, tracking.Run.StandardError);
        Assert.True(plain.Success, plain.Run.StandardError);
        Assert.Equal("feature", await BranchingFixture.BranchAsync(_environment, repository));
        Assert.Equal(commits["main 2"], await BranchingFixture.HeadAsync(_environment, repository));
        Assert.Equal("refs/heads/main", await _environment.GitAsync(repository, "config", "branch.local-main.merge"));
        var feature = await BranchingFixture.RawAsync(_environment, repository, "config", "branch.feature.merge");
        Assert.Equal(1, feature.ExitCode);
    }

    [Fact]
    public async Task Force_discards_the_changes_that_block_the_switch()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await File.WriteAllTextAsync(Path.Combine(repository, "f.txt"), "dirty\n");

        var refused = await GitBranching.CheckoutAsync(_environment.Runner, layout, new CheckoutRequest("main"));
        var forced = await GitBranching.CheckoutAsync(_environment.Runner, layout, new CheckoutRequest("main") { Force = true });

        Assert.Equal(GitErrorKind.Unknown, refused.Error);
        Assert.Contains("Your local changes to the following files would be overwritten by checkout", refused.Run.StandardError);
        Assert.True(forced.Success, forced.Run.StandardError);
        Assert.Equal(commits["main 2"], await BranchingFixture.HeadAsync(_environment, repository));
        Assert.Equal("", await BranchingFixture.StatusAsync(_environment, repository));
    }

    [Fact]
    public async Task A_commit_needs_detach()
    {
        var (_, layout, commits) = await BranchingFixture.DivergedAsync(_environment);

        var result = await GitBranching.CheckoutAsync(_environment.Runner, layout, new CheckoutRequest(commits["main 1"]));

        Assert.Equal(GitErrorKind.Unknown, result.Error);
        Assert.Contains("a branch is expected, got commit", result.Run.StandardError);
    }

    [Fact]
    public async Task A_branch_checked_out_in_another_worktree_is_refused()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "worktree", "add", "-q", Path.Combine(_environment.Root, "linked"), "main");

        var result = await GitBranching.CheckoutAsync(_environment.Runner, layout, new CheckoutRequest("main"));

        Assert.Equal(GitErrorKind.Unknown, result.Error);
        Assert.Contains("is already used by worktree at", result.Run.StandardError);
    }

    [Fact]
    public async Task An_existing_new_branch_name_and_a_missing_target_are_refused()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        var existing = await GitBranching.CheckoutAsync(
            _environment.Runner,
            layout,
            new CheckoutRequest("topic") { NewBranch = "main" }
        );
        var missing = await GitBranching.CheckoutAsync(_environment.Runner, layout, new CheckoutRequest("no-such-branch"));
        var dashed = await GitBranching.CheckoutAsync(_environment.Runner, layout, new CheckoutRequest("-x"));

        Assert.Contains("a branch named 'main' already exists", existing.Run.StandardError);
        Assert.Contains("invalid reference: no-such-branch", missing.Run.StandardError);
        Assert.Contains("invalid reference: -x", dashed.Run.StandardError);
        Assert.All(new[] { existing, missing, dashed }, result => Assert.Equal(GitErrorKind.Unknown, result.Error));
    }

    [Fact]
    public async Task A_remote_branch_name_is_not_guessed_into_a_local_branch()
    {
        var (repository, layout, _, _) = await BranchingFixture.WithRemoteAsync(_environment);
        await _environment.GitAsync(repository, "push", "-q", "origin", "topic:remote-only");
        await _environment.GitAsync(repository, "fetch", "-q", "origin");

        var result = await GitBranching.CheckoutAsync(_environment.Runner, layout, new CheckoutRequest("remote-only"));

        Assert.Equal(GitErrorKind.Unknown, result.Error);
        Assert.Contains("invalid reference: remote-only", result.Run.StandardError);
        Assert.Equal("topic", await BranchingFixture.BranchAsync(_environment, repository));
    }

    [Fact]
    public async Task Contradictory_requests_are_rejected_before_git_runs()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitBranching.CheckoutAsync(
                _environment.Runner,
                layout,
                new CheckoutRequest("main") { Detach = true, NewBranch = "x" }
            )
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitBranching.CheckoutAsync(_environment.Runner, layout, new CheckoutRequest("main") { Track = true })
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitBranching.CheckoutAsync(_environment.Runner, layout, new CheckoutRequest(""))
        );
    }

    public void Dispose() => _environment.Dispose();
}
