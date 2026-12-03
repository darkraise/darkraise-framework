using System.Buffers.Binary;
using System.Text;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class MultiPackIndexTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // Three packs: the fixture's history, then two more commits each repacked on their own.
    private async Task<string> CreateThreePackRepositoryAsync()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 12);
        await _environment.CommitFileAsync(repository, "second.txt", "2", "second pack");
        await _environment.GitAsync(repository, "repack", "-dq");
        await _environment.CommitFileAsync(repository, "third.txt", "3", "third pack");
        await _environment.GitAsync(repository, "repack", "-dq");
        Assert.Equal(3, ObjectFixtures.IndexPaths(repository).Count);
        return repository;
    }

    private async Task<ObjectDatabase> OpenAsync(string repository) =>
        ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));

    // A minimal version-1 file: one pack, one object at a 64-bit offset.
    private static byte[] BuildIndex(string packName, byte[] id, ulong offset)
    {
        var names = Encoding.ASCII.GetBytes(packName + "\0");
        var namesLength = (names.Length + 3) / 4 * 4;
        (string Id, int Length)[] chunks = [("PNAM", namesLength), ("OIDF", 1024), ("OIDL", 20), ("OOFF", 8), ("LOFF", 8)];
        var start = 12 + (chunks.Length + 1) * 12;
        var data = new byte[start + chunks.Sum(chunk => chunk.Length) + 20];
        "MIDX"u8.CopyTo(data);
        data[4] = 1;
        data[5] = 1;
        data[6] = (byte)chunks.Length;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), 1);
        var position = start;
        for (var i = 0; i <= chunks.Length; i++)
        {
            var entry = data.AsSpan(12 + i * 12);
            if (i < chunks.Length)
                Encoding.ASCII.GetBytes(chunks[i].Id).CopyTo(entry);
            BinaryPrimitives.WriteUInt64BigEndian(entry[4..], (ulong)position);
            if (i < chunks.Length)
                position += chunks[i].Length;
        }

        names.CopyTo(data.AsSpan(start));
        var fanout = start + namesLength;
        for (int b = id[0]; b < 256; b++)
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(fanout + b * 4), 1);
        id.CopyTo(data.AsSpan(fanout + 1024));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(fanout + 1044), 0);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(fanout + 1048), 0x8000_0000);
        BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(fanout + 1052), offset);
        return data;
    }

    [Fact]
    public async Task Every_packed_object_resolves_to_its_own_pack_index_offset()
    {
        var repository = await CreateThreePackRepositoryAsync();
        await _environment.CommitFileAsync(repository, "loose.txt", "loose", "loose");
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        var packDirectory = ObjectFixtures.PackDirectory(repository);

        var index = MultiPackIndex.TryRead(packDirectory);

        Assert.NotNull(index);
        Assert.Equal(
            ObjectFixtures.IndexPaths(repository).Select(Path.GetFileName),
            index.IndexNames.Order(StringComparer.Ordinal)
        );
        var packIndexes = ObjectFixtures.IndexPaths(repository).ToDictionary(path => Path.GetFileName(path), PackIndex.Read);
        var found = 0;
        foreach (var sha in await CatFileOracle.ListAllAsync(_environment, repository))
        {
            var id = Convert.FromHexString(sha);
            if (!index.TryFind(id, out var pack, out var offset))
                continue;
            Assert.True(packIndexes[index.IndexName(pack)].TryFindOffset(id, out var expected));
            Assert.Equal(expected, offset);
            found++;
        }
        Assert.Equal(packIndexes.Values.Sum(packIndex => packIndex.Count), found);
        Assert.Equal(found, index.Count);
    }

    [Fact]
    public void Large_offsets_and_pack_names_are_read()
    {
        var id = Convert.FromHexString("ab" + new string('1', 38));

        var index = MultiPackIndex.Parse(BuildIndex("pack-test.pack", id, 0x1_0000_0010))!;

        Assert.True(index.TryFind(id, out var pack, out var offset));
        Assert.Equal((0, 0x1_0000_0010L), (pack, offset));
        Assert.Equal("pack-test.idx", index.IndexName(pack));
        Assert.False(index.TryFind(Convert.FromHexString("ab" + new string('2', 38)), out _, out _));
    }

    [Fact]
    public void Unusable_files_are_ignored()
    {
        var good = BuildIndex("pack-test.idx", Convert.FromHexString("ab" + new string('1', 38)), 12);
        var wrongVersion = good.ToArray();
        wrongVersion[4] = 2;
        var withBase = good.ToArray();
        withBase[7] = 1;

        Assert.NotNull(MultiPackIndex.Parse(good));
        Assert.Null(MultiPackIndex.Parse(wrongVersion));
        Assert.Null(MultiPackIndex.Parse(withBase));
        Assert.Null(MultiPackIndex.Parse([.. "XIDM"u8, .. good.AsSpan(4)]));
        Assert.Null(MultiPackIndex.Parse(good.AsSpan(0, 40).ToArray()));
    }

    [Fact]
    public async Task A_session_opens_only_the_pack_a_lookup_lands_in()
    {
        var repository = await CreateThreePackRepositoryAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var database = await OpenAsync(repository);
        using (var before = database.OpenSession())
        {
            Assert.True(before.TryRead(head, out _));
            Assert.Equal(3, before.Packs.Count);
        }

        await _environment.GitAsync(repository, "multi-pack-index", "write");
        using var session = database.OpenSession();

        Assert.True(session.TryRead(head, out _));
        Assert.Single(session.Packs);
        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
        Assert.Equal(3, session.Packs.Count);
    }

    [Fact]
    public async Task A_pack_written_after_the_index_is_still_searched()
    {
        var repository = await CreateThreePackRepositoryAsync();
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        await _environment.CommitFileAsync(repository, "fourth.txt", "4", "fourth pack");
        await _environment.GitAsync(repository, "repack", "-dq");
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
    }

    [Fact]
    public async Task An_index_naming_deleted_packs_falls_back_to_the_pack_directory()
    {
        var repository = await CreateThreePackRepositoryAsync();
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        var indexPath = Path.Combine(ObjectFixtures.PackDirectory(repository), "multi-pack-index");
        var stale = await File.ReadAllBytesAsync(indexPath);
        await _environment.GitAsync(repository, "repack", "-adq");
        if (File.Exists(indexPath))
            File.SetAttributes(indexPath, FileAttributes.Normal);
        await File.WriteAllBytesAsync(indexPath, stale);
        Assert.Single(ObjectFixtures.IndexPaths(repository));
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
    }

    [Fact]
    public async Task A_corrupt_index_is_ignored_by_the_session()
    {
        var repository = await CreateThreePackRepositoryAsync();
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        var indexPath = Path.Combine(ObjectFixtures.PackDirectory(repository), "multi-pack-index");
        File.SetAttributes(indexPath, FileAttributes.Normal);
        await File.WriteAllBytesAsync(indexPath, (await File.ReadAllBytesAsync(indexPath)).AsSpan(0, 64).ToArray());
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Null(MultiPackIndex.TryRead(ObjectFixtures.PackDirectory(repository)));
        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
    }

    public void Dispose() => _environment.Dispose();
}
