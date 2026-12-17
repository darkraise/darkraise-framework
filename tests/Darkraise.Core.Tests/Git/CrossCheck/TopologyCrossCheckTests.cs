namespace Darkraise.Tests.Git.CrossCheck;

public sealed class TopologyCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private Task<string> CommitAsync(string repository, string message) =>
        _environment.CommitFileAsync(repository, "file.txt", message, message);

    [Fact]
    public async Task A_linear_history_matches_git()
    {
        var repository = await _environment.InitRepositoryAsync("linear");
        for (var i = 1; i <= 6; i++)
            await CommitAsync(repository, $"linear {i}");

        Assert.Equal(6, (await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository)).Count);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, ["HEAD"], maxCount: 2);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, ["HEAD"], maxCount: 2, incremental: true);
    }

    [Fact]
    public async Task Merges_tags_remote_refs_and_a_detached_head_match_git()
    {
        var repository = await _environment.InitRepositoryAsync("merges");
        await CommitAsync(repository, "base");
        await _environment.GitAsync(repository, "branch", "feature");
        await CommitAsync(repository, "main work");
        await _environment.GitAsync(repository, "checkout", "-q", "feature");
        await _environment.CommitFileAsync(repository, "feature.txt", "f", "feature work");
        await _environment.GitAsync(repository, "tag", "light");
        await _environment.GitAsync(repository, "tag", "-a", "annotated", "-m", "annotated");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge feature", "feature");
        await _environment.GitAsync(repository, "update-ref", "refs/remotes/origin/main", "HEAD~1");
        await _environment.GitAsync(repository, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        await _environment.GitAsync(repository, "checkout", "-q", "--detach", "HEAD~1");
        await CommitAsync(repository, "detached work");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, ["refs/tags/annotated", "HEAD"]);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(
            _environment,
            repository,
            ["refs/tags/annotated", "HEAD"],
            incremental: true
        );
    }

    [Fact]
    public async Task A_branch_whose_name_ends_in_uppercase_LOCK_is_read_like_git()
    {
        var repository = await _environment.InitRepositoryAsync("upper-lock");
        await CommitAsync(repository, "base");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic.LOCK");
        await CommitAsync(repository, "only on the LOCK branch");
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var records = await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);

        Assert.Contains(records, record => record.EndsWith("\nonly on the LOCK branch\nno body", StringComparison.Ordinal));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true);
    }

    [Fact]
    public async Task An_octopus_merge_matches_git()
    {
        var repository = await _environment.InitRepositoryAsync("octopus");
        await CommitAsync(repository, "base");
        foreach (var branch in new[] { "b1", "b2", "b3", "b4" })
        {
            await _environment.GitAsync(repository, "checkout", "-q", "-b", branch, "main");
            await _environment.CommitFileAsync(repository, $"{branch}.txt", branch, $"work on {branch}");
        }
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "-m", "octopus", "b1", "b2", "b3", "b4");

        Assert.Equal(4, (await _environment.GitAsync(repository, "log", "-1", "--format=%P")).Split(' ').Length);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true);
    }

    [Fact]
    public async Task A_criss_cross_merge_matches_git()
    {
        var repository = await _environment.InitRepositoryAsync("criss-cross");
        await CommitAsync(repository, "base");
        await _environment.GitAsync(repository, "branch", "other");
        await CommitAsync(repository, "a1");
        await _environment.GitAsync(repository, "checkout", "-q", "other");
        await _environment.CommitFileAsync(repository, "other.txt", "b1", "b1");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge main into other", "main~0");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge other into main", "other~1");
        await CommitAsync(repository, "a2");
        await _environment.GitAsync(repository, "checkout", "-q", "other");
        await _environment.CommitFileAsync(repository, "other.txt", "b2", "b2");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true);
    }

    [Fact]
    public async Task Orphan_roots_and_unrelated_histories_match_git()
    {
        var repository = await _environment.InitRepositoryAsync("orphans");
        await CommitAsync(repository, "first root");
        await _environment.GitAsync(repository, "checkout", "-q", "--orphan", "second");
        await _environment.CommitFileAsync(repository, "second.txt", "2", "second root");
        await _environment.GitAsync(repository, "checkout", "-q", "--orphan", "third");
        await _environment.CommitFileAsync(repository, "third.txt", "3", "third root");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--allow-unrelated-histories", "-m", "join second", "second");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true);
    }

    [Fact]
    public async Task A_linked_worktree_reads_its_own_head()
    {
        var repository = await _environment.InitRepositoryAsync("main-tree");
        await CommitAsync(repository, "one");
        var worktree = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", worktree);
        await _environment.CommitFileAsync(worktree, "side.txt", "s", "side work");
        await _environment.GitAsync(worktree, "checkout", "-q", "--detach");
        await _environment.CommitFileAsync(worktree, "side.txt", "d", "detached in the worktree");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, worktree);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, worktree, ["HEAD"]);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, worktree, incremental: true);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, worktree, ["HEAD"], incremental: true);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true);
    }

    [Fact]
    public async Task Packed_refs_several_packs_and_a_multi_pack_index_match_git()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "packs", seed: 11, commits: 120);
        await _environment.GitAsync(repository, "repack", "-q", "-d");
        await CommitAsync(repository, "second pack");
        await _environment.GitAsync(repository, "repack", "-q", "-d");
        await CommitAsync(repository, "loose commit");
        await _environment.GitAsync(repository, "pack-refs", "--all");
        await _environment.GitAsync(repository, "multi-pack-index", "write");

        Assert.True(File.Exists(Path.Combine(repository, ".git", "objects", "pack", "multi-pack-index")));
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true);
    }

    [Fact]
    public async Task Explicit_object_ids_in_either_case_match_git()
    {
        var repository = await _environment.InitRepositoryAsync("ids");
        var first = await CommitAsync(repository, "one");
        await CommitAsync(repository, "two");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, [first.ToUpperInvariant()]);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, ["refs/heads/main", first]);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(
            _environment,
            repository,
            [first.ToUpperInvariant()],
            incremental: true
        );
        await CrossCheckHarness.AssertManagedMatchesGitAsync(
            _environment,
            repository,
            ["refs/heads/main", first],
            incremental: true
        );
    }

    [Fact]
    public async Task A_ref_with_an_invalid_name_is_ignored_like_git()
    {
        var repository = await _environment.InitRepositoryAsync("bad-ref");
        await CommitAsync(repository, "one");
        var tree = await _environment.GitAsync(repository, "rev-parse", "HEAD^{tree}");
        var hidden = await _environment.GitAsync(repository, "commit-tree", tree, "-m", "only an invalid ref reaches this");
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "refs", "heads", ".hidden"), hidden + "\n");

        var records = await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);

        Assert.DoesNotContain(records, record => record.StartsWith(hidden, StringComparison.Ordinal));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true);
    }

    [Fact]
    public async Task An_empty_repository_yields_nothing_either_way()
    {
        var repository = await _environment.InitRepositoryAsync("empty");

        Assert.Empty(await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository));
    }

    public void Dispose() => _environment.Dispose();
}
