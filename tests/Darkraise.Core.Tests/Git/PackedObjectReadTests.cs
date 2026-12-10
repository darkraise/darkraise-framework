using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Git.Objects;
using Darkraise.Helpers;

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
    public async Task A_packed_object_above_the_single_pass_limit_is_read_whole()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var content = new byte[InflateBuffer.SinglePassLimit + 5];
        new Random(7).NextBytes(content);
        await File.WriteAllBytesAsync(Path.Combine(repository, "large.bin"), content);
        await _environment.GitAsync(repository, "add", "large.bin");
        await _environment.CommitFileAsync(repository, "readme.txt", "large", "one");
        await _environment.GitAsync(repository, "repack", "-adfq");
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:large.bin");
        Assert.False(File.Exists(Path.Combine(repository, ".git", "objects", blob[..2], blob[2..])));
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.True(session.TryRead(blob, out var read));

        Assert.True(content.AsSpan().SequenceEqual(read.Content.Span));
    }

    [Fact]
    public async Task Above_the_sorted_offsets_limit_a_pack_without_a_reverse_index_is_read_object_by_object()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 40);
        await _environment.GitAsync(
            repository,
            "-c",
            "pack.writeReverseIndex=false",
            "repack",
            "-adfq",
            "--depth=50",
            "--window=250"
        );
        Assert.Empty(Directory.GetFiles(ObjectFixtures.PackDirectory(repository), "*.rev"));
        var listing = await _environment.GitAsync(repository, "cat-file", "--batch-all-objects", "--batch-check=%(objectname)");
        var shas = listing.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        using var single = (await OpenAsync(repository)).OpenSession();

        foreach (var (limit, sorts) in new[] { (1, false), (ObjectReadSession.DefaultSortedOffsetsLimit, true) })
        {
            // A fresh database per limit, so the second does not reuse the first one's parsed index.
            using var many = (await OpenAsync(repository)).OpenSession();
            many.SortedOffsetsLimit = limit;

            var objects = many.TryReadMany(shas);

            for (var i = 0; i < shas.Length; i++)
            {
                Assert.True(single.TryRead(shas[i], out var expected));
                var actual = Assert.IsType<GitObject>(objects[i]);
                Assert.Equal(expected.Type, actual.Type);
                Assert.True(expected.Content.Span.SequenceEqual(actual.Content.Span));
            }
            var index = Assert.Single(many.Packs).Index;
            Assert.False(index.HasReverseIndex);
            Assert.Equal(sorts, index.HasSortedOffsetsForTest);
        }
    }

    [Fact]
    public async Task Above_the_sorted_offsets_limit_the_first_batch_skips_the_reverse_index_and_a_later_batch_uses_it()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 40);
        await _environment.GitAsync(
            repository,
            "-c",
            "pack.writeReverseIndex=true",
            "repack",
            "-adfq",
            "--depth=50",
            "--window=250"
        );
        Assert.Single(Directory.GetFiles(ObjectFixtures.PackDirectory(repository), "*.rev"));
        var listing = await _environment.GitAsync(repository, "cat-file", "--batch-all-objects", "--batch-check=%(objectname)");
        var shas = listing.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        using var single = (await OpenAsync(repository)).OpenSession();
        using var many = (await OpenAsync(repository)).OpenSession();
        many.SortedOffsetsLimit = 1;

        var firstBatch = many.TryReadMany(shas);
        var index = Assert.Single(many.Packs).Index;

        Assert.False(index.IsReverseIndexLoaded);
        Assert.False(many.HasReadRunForTest);
        AssertSameObjects(firstBatch);

        var secondBatch = many.TryReadMany(shas);

        Assert.True(index.IsReverseIndexLoaded);
        Assert.True(index.HasReverseIndex);
        Assert.False(index.HasSortedOffsetsForTest);
        Assert.True(many.HasReadRunForTest);
        AssertSameObjects(secondBatch);

        void AssertSameObjects(GitObject?[] objects)
        {
            for (var i = 0; i < shas.Length; i++)
            {
                Assert.True(single.TryRead(shas[i], out var expected));
                var actual = Assert.IsType<GitObject>(objects[i]);
                Assert.Equal(expected.Type, actual.Type);
                Assert.True(expected.Content.Span.SequenceEqual(actual.Content.Span));
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_last_entry_has_no_end_when_the_data_ends_before_it(bool withReverseIndex)
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 4);
        await _environment.GitAsync(
            repository,
            "-c",
            $"pack.writeReverseIndex={(withReverseIndex ? "true" : "false")}",
            "repack",
            "-adfq"
        );
        using var session = (await OpenAsync(repository)).OpenSession();
        var listing = await _environment.GitAsync(repository, "cat-file", "--batch-all-objects", "--batch-check=%(objectname)");
        session.TryReadMany(listing.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        var index = Assert.Single(session.Packs).Index;
        Assert.Equal(withReverseIndex, index.HasReverseIndex);
        var last = Enumerable.Range(0, index.Count).Max(index.OffsetAt);

        Assert.False(index.TryGetEntryEnd(last, last, out _));
        Assert.True(index.TryGetEntryEnd(last, last + 1, out var end));
        Assert.Equal(last + 1, end);
    }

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
    public async Task Sessions_sharing_a_delta_base_cache_keep_it_across_dispose()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 40);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");
        var database = await OpenAsync(repository);
        var cache = new DeltaBaseCache(ObjectDatabase.DefaultDeltaBaseCacheLimit);
        using (var first = database.OpenSession(cache))
        {
            await CatFileOracle.AssertMatchesGitAsync(
                _environment,
                repository,
                sha => first.TryRead(sha, out var found) ? found : null
            );
            Assert.Same(cache, first.Cache);
        }
        Assert.True(cache.Count > 0);

        using var second = database.OpenSession(cache);

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => second.TryRead(sha, out var found) ? found : null
        );
        Assert.InRange(cache.Size, 1, cache.Limit);
    }

    [Fact]
    public async Task A_session_that_owns_its_cache_clears_it_on_dispose()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 40);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");
        var session = (await OpenAsync(repository)).OpenSession();
        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
        var cache = session.Cache;
        Assert.True(cache.Count > 0);

        session.Dispose();

        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public async Task Sessions_of_one_database_share_a_parsed_pack_index()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 2);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var database = await OpenAsync(repository);
        PackIndex first;
        using (var session = database.OpenSession())
        {
            Assert.True(session.TryRead(head, out _));
            first = Assert.Single(session.Packs).Index;
        }

        using var again = database.OpenSession();
        Assert.True(again.TryRead(head, out _));

        Assert.Same(first, Assert.Single(again.Packs).Index);
    }

    [Fact]
    public async Task An_entry_read_from_memory_matches_the_entry_read_from_the_file()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 40);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");
        using var pack = PackFile.TryOpen(Assert.Single(ObjectFixtures.IndexPaths(repository)))!;
        var offsets = Enumerable.Range(0, pack.Index.Count).Select(pack.Index.OffsetAt).Order().ToArray();
        var whole = new byte[pack.DataEnd - offsets[0]];
        pack.ReadExactlyAt(offsets[0], whole);

        for (var i = 0; i < offsets.Length; i++)
        {
            Assert.True(pack.Index.TryGetEntryEnd(offsets[i], pack.DataEnd, out var end));
            Assert.Equal(i + 1 < offsets.Length ? offsets[i + 1] : pack.DataEnd, end);
            var fromFile = pack.ReadHeader(offsets[i]);
            var fromMemory = pack.ParseHeader(whole.AsSpan((int)(offsets[i] - offsets[0]), (int)(end - offsets[i])), offsets[i]);
            Assert.Equal(fromFile with { BaseId = null }, fromMemory with { BaseId = null });
            Assert.Equal(fromFile.BaseId, fromMemory.BaseId);
            Assert.Equal(
                pack.Inflate(fromFile.DataOffset, fromFile.Size),
                pack.Inflate(
                    whole,
                    (int)(fromMemory.DataOffset - offsets[0]),
                    (int)(end - fromMemory.DataOffset),
                    fromMemory.DataOffset,
                    fromMemory.Size
                )
            );
        }
        Assert.False(pack.Index.TryGetEntryEnd(offsets[0] + 1, pack.DataEnd, out _));
    }

    [Fact]
    public async Task Reading_many_objects_at_once_matches_reading_each_alone()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 40);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");
        var loose = await _environment.CommitFileAsync(repository, "loose.txt", "loose", "loose");
        var listing = await _environment.GitAsync(repository, "cat-file", "--batch-all-objects", "--batch-check=%(objectname)");
        var shas = listing.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains(loose, shas);
        var absent = new string('0', ObjectId.HexLength);
        string[] requested = [.. shas, absent];
        new Random(3).Shuffle(requested);
        var database = await OpenAsync(repository);
        using var many = database.OpenSession();
        using var single = database.OpenSession();

        var objects = many.TryReadMany(requested);

        Assert.Equal(requested.Length, objects.Length);
        for (var i = 0; i < requested.Length; i++)
        {
            if (requested[i] == absent)
            {
                Assert.Null(objects[i]);
                continue;
            }
            Assert.True(single.TryRead(requested[i], out var expected));
            var actual = Assert.IsType<GitObject>(objects[i]);
            Assert.Equal(expected.Type, actual.Type);
            Assert.True(expected.Content.Span.SequenceEqual(actual.Content.Span));
        }
    }

    [Fact]
    public async Task Reading_many_caches_a_full_delta_base()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 40);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");
        var database = await OpenAsync(repository);
        using var probe = database.OpenSession();
        Assert.True(probe.TryRead(await _environment.GitAsync(repository, "rev-parse", "HEAD"), out _));
        var pack = Assert.Single(probe.Packs);
        var entry = -1;
        PackEntryHeader header = default!;
        for (var i = 0; i < pack.Index.Count && entry < 0; i++)
        {
            header = pack.ReadHeader(pack.Index.OffsetAt(i));
            if (header.Kind == PackEntryKind.OffsetDelta && !pack.ReadHeader(header.BaseOffset).IsDelta)
                entry = i;
        }
        Assert.True(entry >= 0);
        using var fresh = database.OpenSession();

        Assert.NotNull(Assert.Single(fresh.TryReadMany([ObjectId.ToHex(pack.Index.Name(entry))])));

        Assert.True(fresh.Cache.TryGet(Assert.Single(fresh.Packs), header.BaseOffset, out _, out _));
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

    [Fact]
    public async Task A_pack_that_cannot_be_opened_reads_as_missing_until_it_can()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        var packPath = Path.ChangeExtension(Assert.Single(ObjectFixtures.IndexPaths(repository)), ".pack");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        File.Move(packPath, packPath + ".away");
        // Opening a directory as a file is denied on every platform, which surfaces as UnauthorizedAccessException.
        Directory.CreateDirectory(packPath);
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.False(session.TryRead(head, out _));

        Directory.Delete(packPath);
        File.Move(packPath + ".away", packPath);
        Assert.True(session.TryRead(head, out var commit));
        Assert.Equal(GitObjectType.Commit, commit.Type);
    }

    [Theory]
    [InlineData(".pack")]
    [InlineData(".idx")]
    public async Task A_pack_file_locked_by_another_process_reads_as_missing_until_it_is_released(string extension)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses an open that conflicts with FileShare.None.");
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        var locked = Path.ChangeExtension(Assert.Single(ObjectFixtures.IndexPaths(repository)), extension);
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        using var session = (await OpenAsync(repository)).OpenSession();

        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(session.TryRead(head, out _));

        Assert.True(session.TryRead(head, out var commit));
        Assert.Equal(GitObjectType.Commit, commit.Type);
    }

    [Fact]
    public async Task A_reference_delta_cycle_is_invalid_data_instead_of_looping()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = Enumerable.Repeat((byte)0x11, ObjectId.Length).ToArray();
        var second = Enumerable.Repeat((byte)0x22, ObjectId.Length).ToArray();
        // Each entry is a reference delta against the other; the delta bytes are never applied.
        byte[] emptyDelta = [0, 0];
        WritePack(
            ObjectFixtures.PackDirectory(repository),
            (first, ReferenceDeltaEntry(second, emptyDelta)),
            (second, ReferenceDeltaEntry(first, emptyDelta))
        );
        using var session = (await OpenAsync(repository)).OpenSession();

        var failure = Assert.Throws<InvalidDataException>(() => session.TryRead(ObjectId.ToHex(first), out _));

        Assert.Contains("longer than", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reference_delta_resolves_against_a_loose_base()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseFile = Path.Combine(_environment.Root, "base.txt");
        await File.WriteAllTextAsync(baseFile, "hello base\n");
        var baseHex = await _environment.GitAsync(repository, "hash-object", "-w", baseFile);
        // Copy the 11 base bytes, then insert "!": base size 11, result size 12.
        byte[] delta = [11, 12, 0x90, 11, 1, (byte)'!'];
        byte[] result = "hello base\n!"u8.ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes($"blob {result.Length}\0"));
        hash.AppendData(result);
        var resultId = hash.GetHashAndReset();
        WritePack(ObjectFixtures.PackDirectory(repository), (resultId, ReferenceDeltaEntry(ObjectId.Parse(baseHex), delta)));
        var database = await OpenAsync(repository);

        using (var session = database.OpenSession())
        {
            Assert.True(session.TryRead(ObjectId.ToHex(resultId), out var blob));
            Assert.Equal(GitObjectType.Blob, blob.Type);
            Assert.True(blob.Content.Span.SequenceEqual(result));
        }

        var baseObject = Path.Combine(repository, ".git", "objects", baseHex[..2], baseHex[2..]);
        File.SetAttributes(baseObject, FileAttributes.Normal);
        File.Delete(baseObject);
        using var withoutBase = database.OpenSession();
        Assert.Throws<InvalidDataException>(() => withoutBase.TryRead(ObjectId.ToHex(resultId), out _));
    }

    private static byte[] Compress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(data);
        return output.ToArray();
    }

    private static byte[] ReferenceDeltaEntry(byte[] baseId, byte[] delta)
    {
        using var entry = new MemoryStream();
        WriteEntryHeader(entry, type: 7, delta.Length);
        entry.Write(baseId);
        entry.Write(Compress(delta));
        return entry.ToArray();
    }

    private static byte[] BlobEntry(byte[] content)
    {
        using var entry = new MemoryStream();
        WriteEntryHeader(entry, type: 3, content.Length);
        entry.Write(Compress(content));
        return entry.ToArray();
    }

    // The type goes in bits 4-6, then the size: four bits in the first byte, seven in each continuation.
    private static void WriteEntryHeader(MemoryStream entry, int type, int size)
    {
        var first = (byte)((type << 4) | (size & 0x0F));
        size >>= 4;
        entry.WriteByte(size > 0 ? (byte)(first | 0x80) : first);
        while (size > 0)
        {
            var next = (byte)(size & 0x7F);
            size >>= 7;
            entry.WriteByte(size > 0 ? (byte)(next | 0x80) : next);
        }
    }

    private static byte[] BlobId(byte[] content)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes($"blob {content.Length}\0"));
        hash.AppendData(content);
        return hash.GetHashAndReset();
    }

    private static void AssertReadManyMatchesReadAlone(ObjectReadSession single, IReadOnlyList<string> shas, GitObject?[] objects)
    {
        Assert.Equal(shas.Count, objects.Length);
        for (var i = 0; i < shas.Count; i++)
        {
            Assert.True(single.TryRead(shas[i], out var expected));
            var actual = Assert.IsType<GitObject>(objects[i]);
            Assert.Equal(expected.Type, actual.Type);
            Assert.True(expected.Content.Span.SequenceEqual(actual.Content.Span));
        }
    }

    // A version 2 pack and index holding the given entries, with correct checksums so both open cleanly.
    private static void WritePack(string packDirectory, params (byte[] Id, byte[] Entry)[] entries)
    {
        using var pack = new MemoryStream();
        pack.Write("PACK"u8);
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(word, 2);
        pack.Write(word);
        BinaryPrimitives.WriteUInt32BigEndian(word, (uint)entries.Length);
        pack.Write(word);
        var offsets = new List<(byte[] Id, uint Offset)>();
        foreach (var (id, entry) in entries)
        {
            offsets.Add((id, (uint)pack.Length));
            pack.Write(entry);
        }
        var packChecksum = Sha1(pack.ToArray());
        pack.Write(packChecksum);

        var sorted = offsets
            .OrderBy(entry => entry.Id, Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b)))
            .ToList();
        using var index = new MemoryStream();
        index.Write([0xFF, 0x74, 0x4F, 0x63]);
        BinaryPrimitives.WriteUInt32BigEndian(word, 2);
        index.Write(word);
        for (var bucket = 0; bucket < 256; bucket++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(word, (uint)sorted.Count(entry => entry.Id[0] <= bucket));
            index.Write(word);
        }
        foreach (var (id, _) in sorted)
            index.Write(id);
        // The per-entry CRC-32 values are not read, so zeros will do.
        foreach (var _ in sorted)
            index.Write(new byte[4]);
        foreach (var (_, offset) in sorted)
        {
            BinaryPrimitives.WriteUInt32BigEndian(word, offset);
            index.Write(word);
        }
        index.Write(packChecksum);
        index.Write(Sha1(index.ToArray()));

        File.WriteAllBytes(Path.Combine(packDirectory, "pack-handmade.pack"), pack.ToArray());
        File.WriteAllBytes(Path.Combine(packDirectory, "pack-handmade.idx"), index.ToArray());
    }

    private static byte[] Sha1(byte[] data)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(data);
        return hash.GetHashAndReset();
    }

    [Fact]
    public async Task A_session_reads_a_good_object_after_a_read_that_failed_on_a_delta_cycle()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = Enumerable.Repeat((byte)0x11, ObjectId.Length).ToArray();
        var second = Enumerable.Repeat((byte)0x22, ObjectId.Length).ToArray();
        byte[] emptyDelta = [0, 0];
        byte[] content = "hello pack\n"u8.ToArray();
        var good = BlobId(content);
        WritePack(
            ObjectFixtures.PackDirectory(repository),
            (first, ReferenceDeltaEntry(second, emptyDelta)),
            (second, ReferenceDeltaEntry(first, emptyDelta)),
            (good, BlobEntry(content))
        );
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Throws<InvalidDataException>(() => session.TryRead(ObjectId.ToHex(first), out _));

        Assert.True(session.TryRead(ObjectId.ToHex(good), out var blob));
        Assert.Equal(GitObjectType.Blob, blob.Type);
        Assert.True(blob.Content.Span.SequenceEqual(content));
    }

    [Fact]
    public async Task A_pack_index_that_changed_or_vanished_is_not_served_from_the_parsed_cache()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 2);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var larger = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "larger", revisions: 6);
        await _environment.GitAsync(larger, "repack", "-adfq");
        var largerPath = Assert.Single(ObjectFixtures.IndexPaths(larger));
        var database = await OpenAsync(repository);
        File.SetAttributes(indexPath, FileAttributes.Normal);
        var cached = database.ReadPackIndex(indexPath);
        Assert.Same(cached, database.ReadPackIndex(indexPath));

        var touched = File.GetLastWriteTimeUtc(indexPath).AddMinutes(1);
        File.SetLastWriteTimeUtc(indexPath, touched);
        var reparsed = database.ReadPackIndex(indexPath);

        Assert.NotSame(cached, reparsed);
        Assert.Same(reparsed, database.ReadPackIndex(indexPath));

        File.Copy(largerPath, indexPath, overwrite: true);
        File.SetAttributes(indexPath, FileAttributes.Normal);
        File.SetLastWriteTimeUtc(indexPath, touched);
        var replaced = database.ReadPackIndex(indexPath);

        Assert.NotSame(reparsed, replaced);
        Assert.True(replaced.Count > cached.Count);

        File.Delete(indexPath);
        Assert.Throws<FileNotFoundException>(() => database.ReadPackIndex(indexPath));
    }

    [Fact]
    public async Task Reading_many_objects_resolves_reference_delta_bases()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 40);
        await _environment.GitAsync(
            repository,
            "-c",
            "repack.useDeltaBaseOffset=false",
            "repack",
            "-adfq",
            "--depth=50",
            "--window=250"
        );
        var shas = await CatFileOracle.ListAllAsync(_environment, repository);
        var database = await OpenAsync(repository);
        using var many = database.OpenSession();
        using var single = database.OpenSession();

        var objects = many.TryReadMany(shas);

        AssertReadManyMatchesReadAlone(single, shas, objects);
        Assert.True(CountEntries(many, (_, header) => header.Kind == PackEntryKind.ReferenceDelta) > 0);
        Assert.Equal(0, CountEntries(many, (_, header) => header.Kind == PackEntryKind.OffsetDelta));
    }

    [Fact]
    public async Task An_entry_over_the_run_limit_is_read_on_its_own_among_small_neighbours()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var content = new byte[4 * 1024 * 1024 + 4096];
        new Random(5).NextBytes(content);
        await File.WriteAllBytesAsync(Path.Combine(repository, "huge.bin"), content);
        await _environment.GitAsync(repository, "add", "huge.bin");
        await _environment.CommitFileAsync(repository, "readme.txt", "small", "one");
        await _environment.CommitFileAsync(repository, "readme.txt", "smaller", "two");
        await _environment.GitAsync(repository, "repack", "-adfq");
        var huge = await _environment.GitAsync(repository, "rev-parse", ":huge.bin");
        var shas = await CatFileOracle.ListAllAsync(_environment, repository);
        var database = await OpenAsync(repository);
        using var alone = database.OpenSession();
        using var many = database.OpenSession();
        using var single = database.OpenSession();

        var lone = alone.TryReadMany([huge]);
        var objects = many.TryReadMany(shas);

        Assert.False(alone.HasReadRunForTest);
        AssertReadManyMatchesReadAlone(single, [huge], lone);
        Assert.True(many.HasReadRunForTest);
        AssertReadManyMatchesReadAlone(single, shas, objects);
    }

    [Fact]
    public async Task Reading_many_objects_answers_a_repeated_id_in_each_position()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var shas = await CatFileOracle.ListAllAsync(_environment, repository);
        string[] requested = [shas[0], shas[^1], shas[0]];
        var database = await OpenAsync(repository);
        using var many = database.OpenSession();
        using var single = database.OpenSession();

        var objects = many.TryReadMany(requested);

        AssertReadManyMatchesReadAlone(single, requested, objects);
    }

    [Fact]
    public async Task Reading_many_objects_finds_one_a_repack_moved_into_a_pack_the_session_has_not_opened()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var database = await OpenAsync(repository);
        using var many = database.OpenSession();
        Assert.True(many.TryRead(head, out _));
        Assert.Single(many.Packs);
        var later = await _environment.CommitFileAsync(repository, "later.txt", "later", "later");
        await _environment.GitAsync(repository, "repack", "-q");
        await _environment.GitAsync(repository, "prune-packed");
        Assert.False(File.Exists(Path.Combine(repository, ".git", "objects", later[..2], later[2..])));
        string[] requested = [later, head];
        using var single = database.OpenSession();

        var objects = many.TryReadMany(requested);

        AssertReadManyMatchesReadAlone(single, requested, objects);
        Assert.Equal(2, many.Packs.Count);
    }

    [Fact]
    public async Task An_offset_the_pack_index_does_not_list_is_read_on_its_own()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "-c", "pack.writeReverseIndex=false", "repack", "-adfq");
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        var expected = await CatFileOracle.ReadAllAsync(_environment, repository);
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        string sha;
        long unlisted;
        int count;
        using (var pack = PackFile.TryOpen(indexPath)!)
        {
            count = pack.Index.Count;
            sha = ObjectId.ToHex(pack.Index.Name(0));
            unlisted = pack.Index.OffsetAt(0);
            Assert.True(pack.Index.TryGetEntryEnd(unlisted, pack.DataEnd, out _));
        }
        // Entry 0 takes entry 1's offset, so the multi-pack-index still names an offset this index no longer lists; the
        // checksum is recomputed so the index still opens.
        Patch(
            indexPath,
            bytes =>
            {
                var offsets = 8 + 256 * 4 + count * 24;
                bytes.AsSpan(offsets + 4, 4).CopyTo(bytes.AsSpan(offsets, 4));
                using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
                sha1.AppendData(bytes.AsSpan(0, bytes.Length - 20));
                sha1.GetHashAndReset(bytes.AsSpan(bytes.Length - 20));
            }
        );
        using var session = (await OpenAsync(repository)).OpenSession();

        var read = Assert.IsType<GitObject>(Assert.Single(session.TryReadMany([sha])));

        Assert.Equal(expected[sha].Type, read.Type);
        Assert.True(expected[sha].Content.Span.SequenceEqual(read.Content.Span));
        var covered = Assert.Single(session.Packs);
        Assert.False(covered.Index.TryGetEntryEnd(unlisted, covered.DataEnd, out _));
        Assert.False(session.HasReadRunForTest);
    }

    [Fact]
    public async Task Neighbouring_entries_are_read_in_one_run()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 40);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");
        var shas = await CatFileOracle.ListAllAsync(_environment, repository);
        Assert.True(shas.Count > 50);
        var database = await OpenAsync(repository);
        using var many = database.OpenSession();
        using var single = database.OpenSession();

        var objects = many.TryReadMany(shas);

        AssertReadManyMatchesReadAlone(single, shas, objects);
        Assert.Equal(1, many.ReadRunCountForTest);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(-1, false)]
    public async Task A_pack_is_sorted_for_entry_ends_only_when_its_count_is_within_the_sorted_offsets_limit(
        int limitFromCount,
        bool sorts
    )
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 40);
        await _environment.GitAsync(
            repository,
            "-c",
            "pack.writeReverseIndex=false",
            "repack",
            "-adfq",
            "--depth=50",
            "--window=250"
        );
        Assert.Empty(Directory.GetFiles(ObjectFixtures.PackDirectory(repository), "*.rev"));
        var shas = await CatFileOracle.ListAllAsync(_environment, repository);
        int count;
        using (var probe = PackFile.TryOpen(Assert.Single(ObjectFixtures.IndexPaths(repository)))!)
            count = probe.Index.Count;
        var database = await OpenAsync(repository);
        using var many = database.OpenSession();
        using var single = database.OpenSession();
        many.SortedOffsetsLimit = count + limitFromCount;

        var objects = many.TryReadMany(shas);

        AssertReadManyMatchesReadAlone(single, shas, objects);
        Assert.Equal(sorts, Assert.Single(many.Packs).Index.HasSortedOffsetsForTest);
    }

    public void Dispose() => _environment.Dispose();
}
