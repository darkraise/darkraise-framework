using Darkraise.Git.Layout;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class ObjectStoreSupportTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<ObjectStoreUnsupportedReason> CheckAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return ObjectStoreSupport.Check(result.Layout);
    }

    private async Task<string> RepositoryWithTwoCommitsAsync(string name = "repo")
    {
        var repository = await _environment.InitRepositoryAsync(name);
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        return repository;
    }

    [Fact]
    public async Task A_repository_with_two_packs_a_multi_pack_index_and_a_commit_graph_is_supported()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "repack", "-adq");
        await _environment.CommitFileAsync(repository, "a.txt", "3", "three");
        await _environment.GitAsync(repository, "repack", "-dq");
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");

        Assert.True(File.Exists(Path.Combine(repository, ".git", "objects", "pack", "multi-pack-index")));
        Assert.Equal(ObjectStoreUnsupportedReason.None, await CheckAsync(repository));
    }

    [Fact]
    public async Task Paths_with_a_nul_character_in_alternates_and_includes_are_skipped()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(result.Success, result.Message);
        // Written after the layout was read: git itself would refuse a NUL in its config.
        File.AppendAllText(Path.Combine(repository, ".git", "config"), "[include]\n\tpath = bad\0path\n");
        Directory.CreateDirectory(Path.Combine(repository, ".git", "objects", "info"));
        File.WriteAllText(Path.Combine(repository, ".git", "objects", "info", "alternates"), "bad\0path\n");

        Assert.Equal(ObjectStoreUnsupportedReason.None, ObjectStoreSupport.Check(result.Layout));
        Assert.NotNull(ObjectDatabase.Open(result.Layout));
    }

    [Fact]
    public async Task A_config_locked_by_another_process_counts_as_absent()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses an open that conflicts with FileShare.None.");
        var repository = await RepositoryWithTwoCommitsAsync();
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(result.Success, result.Message);

        using (new FileStream(Path.Combine(repository, ".git", "config"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(ObjectStoreUnsupportedReason.None, ObjectStoreSupport.Check(result.Layout));
    }

    [Fact]
    public async Task A_packed_refs_locked_by_another_process_counts_as_replace_refs()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses an open that conflicts with FileShare.None.");
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "pack-refs", "--all");
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(result.Success, result.Message);
        var packedRefs = Path.Combine(repository, ".git", "packed-refs");
        Assert.True(File.Exists(packedRefs));

        using (new FileStream(packedRefs, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(ObjectStoreUnsupportedReason.ReplaceRefs, ObjectStoreSupport.Check(result.Layout));

        Assert.Equal(ObjectStoreUnsupportedReason.None, ObjectStoreSupport.Check(result.Layout));
    }

    [Fact]
    public async Task A_sha256_repository_is_reported()
    {
        var repository = await _environment.InitRepositoryAsync("sha256", "--object-format=sha256");

        Assert.Equal(ObjectStoreUnsupportedReason.Sha256, await CheckAsync(repository));
    }

    [Fact]
    public async Task A_blob_filtered_clone_is_a_partial_clone()
    {
        var source = await RepositoryWithTwoCommitsAsync("source");
        await _environment.GitAsync(source, "config", "uploadpack.allowFilter", "true");
        var clone = Path.Combine(_environment.Root, "partial");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--no-local", "--filter=blob:none", source, clone);

        Assert.Equal(ObjectStoreUnsupportedReason.PartialClone, await CheckAsync(clone));
    }

    [Fact]
    public async Task The_legacy_partial_clone_extension_is_a_partial_clone()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "config", "extensions.partialClone", "origin");

        Assert.Equal(ObjectStoreUnsupportedReason.PartialClone, await CheckAsync(repository));
    }

    [Fact]
    public async Task A_promisor_pack_in_an_alternate_is_a_partial_clone()
    {
        var source = await RepositoryWithTwoCommitsAsync("source");
        await _environment.GitAsync(source, "repack", "-adq");
        var pack = Directory.GetFiles(Path.Combine(source, ".git", "objects", "pack"), "pack-*.pack").Single();
        File.WriteAllText(Path.ChangeExtension(pack, ".promisor"), string.Empty);
        var clone = Path.Combine(_environment.Root, "shared");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);

        Assert.Equal(ObjectStoreUnsupportedReason.PartialClone, await CheckAsync(clone));
    }

    [Fact]
    public async Task A_promisor_remote_in_an_included_file_is_a_partial_clone()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        File.WriteAllText(Path.Combine(repository, ".git", "extra.cfg"), "[remote \"origin\"]\n\tpromisor = true\n");
        await _environment.GitAsync(repository, "config", "include.path", "extra.cfg");

        Assert.Equal("true", await _environment.GitAsync(repository, "config", "--get", "remote.origin.promisor"));
        Assert.Equal(ObjectStoreUnsupportedReason.PartialClone, await CheckAsync(repository));
    }

    [Fact]
    public async Task A_promisor_remote_in_the_worktree_config_is_a_partial_clone()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "config", "extensions.worktreeConfig", "true");
        await _environment.GitAsync(repository, "config", "--worktree", "remote.origin.promisor", "true");

        Assert.True(File.Exists(Path.Combine(repository, ".git", "config.worktree")));
        Assert.Equal(ObjectStoreUnsupportedReason.PartialClone, await CheckAsync(repository));
    }

    // Each expectation was checked against git 2.53 on 2026-10-05: git config --type=bool for the value
    // syntax, and lazy fetching in a blob-filtered clone for "a later false does not unmark a remote".
    [Theory]
    [InlineData("[remote \"origin\"]\n\turl = x\n\tpromisor = true\n", true)]
    [InlineData("[Remote \"origin\"]\n\tPromisor\n", true)]
    [InlineData("[remote.origin]\n\tpromisor = yes ; trailing comment\n", true)]
    [InlineData("[remote\t\"origin\"]\n\tpromisor = on\n", true)]
    [InlineData("[remote \"origin\"] promisor = true\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = 2\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = 1k\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = tr\\\nue\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = \"true\" # comment\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = true\n\tpromisor = false\n", true)]
    [InlineData("[remote \"origin\"]\n\tpartialclonefilter = blob:none\n", true)]
    [InlineData("[extensions]\n\tpartialClone = origin\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = false\n", false)]
    [InlineData("[remote \"origin\"]\n\tpromisor = 0\n", false)]
    [InlineData("[remote \"origin\"]\n\tpromisor =\n", false)]
    [InlineData("[remote \"origin\"]\n\turl = \"x # y\"\n\tpromisor = no # trailing\n", false)]
    [InlineData("[extensions]\n\tpartialClone =\n", false)]
    [InlineData("[core]\n\tpromisor = true\n", false)]
    [InlineData("# [remote \"origin\"] promisor = true\n[core]\n\tbare = false\n", false)]
    public void ConfigDeclaresPromisor_follows_git_config_syntax(string config, bool expected)
    {
        Assert.Equal(expected, ObjectStoreSupport.ConfigDeclaresPromisor(config));
    }

    [Fact]
    public async Task A_reftable_repository_is_reported()
    {
        var repository = await _environment.InitRepositoryAsync("reftable", "--ref-format=reftable");
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");

        Assert.Equal(ObjectStoreUnsupportedReason.Reftable, await CheckAsync(repository));
    }

    [Fact]
    public async Task Replace_refs_are_found_loose_and_packed()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "replace", "HEAD~1", "HEAD");

        var loose = await CheckAsync(repository);
        await _environment.GitAsync(repository, "pack-refs", "--all");
        var packed = await CheckAsync(repository);

        Assert.Equal(ObjectStoreUnsupportedReason.ReplaceRefs, loose);
        Assert.Empty(Directory.GetFiles(Path.Combine(repository, ".git", "refs", "replace")));
        Assert.Equal(ObjectStoreUnsupportedReason.ReplaceRefs, packed);
    }

    [Fact]
    public async Task A_linked_worktree_sees_the_shared_replace_refs()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        var worktree = Path.Combine(_environment.Root, "wt");
        await _environment.GitAsync(repository, "worktree", "add", "-q", worktree, "-b", "wt");
        await _environment.GitAsync(repository, "replace", "HEAD~1", "HEAD");

        Assert.Equal(ObjectStoreUnsupportedReason.ReplaceRefs, await CheckAsync(worktree));
    }

    [Fact]
    public async Task A_grafts_file_is_reported()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        File.WriteAllText(Path.Combine(repository, ".git", "info", "grafts"), head + "\n");

        Assert.Equal(ObjectStoreUnsupportedReason.Grafts, await CheckAsync(repository));
    }

    [Fact]
    public async Task An_incremental_multi_pack_index_chain_is_reported()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "repack", "-adq");
        await _environment.GitAsync(repository, "multi-pack-index", "write", "--incremental");

        Assert.Equal(ObjectStoreUnsupportedReason.IncrementalMultiPackIndex, await CheckAsync(repository));
    }

    public void Dispose() => _environment.Dispose();
}
