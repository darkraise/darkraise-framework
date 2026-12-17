using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class ObjectDatabaseCacheTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // Three packs: the fixture's history, then two more commits each repacked on their own.
    private async Task<string> CreateThreePackRepositoryAsync(bool multiPackIndex)
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 12);
        await _environment.CommitFileAsync(repository, "second.txt", "2", "second pack");
        await _environment.GitAsync(repository, "repack", "-dq");
        await _environment.CommitFileAsync(repository, "third.txt", "3", "third pack");
        await _environment.GitAsync(repository, "repack", "-dq");
        Assert.Equal(3, ObjectFixtures.IndexPaths(repository).Count);
        if (multiPackIndex)
            await _environment.GitAsync(repository, "multi-pack-index", "write");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        return repository;
    }

    private async Task<ObjectDatabase> OpenAsync(string repository) =>
        ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));

    private Task<string> HeadAsync(string repository) => _environment.GitAsync(repository, "rev-parse", "HEAD");

    private static void ReadOne(ObjectDatabase database, string sha)
    {
        using var session = database.OpenSession();
        Assert.True(session.TryRead(sha, out _));
    }

    private static string CommitGraphPath(string repository) =>
        Path.Combine(repository, ".git", "objects", "info", "commit-graph");

    [Fact]
    public async Task Two_reads_parse_each_file_once()
    {
        var repository = await CreateThreePackRepositoryAsync(multiPackIndex: true);
        var head = await HeadAsync(repository);
        var database = await OpenAsync(repository);

        ReadOne(database, head);
        Assert.NotNull(database.ReadCommitGraph());
        var first = database.ParseCountsForTest;
        ReadOne(database, head);
        Assert.NotNull(database.ReadCommitGraph());

        Assert.Equal(first, database.ParseCountsForTest);
        Assert.Equal(1, first.MultiPackIndexes);
        Assert.Equal(1, first.CommitGraphs);
        Assert.Equal(2, database.SessionsOpenedForTest);
    }

    [Fact]
    public async Task A_rewritten_file_is_parsed_again_and_serves_the_new_content()
    {
        var repository = await CreateThreePackRepositoryAsync(multiPackIndex: true);
        var database = await OpenAsync(repository);
        ReadOne(database, await HeadAsync(repository));
        Assert.NotNull(database.ReadCommitGraph());
        var before = database.ParseCountsForTest;

        var added = await _environment.CommitFileAsync(repository, "fourth.txt", "4", "fourth pack");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await _environment.GitAsync(repository, "repack", "-dq");
        await _environment.GitAsync(repository, "multi-pack-index", "write");

        Assert.True(database.ReadCommitGraph()!.TryFind(Convert.FromHexString(added), out _));
        ReadOne(database, added);
        var after = database.ParseCountsForTest;
        Assert.Equal(before.CommitGraphs + 1, after.CommitGraphs);
        Assert.Equal(before.MultiPackIndexes + 1, after.MultiPackIndexes);
    }

    [Fact]
    public async Task An_entry_whose_file_is_gone_is_evicted_at_the_next_read()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 12);
        await _environment.CommitFileAsync(repository, "second.txt", "2", "second pack");
        await _environment.GitAsync(repository, "repack", "-dq");
        Assert.Equal(2, ObjectFixtures.IndexPaths(repository).Count);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var head = await HeadAsync(repository);
        var database = await OpenAsync(repository);
        ReadOne(database, head);
        Assert.NotNull(database.ReadCommitGraph());
        Assert.Equal(2, database.ParseCountsForTest.Indexes);

        await _environment.GitAsync(repository, "repack", "-adq");
        // git writes the file read-only.
        File.SetAttributes(CommitGraphPath(repository), FileAttributes.Normal);
        File.Delete(CommitGraphPath(repository));
        ReadOne(database, head);

        var onDisk = ObjectFixtures.IndexPaths(repository).Sum(path => new FileInfo(path).Length);
        Assert.Equal(onDisk, database.CachedBytes);
    }

    [Fact]
    public async Task No_cache_holds_a_file_handle()
    {
        var repository = await CreateThreePackRepositoryAsync(multiPackIndex: true);
        var database = await OpenAsync(repository);
        var all = (await _environment.GitAsync(repository, "rev-list", "--all")).Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries
        );
        using (var session = database.OpenSession())
        {
            foreach (var sha in all)
                Assert.True(session.TryRead(sha.Trim(), out _));
        }
        Assert.NotNull(database.ReadCommitGraph());
        Assert.Equal(3, database.ParseCountsForTest.Indexes);

        string[] files =
        [
            .. ObjectFixtures.IndexPaths(repository),
            Path.Combine(ObjectFixtures.PackDirectory(repository), "multi-pack-index"),
            CommitGraphPath(repository),
        ];
        foreach (var file in files)
        {
            // git writes these files read-only; a write open then fails for that, not for a handle someone holds.
            File.SetAttributes(file, FileAttributes.Normal);
            using var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(stream.Length > 0, file);
        }
    }

    [Fact]
    public async Task A_split_chain_is_cached_as_one_entry_and_reread_when_a_layer_changes()
    {
        var repository = await _environment.InitRepositoryAsync("split");
        for (var layer = 0; layer < 3; layer++)
        {
            await _environment.CommitFileAsync(repository, $"l{layer}.txt", "l", $"layer {layer}");
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        }
        var database = await OpenAsync(repository);
        Assert.Equal(3, database.ReadCommitGraph()!.LayerCount);
        Assert.Equal(3, database.ReadCommitGraph()!.LayerCount);
        var before = database.ParseCountsForTest.CommitGraphs;

        await _environment.CommitFileAsync(repository, "l3.txt", "l", "layer 3");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");

        Assert.Equal(4, database.ReadCommitGraph()!.LayerCount);
        Assert.Equal(before + 1, database.ParseCountsForTest.CommitGraphs);
    }

    [Fact]
    public async Task A_changed_alternates_file_resolves_the_directories_again()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "own");
        var other = await _environment.InitRepositoryAsync("other");
        var foreign = await _environment.CommitFileAsync(other, "b.txt", "b", "foreign");
        var database = await OpenAsync(repository);
        using (var before = database.OpenSession())
            Assert.False(before.TryRead(foreign, out _));

        var info = Path.Combine(repository, ".git", "objects", "info");
        Directory.CreateDirectory(info);
        await File.WriteAllTextAsync(
            Path.Combine(info, "alternates"),
            Path.Combine(other, ".git", "objects").Replace('\\', '/') + "\n"
        );

        using var after = database.OpenSession();
        Assert.True(after.TryRead(foreign, out _));
    }

    public void Dispose() => _environment.Dispose();
}
