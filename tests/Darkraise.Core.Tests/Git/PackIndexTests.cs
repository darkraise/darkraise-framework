using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Darkraise.Git.Execution;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class PackIndexTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // git show-index prints "<offset> <sha> (<crc32>)" per entry, in index order.
    private async Task<List<(long Offset, string Sha, uint Crc)>> ShowIndexAsync(string repository, string indexPath)
    {
        var result = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["show-index"]) { StandardInput = await File.ReadAllBytesAsync(indexPath) }
        );
        Assert.True(result.Success, result.StandardError);
        return result
            .OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' '))
            .Select(parts =>
                (
                    long.Parse(parts[0], CultureInfo.InvariantCulture),
                    parts[1],
                    uint.Parse(parts[2].Trim('(', ')'), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                )
            )
            .ToList();
    }

    private static void AssertMatches(PackIndex index, List<(long Offset, string Sha, uint Crc)> expected)
    {
        Assert.Equal(expected.Count, index.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Sha, ObjectId.ToHex(index.Name(i)));
            Assert.Equal(expected[i].Offset, index.OffsetAt(i));
            Assert.Equal(expected[i].Crc, index.CrcAt(i));
            Assert.True(index.TryFindOffset(ObjectId.Parse(expected[i].Sha), out var offset));
            Assert.Equal(expected[i].Offset, offset);
        }
    }

    [Fact]
    public async Task A_repacked_index_matches_git_show_index()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 20);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));

        var index = PackIndex.Read(indexPath);

        AssertMatches(index, await ShowIndexAsync(repository, indexPath));
        Assert.Equal(0, index.LargeOffsetCount);
    }

    [Fact]
    public async Task Large_offsets_are_read_from_the_64_bit_table()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 20);
        // --index-version=2,512 forces every entry stored past byte 512 into the 64-bit table.
        await _environment.GitAsync(
            repository,
            "pack-objects",
            "-q",
            "--revs",
            "--all",
            "--index-version=2,512",
            Path.Combine(repository, ".git", "objects", "pack", "forced")
        );
        var indexPath = Assert.Single(Directory.GetFiles(ObjectFixtures.PackDirectory(repository), "forced-*.idx"));

        var index = PackIndex.Read(indexPath);

        AssertMatches(index, await ShowIndexAsync(repository, indexPath));
        Assert.InRange(index.LargeOffsetCount, 1, index.Count - 1);
    }

    [Fact]
    public async Task Ids_absent_from_the_index_are_not_found()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var index = PackIndex.Read(Assert.Single(ObjectFixtures.IndexPaths(repository)));
        var present = ObjectId.Parse(ObjectId.ToHex(index.Name(0)));
        present[^1] ^= 0xFF;

        Assert.False(index.TryFindOffset(new byte[20], out _));
        Assert.False(index.TryFindOffset(Enumerable.Repeat((byte)0xFF, 20).ToArray(), out _));
        Assert.False(index.TryFindOffset(present, out _));
    }

    [Fact]
    public async Task Malformed_indexes_are_invalid_data()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var valid = await File.ReadAllBytesAsync(Assert.Single(ObjectFixtures.IndexPaths(repository)));

        byte[] Mutate(Action<byte[]> change)
        {
            var copy = (byte[])valid.Clone();
            change(copy);
            return copy;
        }

        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Mutate(d => d[0] = 0), "bad-magic"));
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Mutate(d => d[7] = 3), "version-3"));
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(valid[..^1], "truncated"));
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Mutate(d => d[8 + 4 * 10 + 3] = 0xFF), "fanout"));
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(valid[..100], "short"));
    }

    // Recomputes the trailing SHA-1 so a test can reach the checks behind the checksum.
    private static byte[] Rehash(byte[] index)
    {
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        sha1.AppendData(index.AsSpan(0, index.Length - 20));
        sha1.GetHashAndReset(index.AsSpan(index.Length - 20));
        return index;
    }

    [Fact]
    public async Task Tampered_indexes_are_invalid_data()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var valid = await File.ReadAllBytesAsync(Assert.Single(ObjectFixtures.IndexPaths(repository)));
        var count = PackIndex.Parse(valid, "valid").Count;
        var namesStart = 8 + 256 * 4;
        var offsetsStart = namesStart + count * 24;
        var lastName = namesStart + (count - 1) * 20;
        Assert.NotEqual(0xFF, valid[lastName]);

        byte[] Mutate(Action<byte[]> change)
        {
            var copy = (byte[])valid.Clone();
            change(copy);
            return copy;
        }

        // An edited offset or checksum byte fails the checksum.
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Mutate(d => d[offsetsStart + 3] ^= 0x01), "offset"));
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Mutate(d => d[^1] ^= 0x01), "checksum"));
        // With the checksum recomputed, swapped ids fail the ordering check.
        Assert.Throws<InvalidDataException>(() =>
            PackIndex.Parse(
                Rehash(
                    Mutate(d =>
                    {
                        var first = d.AsSpan(namesStart, 20).ToArray();
                        d.AsSpan(namesStart + 20, 20).CopyTo(d.AsSpan(namesStart, 20));
                        first.CopyTo(d.AsSpan(namesStart + 20, 20));
                    })
                ),
                "order"
            )
        );
        // Moving the largest id into the 0xFF bucket keeps the order but contradicts the fanout table.
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Rehash(Mutate(d => d[lastName] = 0xFF)), "bucket"));
        Assert.Equal(count, PackIndex.Parse(Rehash(Mutate(_ => { })), "rehashed").Count);
    }

    private static string ReverseIndexPath(string indexPath) => Path.ChangeExtension(indexPath, ".rev");

    // One pack with a .rev file, which the test then deletes when reverseIndex is false.
    private async Task<string> RepackedIndexAsync(bool reverseIndex)
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 20);
        await _environment.GitAsync(repository, "-c", "pack.writeReverseIndex=true", "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        Assert.True(File.Exists(ReverseIndexPath(indexPath)));
        // git writes pack files read-only, which on Windows blocks deleting and overwriting them.
        File.SetAttributes(ReverseIndexPath(indexPath), FileAttributes.Normal);
        if (!reverseIndex)
            File.Delete(ReverseIndexPath(indexPath));
        return indexPath;
    }

    private static void AssertEntryEnds(PackFile pack)
    {
        var offsets = Enumerable.Range(0, pack.Index.Count).Select(pack.Index.OffsetAt).Order().ToArray();
        for (var i = 0; i < offsets.Length; i++)
        {
            Assert.True(pack.Index.TryGetEntryEnd(offsets[i], pack.DataEnd, out var end));
            Assert.Equal(i + 1 < offsets.Length ? offsets[i + 1] : pack.DataEnd, end);
        }
        Assert.False(pack.Index.TryGetEntryEnd(offsets[0] + 1, pack.DataEnd, out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Entry_ends_come_from_the_reverse_index_when_git_wrote_one(bool reverseIndex)
    {
        var indexPath = await RepackedIndexAsync(reverseIndex);
        using var pack = PackFile.TryOpen(indexPath)!;

        AssertEntryEnds(pack);

        Assert.Equal(reverseIndex, pack.Index.HasReverseIndex);
        Assert.Equal(!reverseIndex, pack.Index.HasSortedOffsetsForTest);
    }

    [Theory]
    [InlineData("magic")]
    [InlineData("version")]
    [InlineData("hash")]
    [InlineData("position")]
    [InlineData("order")]
    [InlineData("duplicate")]
    [InlineData("length")]
    [InlineData("pack checksum")]
    [InlineData("checksum")]
    public async Task A_damaged_reverse_index_is_ignored(string field)
    {
        var indexPath = await RepackedIndexAsync(reverseIndex: true);
        var valid = await File.ReadAllBytesAsync(ReverseIndexPath(indexPath));
        var count = (valid.Length - 12 - 40) / 4;

        byte[] Mutate(Action<byte[]> change)
        {
            var copy = (byte[])valid.Clone();
            change(copy);
            return copy;
        }

        // Every field but the trailing checksum is damaged with the checksum recomputed, so the field's own check fails.
        var damaged = field switch
        {
            "magic" => Rehash(Mutate(d => d[0] = 0)),
            "version" => Rehash(Mutate(d => d[7] = 2)),
            "hash" => Rehash(Mutate(d => d[11] = 2)),
            "position" => Rehash(Mutate(d => BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(12), (uint)count))),
            // Two positions swapped: a permutation, but not in pack order, so an entry would end before it starts.
            "order" => Rehash(
                Mutate(d =>
                {
                    var first = d.AsSpan(12, 4).ToArray();
                    d.AsSpan(16, 4).CopyTo(d.AsSpan(12, 4));
                    first.CopyTo(d.AsSpan(16, 4));
                })
            ),
            "duplicate" => Rehash(Mutate(d => d.AsSpan(12, 4).CopyTo(d.AsSpan(16, 4)))),
            "length" => Rehash([.. valid.AsSpan(0, valid.Length - 40), 0, 0, 0, 0, .. valid.AsSpan(valid.Length - 40)]),
            "pack checksum" => Rehash(Mutate(d => d[^40] ^= 0x01)),
            "checksum" => Mutate(d => d[^1] ^= 0x01),
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, null),
        };
        await File.WriteAllBytesAsync(ReverseIndexPath(indexPath), damaged);
        using var pack = PackFile.TryOpen(indexPath)!;

        AssertEntryEnds(pack);

        Assert.False(pack.Index.HasReverseIndex);
        Assert.True(pack.Index.HasSortedOffsetsForTest);
    }

    [Fact]
    public async Task Parsing_index_bytes_with_a_path_ignores_the_reverse_index_beside_it()
    {
        var indexPath = await RepackedIndexAsync(reverseIndex: true);
        var bytes = await File.ReadAllBytesAsync(indexPath);

        Assert.True(PackIndex.Read(indexPath).HasReverseIndex);
        Assert.False(PackIndex.Parse(bytes, indexPath).HasReverseIndex);
    }

    public void Dispose() => _environment.Dispose();
}
