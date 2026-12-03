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

    public void Dispose() => _environment.Dispose();
}
