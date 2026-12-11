using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class DeltaBaseCacheTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // The cache keys on a pack's checksum, which only a real pack has, so the tests open real packs.
    private async Task<string> IndexPathAsync(string name = "repo", int seed = 1)
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, name, revisions: 2, seed);
        await _environment.GitAsync(repository, "repack", "-adfq");
        return Assert.Single(ObjectFixtures.IndexPaths(repository));
    }

    private static byte[] Payload(byte seed, int length) => Enumerable.Range(0, length).Select(i => (byte)(seed + i)).ToArray();

    [Fact]
    public async Task The_least_recently_used_entry_is_evicted_first()
    {
        using var pack = PackFile.TryOpen(await IndexPathAsync())!;
        var cache = new DeltaBaseCache(limit: 30);
        cache.Add(pack, 100, GitObjectType.Blob, Payload(1, 10));
        cache.Add(pack, 200, GitObjectType.Blob, Payload(2, 10));
        cache.Add(pack, 300, GitObjectType.Commit, Payload(3, 10));
        Assert.True(cache.TryGet(pack, 100, out _, out _));

        cache.Add(pack, 400, GitObjectType.Tree, Payload(4, 10));

        Assert.False(cache.TryGet(pack, 200, out _, out _));
        Assert.True(cache.TryGet(pack, 100, out var firstType, out var first));
        Assert.Equal(GitObjectType.Blob, firstType);
        Assert.Equal(Payload(1, 10), first);
        Assert.True(cache.TryGet(pack, 300, out var thirdType, out var third));
        Assert.Equal(GitObjectType.Commit, thirdType);
        Assert.Equal(Payload(3, 10), third);
        Assert.True(cache.TryGet(pack, 400, out var fourthType, out var fourth));
        Assert.Equal(GitObjectType.Tree, fourthType);
        Assert.Equal(Payload(4, 10), fourth);
        Assert.Equal(30, cache.Size);
        Assert.Equal(3, cache.Count);
    }

    [Fact]
    public async Task The_same_offset_in_two_different_packs_is_two_entries()
    {
        using var first = PackFile.TryOpen(await IndexPathAsync("first", seed: 1))!;
        using var second = PackFile.TryOpen(await IndexPathAsync("second", seed: 2))!;
        Assert.NotEqual(first.Checksum, second.Checksum);
        var cache = new DeltaBaseCache(limit: 100);

        cache.Add(first, 100, GitObjectType.Blob, Payload(10, 5));
        cache.Add(second, 100, GitObjectType.Tag, Payload(20, 5));

        Assert.True(cache.TryGet(first, 100, out var firstType, out var firstData));
        Assert.True(cache.TryGet(second, 100, out var secondType, out var secondData));
        Assert.Equal(GitObjectType.Blob, firstType);
        Assert.Equal(Payload(10, 5), firstData);
        Assert.Equal(GitObjectType.Tag, secondType);
        Assert.Equal(Payload(20, 5), secondData);
    }

    [Fact]
    public async Task Two_opens_of_one_pack_share_entries_after_the_first_is_disposed()
    {
        var indexPath = await IndexPathAsync();
        var cache = new DeltaBaseCache(limit: 100);
        using (var first = PackFile.TryOpen(indexPath)!)
            cache.Add(first, 100, GitObjectType.Blob, Payload(10, 5));

        using var second = PackFile.TryOpen(indexPath)!;

        Assert.True(cache.TryGet(second, 100, out var type, out var data));
        Assert.Equal(GitObjectType.Blob, type);
        Assert.Equal(Payload(10, 5), data);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public async Task An_entry_larger_than_the_limit_is_not_cached()
    {
        using var pack = PackFile.TryOpen(await IndexPathAsync())!;
        var cache = new DeltaBaseCache(limit: 8);

        cache.Add(pack, 100, GitObjectType.Blob, Payload(1, 9));

        Assert.False(cache.TryGet(pack, 100, out _, out _));
        Assert.Equal(0, cache.Size);
    }

    [Fact]
    public async Task Clear_empties_the_cache()
    {
        using var pack = PackFile.TryOpen(await IndexPathAsync())!;
        var cache = new DeltaBaseCache(limit: 100);
        cache.Add(pack, 100, GitObjectType.Blob, Payload(1, 10));

        cache.Clear();

        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.Size);
        Assert.False(cache.TryGet(pack, 100, out _, out _));
    }

    [Fact]
    public async Task Entries_of_two_packs_age_out_together_and_clear_together()
    {
        using var first = PackFile.TryOpen(await IndexPathAsync("first", seed: 1))!;
        using var second = PackFile.TryOpen(await IndexPathAsync("second", seed: 2))!;
        var cache = new DeltaBaseCache(limit: 30);
        cache.Add(first, 100, GitObjectType.Blob, Payload(1, 10));
        cache.Add(second, 100, GitObjectType.Blob, Payload(2, 10));
        cache.Add(first, 200, GitObjectType.Blob, Payload(3, 10));

        cache.Add(second, 200, GitObjectType.Blob, Payload(4, 10));

        Assert.False(cache.TryGet(first, 100, out _, out _));
        Assert.True(cache.TryGet(second, 100, out _, out var secondFirst));
        Assert.Equal(Payload(2, 10), secondFirst);
        Assert.True(cache.TryGet(first, 200, out _, out var firstSecond));
        Assert.Equal(Payload(3, 10), firstSecond);
        Assert.True(cache.TryGet(second, 200, out _, out _));
        Assert.Equal((30, 3), (cache.Size, cache.Count));

        cache.Clear();

        Assert.Equal((0, 0), (cache.Size, cache.Count));
        Assert.False(cache.TryGet(first, 200, out _, out _));
        Assert.False(cache.TryGet(second, 100, out _, out _));
        Assert.False(cache.TryGet(second, 200, out _, out _));
    }

    public void Dispose() => _environment.Dispose();
}
