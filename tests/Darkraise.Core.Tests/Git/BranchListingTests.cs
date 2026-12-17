using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;

namespace Darkraise.Tests.Git;

public sealed class BranchListingTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static void AssertSamePath(string expected, string? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(Path.GetFullPath(expected), Path.GetFullPath(actual), ignoreCase: true);
    }

    // origin has main and doomed; the clone tracks both, is one ahead and one behind on main, and doomed is
    // deleted upstream. feature is checked out in a linked worktree.
    private async Task<(string Clone, string Worktree)> BuildCloneAsync()
    {
        var origin = await _environment.InitRepositoryAsync("origin");
        await _environment.CommitFileAsync(origin, "o.txt", "o", "origin");
        await _environment.GitAsync(origin, "branch", "doomed");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", origin, clone);
        await _environment.GitAsync(clone, "branch", "-q", "--track", "doomed", "origin/doomed");
        await _environment.CommitFileAsync(origin, "o.txt", "o2", "origin moved on");
        await _environment.GitAsync(origin, "branch", "-q", "-D", "doomed");
        await _environment.GitAsync(clone, "fetch", "-q", "--prune");
        await _environment.CommitFileAsync(clone, "c.txt", "c", "local work");
        await _environment.GitAsync(clone, "branch", "feature");
        // Built from the work tree git resolved, as the worktree paths git reports are: the temporary folder can be an
        // 8.3 short name on Windows or reached through a symlink (/var -> /private/var) on macOS.
        var resolved = (await LayoutAsync(clone)).WorkTree!;
        var worktree = Path.Combine(Path.GetDirectoryName(resolved)!, "wt feature");
        await _environment.GitAsync(clone, "worktree", "add", "-q", worktree, "feature");
        return (resolved, worktree);
    }

    [Fact]
    public async Task Local_and_remote_branches_carry_upstream_tracking_and_worktrees()
    {
        var (clone, worktree) = await BuildCloneAsync();
        var layout = await LayoutAsync(clone);

        var branches = await GitListing.BranchesAsync(_environment.Runner, layout);

        Assert.Equal(new[] { "doomed", "feature", "main", "origin/main" }, branches.Select(branch => branch.Name));
        var main = branches[2];
        Assert.Equal(("refs/heads/main", false, true), (main.FullName, main.IsRemote, main.IsHead));
        Assert.Equal(await _environment.GitAsync(clone, "rev-parse", "main"), main.Sha);
        Assert.Equal(("origin/main", 1, 1, false), (main.Upstream, main.Ahead, main.Behind, main.UpstreamGone));
        AssertSamePath(clone, main.WorktreePath);
        var doomed = branches[0];
        Assert.Equal(("origin/doomed", true, false), (doomed.Upstream, doomed.UpstreamGone, doomed.IsHead));
        var feature = branches[1];
        Assert.Null(feature.Upstream);
        AssertSamePath(worktree, feature.WorktreePath);
        var remote = branches[3];
        Assert.Equal(("refs/remotes/origin/main", true, (string?)null), (remote.FullName, remote.IsRemote, remote.WorktreePath));
    }

    [Fact]
    public async Task A_detached_head_marks_no_branch_and_an_empty_repository_has_none()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var empty = await LayoutAsync(repository);
        Assert.Empty(await GitListing.BranchesAsync(_environment.Runner, empty));

        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "checkout", "-q", "--detach");

        var branches = await GitListing.BranchesAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.False(Assert.Single(branches).IsHead);
    }

    [Theory]
    [InlineData("ahead 2, behind 1", 2, 1, false)]
    [InlineData("ahead 3", 3, 0, false)]
    [InlineData("behind 4", 0, 4, false)]
    [InlineData("gone", 0, 0, true)]
    [InlineData("", 0, 0, false)]
    public void Tracking_text_is_parsed(string track, int ahead, int behind, bool gone)
    {
        Assert.Equal((ahead, behind, gone), GitListing.ParseTrack(track));
    }

    [Fact]
    public async Task Remotes_report_fetch_and_push_urls()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.GitAsync(repository, "remote", "add", "origin", "https://example.invalid/r.git");
        await _environment.GitAsync(repository, "remote", "set-url", "--push", "origin", "https://push.example.invalid/r.git");
        await _environment.GitAsync(repository, "remote", "add", "local", Path.Combine(_environment.Root, "with space"));
        await _environment.GitAsync(repository, "config", "remote.bare.fetch", "+refs/heads/*:refs/remotes/bare/*");

        var remotes = await GitListing.RemotesAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            new[]
            {
                new RemoteInfo("bare", null, null),
                new RemoteInfo(
                    "local",
                    Path.Combine(_environment.Root, "with space"),
                    Path.Combine(_environment.Root, "with space")
                ),
                new RemoteInfo("origin", "https://example.invalid/r.git", "https://push.example.invalid/r.git"),
            },
            remotes
        );
    }

    [Fact]
    public void A_worktree_path_holding_a_newline_does_not_split_the_record()
    {
        const string Sha = "0123456789012345678901234567890123456789";
        var output = $"refs/heads/main\0{Sha}\0*\0\0\0C:/work\ntree\0\0\n" + $"refs/heads/topic\0{Sha}\0 \0\0\0\0\0\n";

        var branches = GitListing.ParseBranches(output);

        Assert.Equal(new[] { "main", "topic" }, branches.Select(branch => branch.Name));
        Assert.EndsWith("work\ntree", branches[0].WorktreePath);
    }

    [Fact]
    public void Empty_branch_output_lists_nothing_and_a_short_record_is_a_format_error()
    {
        Assert.Empty(GitListing.ParseBranches(""));
        Assert.Throws<FormatException>(() => GitListing.ParseBranches("refs/heads/main\0" + new string('0', 40) + "\0"));
    }

    [Fact]
    public void A_remote_listed_with_only_one_direction_has_a_null_url_for_the_other()
    {
        var fetchOnly = GitListing.ParseRemotes("origin\thttps://x (fetch)\n");
        var pushOnly = GitListing.ParseRemotes("backup\thttps://y (push)\n");

        Assert.Equal(new[] { new RemoteInfo("origin", "https://x", null) }, fetchOnly);
        Assert.Equal(new[] { new RemoteInfo("backup", null, "https://y") }, pushOnly);
    }

    // A bare origin with main; the clone's main is 2 ahead and 1 behind origin/main, even tracks an equal origin/even,
    // gone tracks a deleted origin/gone, custom's upstream is refs/custom/x on remote ".", local-only has none.
    private async Task<string> BuildTrackingCloneAsync()
    {
        var origin = await _environment.InitRepositoryAsync("origin.git", "--bare");
        var seed = await _environment.InitRepositoryAsync("seed");
        await _environment.CommitFileAsync(seed, "s.txt", "s", "seed");
        await _environment.GitAsync(seed, "remote", "add", "origin", origin);
        await _environment.GitAsync(seed, "push", "-q", "origin", "main", "main:even", "main:gone");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", origin, clone);
        await _environment.GitAsync(clone, "branch", "-q", "--track", "even", "origin/even");
        await _environment.GitAsync(clone, "branch", "-q", "--track", "gone", "origin/gone");
        await _environment.GitAsync(clone, "branch", "custom");
        await _environment.GitAsync(clone, "config", "branch.custom.remote", ".");
        await _environment.GitAsync(clone, "config", "branch.custom.merge", "refs/custom/x");
        await _environment.GitAsync(clone, "branch", "local-only");
        await _environment.CommitFileAsync(seed, "s.txt", "s2", "origin moved on");
        await _environment.GitAsync(seed, "push", "-q", "origin", "main", ":gone");
        await _environment.GitAsync(clone, "fetch", "-q", "--prune");
        await _environment.CommitFileAsync(clone, "c.txt", "c", "local one");
        await _environment.CommitFileAsync(clone, "c.txt", "c2", "local two");
        return clone;
    }

    private sealed class RunRecorder : IGitRunObserver
    {
        private readonly List<IReadOnlyList<string>> _started = [];

        public IReadOnlyList<IReadOnlyList<string>> Started
        {
            get
            {
                lock (_started)
                    return [.. _started];
            }
        }

        public void OnStarted(GitRunStarted run)
        {
            lock (_started)
                _started.Add(run.Arguments);
        }

        public void OnCompleted(GitRunCompleted run) { }
    }

    private GitRunner ObservedRunner(RunRecorder runs) =>
        new(_environment.Runner.Git, new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = runs });

    [Fact]
    public async Task Without_tracking_no_track_field_is_asked_and_gone_is_exact()
    {
        var layout = await LayoutAsync(await BuildTrackingCloneAsync());
        var runs = new RunRecorder();

        var branches = await GitListing.BranchesAsync(
            ObservedRunner(runs),
            layout,
            new BranchListingOptions { IncludeTracking = false }
        );
        var tracked = await GitListing.BranchesAsync(_environment.Runner, layout);

        var listing = Assert.Single(runs.Started, run => run.Contains("for-each-ref"));
        Assert.DoesNotContain(listing, argument => argument.Contains("upstream:track", StringComparison.Ordinal));
        Assert.All(branches, branch => Assert.Equal((0, 0), (branch.Ahead, branch.Behind)));
        Assert.Equal(["gone"], branches.Where(branch => branch.UpstreamGone).Select(branch => branch.Name));
        var custom = Assert.Single(branches, branch => branch.Name == "custom");
        Assert.Equal("refs/custom/x", custom.Upstream);
        var main = Assert.Single(tracked, branch => branch.Name == "main");
        Assert.Equal((2, 1), (main.Ahead, main.Behind));
    }

    [Fact]
    public async Task Tracking_reads_only_the_named_refs()
    {
        var layout = await LayoutAsync(await BuildTrackingCloneAsync());
        var runs = new RunRecorder();
        var runner = ObservedRunner(runs);

        var tracking = await GitListing.TrackingAsync(runner, layout, ["refs/heads/main", "refs/heads/gone", "refs/heads/ma"]);
        var empty = await GitListing.TrackingAsync(runner, layout, []);

        Assert.Equal(
            new Dictionary<string, BranchTracking>
            {
                ["refs/heads/main"] = new(2, 1, false),
                ["refs/heads/gone"] = new(0, 0, true),
            },
            tracking
        );
        Assert.Empty(empty);
        Assert.Single(runs.Started);
        Assert.Contains("for-each-ref", runs.Started[0]);
    }

    [Fact]
    public async Task Head_tracking_reads_the_checked_out_branch()
    {
        var clone = await BuildTrackingCloneAsync();
        var layout = await LayoutAsync(clone);

        var onMain = await GitListing.HeadTrackingAsync(_environment.Runner, layout);
        await _environment.GitAsync(clone, "checkout", "-q", "local-only");
        var onLocalOnly = await GitListing.HeadTrackingAsync(_environment.Runner, layout);
        await _environment.GitAsync(clone, "checkout", "-q", "gone");
        var onGone = await GitListing.HeadTrackingAsync(_environment.Runner, layout);
        await _environment.GitAsync(clone, "checkout", "-q", "--detach");
        var detached = await GitListing.HeadTrackingAsync(_environment.Runner, layout);
        var unborn = await GitListing.HeadTrackingAsync(
            _environment.Runner,
            await LayoutAsync(await _environment.InitRepositoryAsync("empty"))
        );

        Assert.Equal(new BranchTracking(2, 1, false), onMain);
        Assert.Null(onLocalOnly);
        Assert.Null(onGone);
        Assert.Null(detached);
        Assert.Null(unborn);

        await File.WriteAllTextAsync(Path.Combine(clone, ".git", "HEAD"), "garbage\n");
        await Assert.ThrowsAsync<GitCommandException>(() => GitListing.HeadTrackingAsync(_environment.Runner, layout));
    }

    public void Dispose() => _environment.Dispose();
}
