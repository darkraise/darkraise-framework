using System.Globalization;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class PackFileTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private sealed record VerifyPackRow(string Sha, string Type, long Size, long Offset, string? BaseSha);

    // git verify-pack -v rows: "<sha> <type> <size> <size-in-pack> <offset> [<depth> <base-sha>]".
    // For a delta, <type> is the resolved type and <size> is the delta's own size.
    private async Task<List<VerifyPackRow>> VerifyPackAsync(string repository, string indexPath)
    {
        var output = await _environment.GitAsync(repository, "verify-pack", "-v", indexPath);
        var rows = new List<VerifyPackRow>();
        foreach (var line in output.Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is not (5 or 7) || parts[0].Length != 40)
                continue;
            rows.Add(
                new VerifyPackRow(
                    parts[0],
                    parts[1],
                    long.Parse(parts[2], CultureInfo.InvariantCulture),
                    long.Parse(parts[4], CultureInfo.InvariantCulture),
                    parts.Length == 7 ? parts[6] : null
                )
            );
        }
        return rows;
    }

    private async Task AssertEntriesMatchGitAsync(string repository, PackEntryKind expectedDeltaKind)
    {
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var rows = await VerifyPackAsync(repository, indexPath);
        var expected = await CatFileOracle.ReadAllAsync(_environment, repository);
        using var pack = PackFile.TryOpen(indexPath);
        Assert.NotNull(pack);
        var shaAtOffset = rows.ToDictionary(row => row.Offset, row => row.Sha);

        Assert.Equal(pack.Index.Count, rows.Count);
        var deltas = 0;
        foreach (var row in rows)
        {
            var header = pack.ReadHeader(row.Offset);
            Assert.Equal(row.Size, header.Size);
            if (row.BaseSha is null)
            {
                Assert.Equal(row.Type, header.Kind.ToString().ToLowerInvariant());
                Assert.Equal(expected[row.Sha].Content.ToArray(), pack.Inflate(header.DataOffset, header.Size));
                continue;
            }

            deltas++;
            Assert.Equal(expectedDeltaKind, header.Kind);
            var baseSha =
                header.Kind == PackEntryKind.OffsetDelta ? shaAtOffset[header.BaseOffset] : ObjectId.ToHex(header.BaseId);
            Assert.Equal(row.BaseSha, baseSha);
            Assert.Equal(row.Size, pack.Inflate(header.DataOffset, header.Size).Length);
        }
        Assert.True(deltas > 0, "the fixture pack has no deltas");
    }

    [Fact]
    public async Task Offset_delta_entries_match_git_verify_pack()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 30);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");

        await AssertEntriesMatchGitAsync(repository, PackEntryKind.OffsetDelta);
    }

    [Fact]
    public async Task Reference_delta_entries_match_git_verify_pack()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 30);
        await _environment.GitAsync(
            repository,
            "-c",
            "repack.useDeltaBaseOffset=false",
            "repack",
            "-adfq",
            "--depth=50",
            "--window=250"
        );

        await AssertEntriesMatchGitAsync(repository, PackEntryKind.ReferenceDelta);
    }

    [Fact]
    public async Task An_index_without_its_pack_is_skipped()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 3);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var packPath = Path.ChangeExtension(indexPath, ".pack");
        File.SetAttributes(packPath, FileAttributes.Normal);
        File.Delete(packPath);

        Assert.Null(PackFile.TryOpen(indexPath));
        Assert.Null(PackFile.TryOpen(Path.Combine(ObjectFixtures.PackDirectory(repository), "pack-missing.idx")));
    }

    [Fact]
    public async Task The_open_pack_can_still_be_deleted_by_another_process()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 3);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var packPath = Path.ChangeExtension(indexPath, ".pack");
        using var pack = PackFile.TryOpen(indexPath);
        Assert.NotNull(pack);

        File.SetAttributes(packPath, FileAttributes.Normal);
        File.SetAttributes(indexPath, FileAttributes.Normal);
        File.Delete(packPath);
        File.Delete(indexPath);

        Assert.False(File.Exists(packPath));
        Assert.False(File.Exists(indexPath));
        Assert.Equal(PackEntryKind.Commit, pack.ReadHeader(12).Kind);
    }

    private async Task<(string IndexPath, string PackPath)> CopyPackAsync(string name)
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, name, revisions: 3);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var copyDirectory = _environment.CreateDirectory(name + "-copy");
        var indexCopy = Path.Combine(copyDirectory, Path.GetFileName(indexPath));
        var packCopy = Path.ChangeExtension(indexCopy, ".pack");
        File.Copy(indexPath, indexCopy);
        File.Copy(Path.ChangeExtension(indexPath, ".pack"), packCopy);
        File.SetAttributes(packCopy, FileAttributes.Normal);
        return (indexCopy, packCopy);
    }

    [Fact]
    public async Task A_pack_whose_trailer_differs_from_its_index_is_invalid_data()
    {
        var (indexPath, packPath) = await CopyPackAsync("repo");
        var bytes = await File.ReadAllBytesAsync(packPath);
        bytes[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(packPath, bytes);

        Assert.Throws<InvalidDataException>(() => PackFile.TryOpen(indexPath));
    }

    [Fact]
    public async Task Damaged_entry_data_is_invalid_data()
    {
        var (indexPath, packPath) = await CopyPackAsync("repo");
        long dataOffset;
        long size;
        using (var intact = PackFile.TryOpen(indexPath)!)
        {
            var largest = Enumerable
                .Range(0, intact.Index.Count)
                .Select(i => intact.ReadHeader(intact.Index.OffsetAt(i)))
                .Where(header => !header.IsDelta)
                .MaxBy(header => header.Size);
            (dataOffset, size) = (largest.DataOffset, largest.Size);
        }
        var bytes = await File.ReadAllBytesAsync(packPath);
        for (var i = 4; i < 12; i++)
            bytes[dataOffset + i] ^= 0x5A;
        await File.WriteAllBytesAsync(packPath, bytes);
        using var damaged = PackFile.TryOpen(indexPath)!;

        Assert.Throws<InvalidDataException>(() => damaged.Inflate(dataOffset, size));
    }

    [Fact]
    public async Task A_corrupt_entry_size_is_rejected_without_allocating_it()
    {
        var (indexPath, _) = await CopyPackAsync("repo");
        using var pack = PackFile.TryOpen(indexPath)!;
        var header = pack.ReadHeader(pack.Index.OffsetAt(0));
        var before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<InvalidDataException>(() => pack.Inflate(header.DataOffset, 1_500_000_000));

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 64 * 1024 * 1024);
    }

    [Fact]
    public async Task Offsets_outside_the_pack_are_invalid_data()
    {
        var (indexPath, packPath) = await CopyPackAsync("repo");
        using var pack = PackFile.TryOpen(indexPath)!;

        Assert.Throws<InvalidDataException>(() => pack.ReadHeader(0));
        Assert.Throws<InvalidDataException>(() => pack.ReadHeader(new FileInfo(packPath).Length - 20));
    }

    [Fact]
    public async Task A_positioned_read_outside_the_entry_area_is_invalid_data()
    {
        var (indexPath, _) = await CopyPackAsync("repo");
        using var pack = PackFile.TryOpen(indexPath)!;
        var buffer = new byte[16];

        Assert.Throws<InvalidDataException>(() => pack.ReadExactlyAt(0, buffer));
        Assert.Throws<InvalidDataException>(() => pack.ReadExactlyAt(11, buffer));
        Assert.Throws<InvalidDataException>(() => pack.ReadExactlyAt(pack.DataEnd - 8, buffer));
        Assert.Throws<InvalidDataException>(() => pack.ReadExactlyAt(pack.DataEnd, new byte[1]));
        pack.ReadExactlyAt(12, buffer);
        pack.ReadExactlyAt(pack.DataEnd - buffer.Length, buffer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_delta_header_cut_short_is_invalid_data_at_every_length(bool referenceDelta)
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 30);
        await _environment.GitAsync(
            repository,
            "-c",
            $"repack.useDeltaBaseOffset={(referenceDelta ? "false" : "true")}",
            "repack",
            "-adfq",
            "--depth=50",
            "--window=250"
        );
        var kind = referenceDelta ? PackEntryKind.ReferenceDelta : PackEntryKind.OffsetDelta;
        using var pack = PackFile.TryOpen(Assert.Single(ObjectFixtures.IndexPaths(repository)))!;
        var offset = Enumerable
            .Range(0, pack.Index.Count)
            .Select(pack.Index.OffsetAt)
            .Order()
            .First(candidate => pack.ReadHeader(candidate).Kind == kind);
        var header = pack.ReadHeader(offset);
        var bytes = new byte[header.DataOffset - offset];
        pack.ReadExactlyAt(offset, bytes);

        var parsed = pack.ParseHeader(bytes, offset);
        Assert.Equal(header with { BaseId = null }, parsed with { BaseId = null });
        Assert.Equal(header.BaseId, parsed.BaseId);
        for (var length = 0; length < bytes.Length; length++)
        {
            var cut = bytes[..length];
            var failure = Assert.Throws<InvalidDataException>(() => pack.ParseHeader(cut, offset));
            Assert.Contains("truncated", failure.Message, StringComparison.Ordinal);
        }
    }

    public void Dispose() => _environment.Dispose();
}
