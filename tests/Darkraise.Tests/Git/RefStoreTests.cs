using Darkraise.Git.Layout;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git;

public sealed class RefStoreTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    // main: c1 - c2 (HEAD), feature at c1, v1 lightweight and v2 annotated at c2,
    // refs/remotes/origin/main at c2, refs/remotes/origin/HEAD -> origin/main.
    private async Task<string> BuildRepositoryAsync(string name = "repo", params string[] initArguments)
    {
        var repository = await _environment.InitRepositoryAsync(name, initArguments);
        var c1 = await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        var c2 = await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        await _environment.GitAsync(repository, "branch", "feature", c1);
        await _environment.GitAsync(repository, "tag", "v1");
        await _environment.GitAsync(repository, "tag", "-a", "v2", "-m", "annotated");
        await _environment.GitAsync(repository, "update-ref", "refs/remotes/origin/main", c2);
        await _environment.GitAsync(repository, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        return repository;
    }

    private async Task<Dictionary<string, (string Target, string? Peeled)>> ExpectedRefsAsync(string repository)
    {
        var output = await _environment.GitAsync(
            repository,
            "for-each-ref",
            "--format=%(refname)%00%(objectname)%00%(*objectname)"
        );
        var expected = new Dictionary<string, (string, string?)>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\0');
            expected[parts[0]] = (parts[1], parts[2].Length == 0 ? null : parts[2]);
        }
        return expected;
    }

    private async Task AssertMatchesGitAsync(string repository, RefSnapshot snapshot)
    {
        var expected = await ExpectedRefsAsync(repository);

        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), snapshot.Refs.Select(r => r.Name));
        foreach (var gitRef in snapshot.Refs)
        {
            Assert.Equal(expected[gitRef.Name].Target, gitRef.Target);
            Assert.Equal(expected[gitRef.Name].Peeled, gitRef.PeeledTarget);
        }
    }

    [Fact]
    public async Task Loose_refs_match_git()
    {
        var repository = await BuildRepositoryAsync();

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        await AssertMatchesGitAsync(repository, snapshot);
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        Assert.Equal(new HeadState(head, "main", IsDetached: false), snapshot.Head);
        var originHead = snapshot.Refs.Single(r => r.Name == "refs/remotes/origin/HEAD");
        Assert.Equal("refs/remotes/origin/main", originHead.SymbolicTarget);
        Assert.Equal(RefKind.RemoteBranch, originHead.Kind);
        Assert.Equal("origin/HEAD", originHead.ShortName);
        var feature = snapshot.Refs.Single(r => r.Name == "refs/heads/feature");
        Assert.Equal((RefKind.LocalBranch, "feature"), (feature.Kind, feature.ShortName));
        var annotated = snapshot.Refs.Single(r => r.Name == "refs/tags/v2");
        Assert.Equal((RefKind.Tag, "v2", head), (annotated.Kind, annotated.ShortName, annotated.CommitTarget));
    }

    [Fact]
    public async Task Packed_refs_match_git()
    {
        var repository = await BuildRepositoryAsync();
        await _environment.GitAsync(repository, "pack-refs", "--all");

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        await AssertMatchesGitAsync(repository, snapshot);
    }

    [Fact]
    public async Task A_loose_ref_overrides_its_packed_copy()
    {
        var repository = await BuildRepositoryAsync();
        await _environment.GitAsync(repository, "pack-refs", "--all");
        var c3 = await _environment.CommitFileAsync(repository, "a.txt", "3", "three");

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        await AssertMatchesGitAsync(repository, snapshot);
        Assert.Equal(c3, snapshot.Refs.Single(r => r.Name == "refs/heads/main").Target);
        Assert.Equal(c3, snapshot.Head.Sha);
    }

    [Fact]
    public async Task A_detached_head_is_reported()
    {
        var repository = await BuildRepositoryAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "--detach", "feature");

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        var feature = await _environment.GitAsync(repository, "rev-parse", "feature");
        Assert.Equal(new HeadState(feature, null, IsDetached: true), snapshot.Head);
    }

    [Fact]
    public async Task An_unborn_head_has_no_sha()
    {
        var repository = await _environment.InitRepositoryAsync("empty");

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.True(snapshot.Head.IsUnborn);
        Assert.Equal("main", snapshot.Head.Branch);
        Assert.Empty(snapshot.Refs);
    }

    [Fact]
    public async Task Each_worktree_sees_the_shared_refs_and_only_its_own_private_refs()
    {
        var repository = await BuildRepositoryAsync();
        var worktree = Path.Combine(_environment.Root, "wt");
        await _environment.GitAsync(repository, "worktree", "add", "-q", worktree, "-b", "wt", "feature");
        var feature = await _environment.GitAsync(repository, "rev-parse", "feature");
        await _environment.GitAsync(repository, "update-ref", "refs/bisect/bad", feature);
        await _environment.GitAsync(worktree, "update-ref", "refs/worktree/note", feature);

        var main = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));
        var linked = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(worktree));

        await AssertMatchesGitAsync(repository, main);
        await AssertMatchesGitAsync(worktree, linked);
        Assert.Contains(main.Refs, r => r.Name == "refs/bisect/bad");
        Assert.DoesNotContain(main.Refs, r => r.Name == "refs/worktree/note");
        Assert.Contains(linked.Refs, r => r.Name == "refs/worktree/note");
        Assert.DoesNotContain(linked.Refs, r => r.Name == "refs/bisect/bad");
        Assert.Contains(linked.Refs, r => r.Name == "refs/heads/main");
        Assert.Equal("wt", linked.Head.Branch);
        Assert.Equal(feature, linked.Head.Sha);
    }

    [Fact]
    public async Task A_symbolic_tag_alias_peels_through_its_target()
    {
        var repository = await BuildRepositoryAsync();
        await _environment.GitAsync(repository, "symbolic-ref", "refs/tags/alias", "refs/tags/v2");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var loose = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));
        await AssertMatchesGitAsync(repository, loose);
        await _environment.GitAsync(repository, "pack-refs", "--all");
        var packed = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        await AssertMatchesGitAsync(repository, packed);
        var alias = packed.Refs.Single(r => r.Name == "refs/tags/alias");
        Assert.Equal("refs/tags/v2", alias.SymbolicTarget);
        Assert.Equal(head, alias.CommitTarget);
    }

    [Fact]
    public async Task Reading_honours_an_already_cancelled_token()
    {
        var repository = await BuildRepositoryAsync();
        var layout = await LayoutAsync(repository);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RefStore.ReadAsync(_environment.Runner, layout, cancellation.Token)
        );
    }

    [Fact]
    public async Task A_missing_head_is_an_error_not_an_unborn_branch()
    {
        var repository = await BuildRepositoryAsync();
        var layout = await LayoutAsync(repository);
        File.Delete(Path.Combine(repository, ".git", "HEAD"));

        await Assert.ThrowsAsync<InvalidDataException>(() => RefStore.ReadAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task An_unreadable_ref_file_is_an_error_not_a_missing_ref()
    {
        var repository = await BuildRepositoryAsync();
        var layout = await LayoutAsync(repository);
        var featurePath = Path.Combine(repository, ".git", "refs", "heads", "feature");
        using var exclusive = new FileStream(featurePath, FileMode.Open, FileAccess.Read, FileShare.None);

        await Assert.ThrowsAnyAsync<IOException>(() => RefStore.ReadAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task Reftable_repositories_are_read_through_git()
    {
        var repository = await BuildRepositoryAsync("reftable", "--ref-format=reftable");

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        await AssertMatchesGitAsync(repository, snapshot);
        Assert.Equal("main", snapshot.Head.Branch);
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "HEAD"), snapshot.Head.Sha);
        Assert.Equal("refs/remotes/origin/main", snapshot.Refs.Single(r => r.Name == "refs/remotes/origin/HEAD").SymbolicTarget);
    }

    public void Dispose() => _environment.Dispose();
}
