using System.Globalization;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git;

public sealed class GitLogTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<List<CommitInfo>> ReadAllAsync(RepositoryLayout layout, LogQuery query)
    {
        var commits = new List<CommitInfo>();
        await foreach (var commit in GitLog.ReadAsync(_environment.Runner, layout, query))
            commits.Add(commit);
        return commits;
    }

    // main: c1 - c2 - M, feature: c1 - c3, M merges feature.
    private async Task<string> BuildMergedRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.GitAsync(repository, "branch", "feature");
        await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        await _environment.GitAsync(repository, "checkout", "-q", "feature");
        await _environment.CommitFileAsync(repository, "b.txt", "3", "three");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge feature", "feature");
        return repository;
    }

    [Fact]
    public async Task All_refs_are_read_in_topological_order()
    {
        var repository = await BuildMergedRepositoryAsync();
        var layout = await LayoutAsync(repository);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var commits = await ReadAllAsync(layout, LogQuery.AllRefs(refs));

        var count = await _environment.GitAsync(repository, "rev-list", "--count", "--branches", "--remotes", "--tags", "HEAD");
        Assert.Equal(int.Parse(count, CultureInfo.InvariantCulture), commits.Count);
        var index = commits.Select((commit, position) => (commit.Sha, position)).ToDictionary();
        foreach (var commit in commits)
        {
            foreach (var parent in commit.Parents)
                Assert.True(index[parent] > index[commit.Sha], $"{parent} is listed before its child {commit.Sha}");
        }
        Assert.Equal("merge feature", commits[0].Subject);
        Assert.Equal(2, commits[0].Parents.Count);
        Assert.Empty(commits[^1].Parents);
    }

    [Fact]
    public async Task Signatures_apply_mailmap_and_keep_offsets_and_unicode()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            ".mailmap",
            "New Name <new@example.com> Old Name <old@example.com>\n",
            "add mailmap"
        );
        await _environment.CommitFileAsync(
            repository,
            "vi.txt",
            "xin chào",
            "Thêm tiếng Việt ✓",
            "--author=Old Name <old@example.com>",
            "--date=2026-10-04T20:53:36+07:00"
        );
        var layout = await LayoutAsync(repository);

        var commits = await ReadAllAsync(layout, new LogQuery(["HEAD"], MaxCount: 1));

        var commit = Assert.Single(commits);
        Assert.Equal("Thêm tiếng Việt ✓", commit.Subject);
        Assert.Equal("New Name", commit.Author.Name);
        Assert.Equal("new@example.com", commit.Author.Email);
        Assert.Equal(new DateTimeOffset(2026, 10, 4, 20, 53, 36, TimeSpan.FromHours(7)), commit.Author.When);
        Assert.Equal(TimeSpan.FromHours(7), commit.Author.When.Offset);
        Assert.Equal("Darkraise Test", commit.Committer.Name);
    }

    [Fact]
    public async Task An_empty_repository_has_no_commits()
    {
        var repository = await _environment.InitRepositoryAsync("empty");
        var layout = await LayoutAsync(repository);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var query = LogQuery.AllRefs(refs);

        Assert.Empty(query.Revisions);
        Assert.Empty(await ReadAllAsync(layout, query));
    }

    [Fact]
    public async Task MaxCount_limits_the_stream()
    {
        var repository = await BuildMergedRepositoryAsync();

        var commits = await ReadAllAsync(await LayoutAsync(repository), new LogQuery(["HEAD"], MaxCount: 2));

        Assert.Equal(2, commits.Count);
    }

    [Fact]
    public async Task Stopping_early_ends_the_git_process()
    {
        // 3,000 commits is about 600 KB of log output, far beyond a pipe buffer: git is still blocked writing
        // when the loop breaks, so disposal only returns if it really terminates the process.
        var repository = await _environment.InitRepositoryAsync("big");
        var script = new System.Text.StringBuilder();
        for (var i = 1; i <= 3000; i++)
        {
            script.Append("commit refs/heads/main\n");
            script.Append(CultureInfo.InvariantCulture, $"mark :{i}\n");
            script.Append(CultureInfo.InvariantCulture, $"committer Bench <bench@example.invalid> {1_700_000_000 + i} +0000\n");
            script.Append(
                CultureInfo.InvariantCulture,
                $"data <<EOF\ncommit number {i} with a subject long enough to fill the pipe\nEOF\n"
            );
            if (i > 1)
                script.Append(CultureInfo.InvariantCulture, $"from :{i - 1}\n");
            script.Append('\n');
        }
        var import = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["fast-import", "--quiet"])
            {
                IsRead = false,
                StandardInput = System.Text.Encoding.UTF8.GetBytes(script.ToString()),
            }
        );
        Assert.True(import.Success, import.StandardError);
        var layout = await LayoutAsync(repository);

        async Task<CommitInfo?> ReadFirstAsync()
        {
            await foreach (var commit in GitLog.ReadAsync(_environment.Runner, layout, new LogQuery(["HEAD"])))
                return commit;
            return null;
        }

        // WaitAsync turns a regression (disposal that no longer kills git) into a failure instead of a hang.
        var first = await ReadFirstAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotNull(first);
        Assert.Equal("commit number 3000 with a subject long enough to fill the pipe", first.Subject);
    }

    [Fact]
    public async Task An_unknown_revision_throws_after_the_stream()
    {
        var repository = await BuildMergedRepositoryAsync();
        var layout = await LayoutAsync(repository);

        var error = await Assert.ThrowsAsync<GitCommandException>(() => ReadAllAsync(layout, new LogQuery(["does-not-exist"])));

        Assert.NotEqual(0, error.Result.ExitCode);
    }

    [Theory]
    [InlineData("--output=written.txt")]
    [InlineData("-n1")]
    [InlineData("--format=%H")]
    public async Task A_revision_that_looks_like_an_option_is_refused(string revision)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);

        var direct = await Assert.ThrowsAsync<ArgumentException>(() => ReadAllAsync(layout, new LogQuery([revision])));
        var history = await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            await foreach (var _ in GitHistory.ReadAsync(_environment.Runner, layout, new LogQuery([revision]))) { }
        });

        Assert.Equal("query", direct.ParamName);
        Assert.Equal("query", history.ParamName);
        Assert.False(File.Exists(Path.Combine(repository, "written.txt")));
    }

    [Theory]
    [InlineData("--all")]
    [InlineData("--branches")]
    [InlineData("--tags")]
    [InlineData("--remotes")]
    [InlineData("--glob=refs/heads/*")]
    public async Task The_ref_selection_options_are_accepted_as_revisions(string revision)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);

        var commits = await ReadAllAsync(layout, new LogQuery([revision, "HEAD"]));

        Assert.Equal("first", Assert.Single(commits).Subject);
    }

    [Fact]
    public void AllRefs_includes_head_only_when_it_is_born()
    {
        var born = new RefSnapshot(new HeadState(new string('a', 40), "main", IsDetached: false), []);
        var unbornWithBranches = new RefSnapshot(
            new HeadState(null, "orphan", IsDetached: false),
            [new GitRef("refs/heads/main", RefKind.LocalBranch, "main", new string('a', 40), null, null)]
        );

        Assert.Equal(new[] { "--branches", "--remotes", "--tags", "HEAD" }, LogQuery.AllRefs(born).Revisions);
        Assert.Equal(new[] { "--branches", "--remotes", "--tags" }, LogQuery.AllRefs(unbornWithBranches).Revisions);
    }

    public void Dispose() => _environment.Dispose();
}
