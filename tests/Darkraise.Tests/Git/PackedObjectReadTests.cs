using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class PackedObjectReadTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<ObjectDatabase> OpenAsync(string repository) =>
        ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));

    private static int CountEntries(ObjectReadSession session, Func<PackFile, PackEntryHeader, bool> predicate) =>
        session
            .Packs.SelectMany(pack =>
                Enumerable.Range(0, pack.Index.Count).Select(i => (pack, pack.ReadHeader(pack.Index.OffsetAt(i))))
            )
            .Count(entry => predicate(entry.pack, entry.Item2));

    [Fact]
    public async Task Deep_offset_delta_chains_match_git()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 120);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        Assert.True(await ObjectFixtures.MaxChainLengthAsync(_environment, repository, indexPath) >= 30);
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        Assert.True(CountEntries(session, (_, header) => header.Kind == PackEntryKind.OffsetDelta) > 100);
        Assert.InRange(session.Cache.Size, 1, session.Cache.Limit);
    }

    [Fact]
    public async Task Reference_delta_chains_match_git()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 120);
        await _environment.GitAsync(
            repository,
            "-c",
            "repack.useDeltaBaseOffset=false",
            "repack",
            "-adfq",
            "--depth=50",
            "--window=250"
        );
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        Assert.True(CountEntries(session, (_, header) => header.Kind == PackEntryKind.ReferenceDelta) > 100);
        Assert.Equal(0, CountEntries(session, (_, header) => header.Kind == PackEntryKind.OffsetDelta));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(16L * 1024)]
    public async Task Small_delta_base_caches_still_resolve_every_chain(long cacheLimit)
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 120);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");
        using var session = (await OpenAsync(repository)).OpenSession(cacheLimit);

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        Assert.InRange(session.Cache.Size, 0, cacheLimit);
    }

    [Fact]
    public async Task A_fetched_thin_pack_resolves_bases_stored_after_their_deltas()
    {
        var source = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "source", revisions: 40);
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--no-local", source, clone);
        for (var i = 0; i < 5; i++)
            await _environment.CommitFileAsync(
                source,
                "big.txt",
                $"{i}\n" + await File.ReadAllTextAsync(Path.Combine(source, "big.txt")),
                $"later {i}"
            );
        // unpackLimit 1 keeps the fetched pack instead of exploding it; index-pack --fix-thin appends the
        // missing bases at its end, so their reference deltas point forward.
        await _environment.GitAsync(clone, "-c", "fetch.unpackLimit=1", "fetch", "-q", "origin");
        Assert.Equal(2, ObjectFixtures.IndexPaths(clone).Count);
        using var session = (await OpenAsync(clone)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(_environment, clone, sha => session.TryRead(sha, out var found) ? found : null);

        Assert.True(
            CountEntries(
                session,
                (pack, header) =>
                    header.Kind == PackEntryKind.ReferenceDelta
                    && pack.TryFindOffset(header.BaseId, out var baseOffset)
                    && baseOffset > header.DataOffset
            ) > 0
        );
    }

    [Fact]
    public async Task Large_index_offsets_resolve()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 30);
        var packDirectory = ObjectFixtures.PackDirectory(repository);
        foreach (var file in Directory.GetFiles(packDirectory))
            File.SetAttributes(file, FileAttributes.Normal);
        await _environment.GitAsync(
            repository,
            "pack-objects",
            "-q",
            "--revs",
            "--all",
            "--index-version=2,512",
            Path.Combine(packDirectory, "forced")
        );
        foreach (
            var file in Directory
                .GetFiles(packDirectory)
                .Where(f => !Path.GetFileName(f).StartsWith("forced-", StringComparison.Ordinal))
        )
            File.Delete(file);
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        var pack = Assert.Single(session.Packs);
        Assert.True(pack.Index.LargeOffsetCount > 0);
    }

    [Fact]
    public async Task Objects_are_found_in_every_pack_and_loose_alongside_a_multi_pack_index()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 20);
        await _environment.GitAsync(repository, "repack", "-adq");
        await _environment.CommitFileAsync(repository, "second.txt", "second pack", "second");
        await _environment.GitAsync(repository, "repack", "-dq");
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        await _environment.CommitFileAsync(repository, "loose.txt", "still loose", "loose");
        Assert.True(File.Exists(Path.Combine(ObjectFixtures.PackDirectory(repository), "multi-pack-index")));
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        Assert.Equal(2, session.Packs.Count);
    }

    [Fact]
    public async Task Packed_objects_in_an_alternate_are_found()
    {
        var source = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "source", revisions: 20);
        await _environment.GitAsync(source, "repack", "-adfq", "--depth=50", "--window=250");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);
        await _environment.CommitFileAsync(clone, "clone.txt", "clone only", "clone");
        using var session = (await OpenAsync(clone)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(_environment, clone, sha => session.TryRead(sha, out var found) ? found : null);
    }

    [Fact]
    public async Task A_missing_object_returns_false_when_packs_exist()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.False(session.TryRead("ff" + new string('e', 38), out var missing));
        Assert.Null(missing);
    }

    // git writes packs read-only; the tamper tests edit a copy of the bytes and write it back.
    private static void Patch(string path, Action<byte[]> change)
    {
        File.SetAttributes(path, FileAttributes.Normal);
        var bytes = File.ReadAllBytes(path);
        change(bytes);
        File.WriteAllBytes(path, bytes);
    }

    // The first entry whose header satisfies the predicate, with its object id.
    private static (string Sha, PackEntryHeader Header, long Offset) FindEntry(
        string indexPath,
        Func<PackEntryHeader, bool> predicate
    )
    {
        using var pack = PackFile.TryOpen(indexPath)!;
        for (var i = 0; i < pack.Index.Count; i++)
        {
            var offset = pack.Index.OffsetAt(i);
            var header = pack.ReadHeader(offset);
            if (predicate(header))
                return (ObjectId.ToHex(pack.Index.Name(i)), header, offset);
        }
        throw new InvalidOperationException("No entry matched.");
    }

    [Fact]
    public async Task An_entry_whose_type_bits_were_changed_is_invalid_data()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var (sha, _, offset) = FindEntry(indexPath, header => header.Kind == PackEntryKind.Blob);
        // Bits 4-6 of the first header byte hold the type: turn the blob into a tree, keeping its size bits.
        Patch(Path.ChangeExtension(indexPath, ".pack"), bytes => bytes[offset] = (byte)((bytes[offset] & 0x8F) | (2 << 4)));
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Throws<InvalidDataException>(() => session.TryRead(sha, out _));
    }

    [Fact]
    public async Task A_reference_delta_whose_base_id_was_changed_is_invalid_data()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "-c", "repack.useDeltaBaseOffset=false", "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var (sha, header, _) = FindEntry(indexPath, header => header.Kind == PackEntryKind.ReferenceDelta);
        // The 20-byte base id ends right where the compressed data starts.
        Patch(Path.ChangeExtension(indexPath, ".pack"), bytes => bytes[header.DataOffset - 1] ^= 0xFF);
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Throws<InvalidDataException>(() => session.TryRead(sha, out _));
    }

    [Fact]
    public async Task An_index_pointing_an_id_at_another_object_is_invalid_data()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        string first;
        int count;
        using (var pack = PackFile.TryOpen(indexPath)!)
        {
            first = ObjectId.ToHex(pack.Index.Name(0));
            count = pack.Index.Count;
        }
        // Swap the 4-byte offsets of entries 0 and 1, then recompute the index checksum so it still opens.
        Patch(
            indexPath,
            bytes =>
            {
                var offsets = 8 + 256 * 4 + count * 24;
                var entry0 = bytes.AsSpan(offsets, 4).ToArray();
                bytes.AsSpan(offsets + 4, 4).CopyTo(bytes.AsSpan(offsets, 4));
                entry0.CopyTo(bytes.AsSpan(offsets + 4, 4));
                using var sha1 = System.Security.Cryptography.IncrementalHash.CreateHash(
                    System.Security.Cryptography.HashAlgorithmName.SHA1
                );
                sha1.AppendData(bytes.AsSpan(0, bytes.Length - 20));
                sha1.GetHashAndReset(bytes.AsSpan(bytes.Length - 20));
            }
        );
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Throws<InvalidDataException>(() => session.TryRead(first, out _));
    }

    [Fact]
    public async Task A_pack_that_reappears_is_found_by_the_same_session()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var packPath = Path.ChangeExtension(indexPath, ".pack");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        File.Move(packPath, packPath + ".away");
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.False(session.TryRead(head, out _));
        File.Move(packPath + ".away", packPath);

        Assert.True(session.TryRead(head, out var commit));
        Assert.Equal(GitObjectType.Commit, commit.Type);
    }

    public void Dispose() => _environment.Dispose();
}
