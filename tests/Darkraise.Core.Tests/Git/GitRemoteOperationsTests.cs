using System.Collections.Concurrent;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Remotes;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class GitRemoteOperationsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // Records on the reporting thread; Progress<T> would post to a synchronization context instead.
    private sealed class Recorder : IProgress<GitProgress>
    {
        public ConcurrentQueue<GitProgress> Reports { get; } = new();

        public void Report(GitProgress value) => Reports.Enqueue(value);
    }

    private string Remote => Path.Combine(_environment.Root, "remote.git");

    private string Seed => Path.Combine(_environment.Root, "seed");

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    // remote.git holds main (one commit); seed and local are clones of it.
    private async Task<(string Local, RepositoryLayout Layout)> CloneAsync()
    {
        await _environment.InitRepositoryAsync("remote.git", "--bare");
        var seed = await _environment.InitRepositoryAsync("seed");
        await _environment.CommitFileAsync(seed, "a.txt", "1\n2\n3\n", "base");
        await _environment.GitAsync(seed, "remote", "add", "origin", Remote);
        await _environment.GitAsync(seed, "push", "-q", "-u", "origin", "main");
        var local = Path.Combine(_environment.Root, "local");
        await _environment.GitAsync(_environment.Root, "clone", "-q", Remote, local);
        return (local, await LayoutAsync(local));
    }

    private async Task PushFromSeedAsync(string path, string content, string message)
    {
        await _environment.CommitFileAsync(Seed, path, content, message);
        await _environment.GitAsync(Seed, "push", "-q", "origin", "main");
    }

    private Task<string> RevParseAsync(string repository, string revision) =>
        _environment.GitAsync(repository, "rev-parse", revision);

    [Fact]
    public async Task Fetching_updates_remote_branches_and_reports_progress()
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("b.txt", "b\n", "theirs");
        var progress = new Recorder();

        var result = await GitRemoteOperations.FetchAsync(
            _environment.Runner,
            layout,
            new FetchRequest { Remote = "origin" },
            progress
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(await RevParseAsync(Seed, "HEAD"), await RevParseAsync(local, "origin/main"));
        Assert.NotEmpty(progress.Reports);
        Assert.Contains(progress.Reports, report => report.Percent == 100);
    }

    [Fact]
    public async Task Fetching_can_prune_take_tags_and_visit_every_remote()
    {
        var (local, layout) = await CloneAsync();
        await _environment.GitAsync(Seed, "push", "-q", "origin", "main:refs/heads/doomed");
        var setup = await GitRemoteOperations.FetchAsync(_environment.Runner, layout, new FetchRequest { Remote = "origin" });
        Assert.True(setup.Success, setup.Run.StandardError);
        Assert.Contains("refs/remotes/origin/doomed", await _environment.GitAsync(local, "for-each-ref", "--format=%(refname)"));
        await _environment.GitAsync(Seed, "push", "-q", "origin", "--delete", "doomed");
        await _environment.GitAsync(Seed, "tag", "-a", "v1", "-m", "release");
        await _environment.GitAsync(Seed, "push", "-q", "origin", "v1");
        var second = await _environment.InitRepositoryAsync("second.git", "--bare");
        await _environment.GitAsync(Seed, "push", "-q", second, "main:refs/heads/elsewhere");
        await _environment.GitAsync(local, "remote", "add", "second", second);
        await _environment.GitAsync(local, "tag", "local-only");
        await _environment.GitAsync(local, "config", "fetch.pruneTags", "true");

        var result = await GitRemoteOperations.FetchAsync(
            _environment.Runner,
            layout,
            new FetchRequest
            {
                All = true,
                Prune = true,
                Tags = true,
            }
        );

        Assert.True(result.Success, result.Run.StandardError);
        var refs = await _environment.GitAsync(local, "for-each-ref", "--format=%(refname)");
        Assert.DoesNotContain("refs/remotes/origin/doomed", refs);
        Assert.Contains("refs/tags/v1", refs);
        Assert.Contains("refs/remotes/second/elsewhere", refs);
        Assert.Contains("refs/tags/local-only", refs);
    }

    [Fact]
    public async Task Pulling_fast_forwards_by_default_and_refuses_diverged_history()
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("b.txt", "b\n", "theirs");

        var forward = await GitRemoteOperations.PullAsync(_environment.Runner, layout, new PullRequest("origin", "main"));
        await PushFromSeedAsync("c.txt", "c\n", "theirs again");
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");
        var mine = await RevParseAsync(local, "HEAD");
        var diverged = await GitRemoteOperations.PullAsync(_environment.Runner, layout, new PullRequest("origin", "main"));

        Assert.True(forward.Success, forward.Run.StandardError);
        Assert.Contains("--ff-only", forward.Run.Arguments);
        Assert.Equal(GitErrorKind.NonFastForward, diverged.Error);
        Assert.Equal(mine, await RevParseAsync(local, "HEAD"));
    }

    [Fact]
    public async Task Pulling_with_rebase_replays_local_commits_on_top()
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("b.txt", "b\n", "theirs");
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");

        var result = await GitRemoteOperations.PullAsync(
            _environment.Runner,
            layout,
            new PullRequest("origin", "main") { Mode = PullMode.Rebase }
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("mine\ntheirs\nbase", await _environment.GitAsync(local, "log", "--format=%s"));
    }

    [Fact]
    public async Task Pulling_with_merge_creates_a_merge_commit()
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("b.txt", "b\n", "theirs");
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");

        var result = await GitRemoteOperations.PullAsync(
            _environment.Runner,
            layout,
            new PullRequest("origin", "main") { Mode = PullMode.Merge }
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(2, (await _environment.GitAsync(local, "show", "-s", "--format=%P", "HEAD")).Split(' ').Length);
    }

    [Theory]
    [InlineData(PullMode.Merge, OperationKind.Merge)]
    [InlineData(PullMode.Rebase, OperationKind.Rebase)]
    public async Task A_conflicting_pull_leaves_an_operation_in_progress(PullMode mode, OperationKind expected)
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("a.txt", "1\ntheirs\n3\n", "theirs");
        await _environment.CommitFileAsync(local, "a.txt", "1\nmine\n3\n", "mine");

        var result = await GitRemoteOperations.PullAsync(
            _environment.Runner,
            layout,
            new PullRequest("origin", "main") { Mode = mode }
        );

        Assert.Equal(GitErrorKind.Conflict, result.Error);
        Assert.Equal(expected, OperationStateReader.Read(layout).Kind);
    }

    [Fact]
    public async Task Autostash_keeps_local_edits_across_a_pull()
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("a.txt", "1\n2\n3\n4\n", "theirs");
        await File.WriteAllTextAsync(Path.Combine(local, "a.txt"), "1\n2\n3\nlocal\n");

        var refused = await GitRemoteOperations.PullAsync(_environment.Runner, layout, new PullRequest("origin", "main"));
        await File.WriteAllTextAsync(Path.Combine(local, "a.txt"), "local\n1\n2\n3\n");
        var stashed = await GitRemoteOperations.PullAsync(
            _environment.Runner,
            layout,
            new PullRequest("origin", "main") { AutoStash = true }
        );

        Assert.False(refused.Success);
        Assert.Contains("would be overwritten", refused.Run.StandardError);
        Assert.True(stashed.Success, stashed.Run.StandardError);
        Assert.Equal("local\n1\n2\n3\n4\n", await File.ReadAllTextAsync(Path.Combine(local, "a.txt")));
        Assert.Equal("", await _environment.GitAsync(local, "stash", "list"));
    }

    [Fact]
    public async Task Pushing_a_new_branch_sets_its_upstream_and_reports_progress()
    {
        var (local, layout) = await CloneAsync();
        await _environment.GitAsync(local, "checkout", "-q", "-b", "feature");
        await _environment.CommitFileAsync(local, "f.txt", "f\n", "feature");
        var progress = new Recorder();

        var result = await GitRemoteOperations.PushAsync(
            _environment.Runner,
            layout,
            new PushRequest("origin", "feature") { RemoteBranch = "team/feature", SetUpstream = true },
            progress
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(await RevParseAsync(local, "feature"), await RevParseAsync(Remote, "team/feature"));
        Assert.Equal("origin", await _environment.GitAsync(local, "config", "branch.feature.remote"));
        Assert.Equal("refs/heads/team/feature", await _environment.GitAsync(local, "config", "branch.feature.merge"));
        Assert.Contains(progress.Reports, report => report.Phase == "Writing objects");
    }

    [Fact]
    public async Task A_lease_lets_a_rewrite_of_your_own_work_through()
    {
        var (local, layout) = await CloneAsync();
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");
        var setup = await GitRemoteOperations.PushAsync(_environment.Runner, layout, new PushRequest("origin", "main"));
        Assert.True(setup.Success, setup.Run.StandardError);
        await _environment.GitAsync(local, "commit", "-q", "--amend", "-m", "mine, reworded");

        var plain = await GitRemoteOperations.PushAsync(_environment.Runner, layout, new PushRequest("origin", "main"));
        var leased = await GitRemoteOperations.PushAsync(
            _environment.Runner,
            layout,
            new PushRequest("origin", "main") { ForceWithLease = true }
        );

        Assert.Equal(GitErrorKind.NonFastForward, plain.Error);
        Assert.True(leased.Success, leased.Run.StandardError);
        Assert.Contains("--force-if-includes", leased.Run.Arguments);
        Assert.Equal(await RevParseAsync(local, "HEAD"), await RevParseAsync(Remote, "main"));
    }

    // The host's periodic fetch keeps origin/main current, which alone would satisfy a bare lease.
    [Fact]
    public async Task A_lease_refuses_remote_work_that_was_fetched_but_never_integrated()
    {
        var (local, layout) = await CloneAsync();
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");
        var setup = await GitRemoteOperations.PushAsync(_environment.Runner, layout, new PushRequest("origin", "main"));
        Assert.True(setup.Success, setup.Run.StandardError);
        await _environment.GitAsync(Seed, "pull", "-q", "--ff-only", "origin", "main");
        await PushFromSeedAsync("theirs.txt", "theirs\n", "theirs");
        await _environment.GitAsync(local, "commit", "-q", "--amend", "-m", "mine, reworded");
        var theirs = await RevParseAsync(Remote, "main");

        var stale = await GitRemoteOperations.PushAsync(
            _environment.Runner,
            layout,
            new PushRequest("origin", "main") { ForceWithLease = true }
        );
        var fetch = await GitRemoteOperations.FetchAsync(_environment.Runner, layout, new FetchRequest { Remote = "origin" });
        Assert.True(fetch.Success, fetch.Run.StandardError);
        var fetched = await GitRemoteOperations.PushAsync(
            _environment.Runner,
            layout,
            new PushRequest("origin", "main") { ForceWithLease = true }
        );

        Assert.Equal(GitErrorKind.NonFastForward, stale.Error);
        Assert.Contains("(stale info)", stale.Run.StandardError);
        Assert.Equal(GitErrorKind.NonFastForward, fetched.Error);
        Assert.Contains("(remote ref updated since checkout)", fetched.Run.StandardError);
        Assert.Equal(theirs, await RevParseAsync(Remote, "main"));
    }

    [Fact]
    public async Task Pushing_with_tags_sends_them_along()
    {
        var (local, layout) = await CloneAsync();
        await _environment.GitAsync(local, "tag", "v2");

        var result = await GitRemoteOperations.PushAsync(
            _environment.Runner,
            layout,
            new PushRequest("origin", "main") { Tags = true }
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(await RevParseAsync(local, "v2"), await RevParseAsync(Remote, "v2"));
    }

    [Theory]
    [InlineData("refs/heads/main", null)]
    [InlineData("main:main", null)]
    [InlineData("main", "refs/heads/main")]
    [InlineData("main", "main:other")]
    public async Task Pushing_refuses_anything_but_short_branch_names(string localBranch, string? remoteBranch)
    {
        var (_, layout) = await CloneAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitRemoteOperations.PushAsync(
                _environment.Runner,
                layout,
                new PushRequest("origin", localBranch) { RemoteBranch = remoteBranch }
            )
        );
    }

    [Fact]
    public async Task An_unreachable_remote_is_a_network_failure()
    {
        var (local, layout) = await CloneAsync();
        await _environment.GitAsync(local, "remote", "add", "offline", "http://127.0.0.1:1/x.git");

        var result = await GitRemoteOperations.FetchAsync(_environment.Runner, layout, new FetchRequest { Remote = "offline" });

        Assert.Equal(GitErrorKind.NetworkFailure, result.Error);
    }

    public void Dispose() => _environment.Dispose();
}
