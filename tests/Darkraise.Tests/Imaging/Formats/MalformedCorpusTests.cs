using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;
using EngineCrc32 = Darkraise.IO.Crc32;

namespace Darkraise.Imaging.Tests.Formats;

// The NFR-10 malformed corpus (doc 10 §hardening): a registered, on-disk catalogue of hostile .dfp
// containers, each proven to reject through the real DocumentManager.OpenAsync entry point — the full
// probe -> async open -> threadpool-read pipeline a real caller uses, not the lower-level DfpReader.ReadAsync
// the container unit tests (DfpRoundTripTests) exercise directly. Every fixture is built procedurally by
// the generators at the bottom of this file, and every zip entry's LastWriteTime is pinned to a fixed
// epoch (see WriteEntry), so regenerating a fixture from an unchanged builder reproduces the committed
// bytes exactly. Fixtures are committed to git and NEVER generated as a side effect of running this
// suite (see RegenerateFixtures_Manual) — MalformedFixtures, ResolveFixture, and the completeness gate
// below all read only what a real checkout actually has on disk.
public sealed class MalformedCorpusTests
{
    private const string CorpusAssetId = "corpus.malformed";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    // ---- the corpus-driven suite --------------------------------------------------------------------------

    public static IEnumerable<object[]> MalformedFixtures()
    {
        var assets = VerificationAssets.Locate();
        var asset = assets.Register.ById(CorpusAssetId);
        int slash = asset.PathGlob.LastIndexOf('/');
        string subdir = slash < 0 ? "" : asset.PathGlob[..slash];
        string pattern = slash < 0 ? asset.PathGlob : asset.PathGlob[(slash + 1)..];
        string dir = Path.Combine(assets.Root, subdir);

        // No fixture generation here. A MemberData source runs at test-DISCOVERY time — even under
        // --list-tests, before any test executes — so creating files as a side effect here would let a
        // missing or partially-committed corpus silently regenerate itself instead of tripping the
        // completeness checks below. If the directory itself is gone, report zero fixtures rather than
        // letting Directory.EnumerateFiles throw, so MalformedFixtures_CorpusIsNotVacuous fails on a
        // clear count mismatch instead of an unhandled exception.
        if (!Directory.Exists(dir))
            yield break;

        var files = new List<string>(Directory.EnumerateFiles(dir, pattern));
        files.Sort(StringComparer.Ordinal);
        foreach (var file in files)
            yield return [Path.GetFileName(file), file];
    }

    // Guards against the test-vacuity trap: a MemberData source that silently resolves to zero fixtures
    // would make the [Theory] below pass vacuously (green, asserting nothing). Asserting the exact
    // expected set fails loudly instead if the corpus is empty, partially generated, or misregistered.
    [Fact]
    public void MalformedFixtures_CorpusIsNotVacuous()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in MalformedFixtures())
            names.Add((string)row[0]);

        Assert.Equal(6, names.Count);
        foreach (
            var expected in new[]
            {
                "tile-inflate-overshoot.dfp",
                "absurd-dimensions.dfp",
                "truncated-manifest.dfp",
                "absurd-layer-count.dfp",
                "manifest-declares-oversized.dfp",
                "mimetype-declares-undersized.dfp",
            }
        )
            Assert.Contains(expected, names);
    }

    [Theory]
    [MemberData(nameof(MalformedFixtures))]
    public async Task Fixture_OpenAsync_RejectsAsTypedFileFormatException(string name, string path)
    {
        _ = name; // carried only so the theory's display name identifies the failing fixture
        await AssertRejectedAsync(path);
    }

    // The same real-registry check `build/verify-register.ps1` performs via `dfverify check-register`
    // (AssetRegister.CheckCompleteness) — this cannot run in a worktree (dfverify needs Darkraise), so this
    // unit test is the equivalent gate, proving corpus.malformed's glob matches real committed files.
    [Fact]
    public void CorpusMalformed_RegisteredAsset_PassesCompletenessGate()
    {
        var assets = VerificationAssets.Locate();
        var result = assets.Register.CheckCompleteness(assets.Root);
        Assert.True(result.Ok, string.Join("; ", result.Problems));
    }

    // ---- dedicated per-fixture proofs (typed exception + the specific guard message + memory bound) -------

    [Fact]
    public async Task TileInflateOvershootsFixedBuffer_RejectedBySinkSizeGuard_PoolStaysAtBaseline()
    {
        string path = ResolveFixture("tile-inflate-overshoot.dfp");
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAnyAsync<FileFormatException>(() =>
            engine.Documents.OpenAsync(path, ct: Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct)
        );
        Assert.Contains("bomb", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, engine.Store.Pool.ResidentBytes); // nothing survives the reject path
    }

    [Fact]
    public async Task AbsurdDimensions_ExceedsMaxAxisPixels_RejectedBeforeAllocation()
    {
        string path = ResolveFixture("absurd-dimensions.dfp");
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAnyAsync<FileFormatException>(() =>
            engine.Documents.OpenAsync(path, ct: Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct)
        );
        // "dimensions" pins DocumentLimits.CheckDimensions's own wording; unlike "exceed" it does not
        // also match ReadCapped's "'{what}' exceeds the {cap}-byte cap." message.
        Assert.Contains("dimensions", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
    }

    [Fact]
    public async Task TruncatedManifest_IncompleteJson_RejectedAsTypedMalformed()
    {
        string path = ResolveFixture("truncated-manifest.dfp");
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAnyAsync<FileFormatException>(() =>
            engine.Documents.OpenAsync(path, ct: Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct)
        );
        Assert.Contains("json", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
    }

    [Fact]
    public async Task AbsurdLayerCount_ExceedsMaxLayers_RejectedBeforeTreeBuild()
    {
        string path = ResolveFixture("absurd-layer-count.dfp");
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAnyAsync<FileFormatException>(() =>
            engine.Documents.OpenAsync(path, ct: Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct)
        );
        Assert.Contains("layer count", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
    }

    // DfpReader.cs:150 — the declared-size reject: ZipArchiveEntry.Length is the central directory's
    // attacker-controlled uncompressed-size field, checked before manifest.json is ever opened or
    // decompressed. A real 64 MB+ manifest would make this fixture hundreds of KB even fully compressed
    // (Deflate can't beat roughly 100:1 on a solid run), so instead of an honestly huge file, this models
    // the hostile case the guard actually defends against: a tiny real entry whose central-directory
    // record lies about being huge.
    [Fact]
    public async Task ManifestDeclaresOversized_RejectedByDeclaredSizeGuard_BeforeDecompression()
    {
        string path = ResolveFixture("manifest-declares-oversized.dfp");
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAnyAsync<FileFormatException>(() =>
            engine.Documents.OpenAsync(path, ct: Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct)
        );
        Assert.Contains("declares", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("manifest.json", ex.Message, StringComparison.Ordinal);
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
    }

    // The mimetype entry is Stored and declares fewer bytes than it holds. Which check rejects it depends on
    // the runtime: up to .NET 10.0.15 the zip stream returned the whole entry, so ReadCapped's 256-byte
    // overshoot bound fired ("'mimetype' exceeds ..."); from 10.0.16 the runtime cuts a Stored entry at its
    // declared size, so the short read fails the mimetype content check instead ("unexpected mimetype
    // content"). Either way the open is rejected with nothing resident, which is what this test pins. The
    // name records the 10.0.15 path; the overshoot guard itself is pinned runtime-independently by
    // ReadCapped_RefusesAStreamThatProducesMoreThanTheCap below.
    [Fact]
    public async Task MimetypeDeclaresUndersized_RejectedByReadCappedOvershootGuard()
    {
        string path = ResolveFixture("mimetype-declares-undersized.dfp");
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAnyAsync<FileFormatException>(() =>
            engine.Documents.OpenAsync(path, ct: Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct)
        );
        Assert.Contains("mimetype", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
    }

    [Fact]
    public void ReadCapped_RefusesAStreamThatProducesMoreThanTheCap()
    {
        using var source = new OneChunkThenThrowStream(64 * 1024);

        var ex = Assert.Throws<MalformedFileException>(() => DfpReader.ReadCapped(source, 256, "mimetype"));

        Assert.Equal("'mimetype' exceeds the 256-byte cap.", ex.Message);
        Assert.Equal(1, source.ReadCalls);
    }

    // ---- shared assertion -----------------------------------------------------------------------------------

    // Bounded per NFR-10: a fixture that would hang forever must not hang the test. WaitAsync races a timer
    // alongside the real open, so a stall surfaces as a TimeoutException (an assertion failure, since it is
    // not a FileFormatException) rather than as a wedged test run.
    private static async Task AssertRejectedAsync(string path)
    {
        await using var engine = NewEngine();
        await Assert.ThrowsAnyAsync<FileFormatException>(() =>
            engine.Documents.OpenAsync(path, ct: Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct)
        );
    }

    private static string ResolveFixture(string fileName) => VerificationAssets.Locate().Resolve(CorpusAssetId, fileName);

    // ---- fixture generation ----------------------------------------------------------------------------------
    //
    // Every fixture is built procedurally (not hand-authored) so its hostile shape is auditable from this
    // file alone. Regeneration is deliberately manual (see RegenerateFixtures_Manual immediately below) —
    // nothing in the corpus-driven suite above calls these builders.

    // Deliberately NOT a test: no [Fact], so it is never discovered, never runs, and never counts as a
    // skip — the automated suite reads only the committed fixtures. To intentionally rewrite the committed
    // corpus after changing a builder below, add a temporary [Fact] on your own machine, run this one
    // method, inspect/diff the results, then remove the [Fact] before committing.
    private static void RegenerateFixtures_Manual()
    {
        var assets = VerificationAssets.Locate();
        var asset = assets.Register.ById(CorpusAssetId);
        int slash = asset.PathGlob.LastIndexOf('/');
        string dir = Path.Combine(assets.Root, asset.PathGlob[..slash]);
        Directory.CreateDirectory(dir);

        File.WriteAllBytes(Path.Combine(dir, "tile-inflate-overshoot.dfp"), BuildTileInflateOvershootBytes());
        File.WriteAllBytes(Path.Combine(dir, "absurd-dimensions.dfp"), BuildAbsurdDimensionsBytes());
        File.WriteAllBytes(Path.Combine(dir, "truncated-manifest.dfp"), BuildTruncatedManifestBytes());
        File.WriteAllBytes(Path.Combine(dir, "absurd-layer-count.dfp"), BuildAbsurdLayerCountBytes());
        File.WriteAllBytes(Path.Combine(dir, "manifest-declares-oversized.dfp"), BuildManifestDeclaresOversizedBytes());
        File.WriteAllBytes(Path.Combine(dir, "mimetype-declares-undersized.dfp"), BuildMimetypeDeclaresUndersizedBytes());
    }

    // A sink-size bound, not ratio-based bomb detection: DeflateTileCodec's guard
    // (`inflate.ReadByte() != -1`) fires because the tile decodes into a FIXED BytesPerTile buffer, and
    // anything left over after filling it is rejected regardless of the compressed:decompressed ratio
    // that produced it. This fixture overshoots TileFormat.Alpha8's 65,536-byte buffer by only 8,192
    // bytes — a modest ratio, not a multi-gigabyte payload — but the guard's behavior is identical for an
    // 8 KB overshoot and a 4 GB one, since it bounds the SINK, not the ratio. That equivalence is what
    // makes this a faithful proof of memory-boundedness despite the modest size, and it is currently the
    // only test anywhere covering this guard. The crc32 is computed over the real stored bytes, so the
    // container passes the crc check and reaches the codec's fixed-buffer decode. An all-zero payload
    // compresses to a few hundred bytes on disk while still declaring/decoding to ~73 KB.
    private static byte[] BuildTileInflateOvershootBytes()
    {
        int bytesPerTile = TileFormat.Alpha8.BytesPerTile;
        byte[] compressed = DeflateAllZeros(bytesPerTile + 8192);
        uint crc = EngineCrc32.Compute(compressed);

        var manifest = new DfpManifest
        {
            Canvas = new DfpCanvas(256, 256, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
            },
            AlphaChannels = ImmutableArray.Create(new DfpAlphaChannelDto(1, "Overshoot", SurfaceId: 0)),
            TileMap = new DfpTileMap(
                ImmutableArray.Create(new DfpTileEntry(0, 0, 0, "Deflate", 0, 0, compressed.Length, crc, 0))
            ),
        };
        return BuildContainer(manifest, tiles: [("tiles/000001.bin", compressed)]);
    }

    private static byte[] DeflateAllZeros(int decodedLength)
    {
        using var ms = new MemoryStream();
        using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(new byte[decodedLength]);
        return ms.ToArray();
    }

    // The brief's literal example: a canvas one axis-step past DocumentLimits.MaxAxisPixels (32,768),
    // rejected by DocumentLimits.CheckDimensions before any tile or layer work starts.
    private static byte[] BuildAbsurdDimensionsBytes()
    {
        var manifest = new DfpManifest
        {
            Canvas = new DfpCanvas(40_000, 40_000, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
            },
            TileMap = new DfpTileMap(ImmutableArray<DfpTileEntry>.Empty),
        };
        return BuildContainer(manifest);
    }

    // A real, validly-serialized manifest cut at the halfway byte: models an interrupted write rather than
    // hand-typed garbage (DfpRoundTripTests.Read_RejectsMalformedManifestJson already covers the latter).
    private static byte[] BuildTruncatedManifestBytes()
    {
        var manifest = new DfpManifest
        {
            Canvas = new DfpCanvas(64, 64, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
            },
            TileMap = new DfpTileMap(ImmutableArray<DfpTileEntry>.Empty),
        };
        byte[] full = JsonSerializer.SerializeToUtf8Bytes(manifest, DfpJsonContext.Default.DfpManifest);
        byte[] truncated = full[..(full.Length / 2)];
        return BuildContainer(manifest: null, rawManifestBytes: truncated);
    }

    // Several times DocumentLimits.MaxLayers (1,000) worth of childless sibling groups under the root: well
    // past "one over the cap" (already covered by
    // DfpRoundTripTests.Read_RejectsManifestOneNodeOverMaxLayers) and closer to what a genuinely hostile
    // generator would produce.
    private static byte[] BuildAbsurdLayerCountBytes()
    {
        int totalNodes = DocumentLimits.MaxLayers * 5;
        var children = ImmutableArray.CreateBuilder<DfpNodeDto>(totalNodes - 1);
        for (int i = 0; i < totalNodes - 1; i++)
            children.Add(
                new DfpGroupDto
                {
                    Id = (uint)(i + 1),
                    Name = $"n{i}",
                    BlendMode = "Normal",
                }
            );

        var manifest = new DfpManifest
        {
            Canvas = new DfpCanvas(64, 64, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
                Children = children.ToImmutable(),
            },
            TileMap = new DfpTileMap(ImmutableArray<DfpTileEntry>.Empty),
        };
        return BuildContainer(manifest);
    }

    // A tiny real "manifest.json" entry whose central-directory record is forged to declare far more than
    // FormatCaps.ManifestBytes. DfpReader.ReadEntryCapped rejects on entry.Length alone (DfpReader.cs:150)
    // before ever calling entry.Open() — this is the attacker-controlled field the reader's own comment
    // warns about, exercised directly rather than via an honestly-huge (and much larger on disk) manifest.
    private static byte[] BuildManifestDeclaresOversizedBytes()
    {
        byte[] container = BuildContainer(manifest: null, rawManifestBytes: new byte[256]);
        return ForgeEntryDeclaredSize(container, "manifest.json", lie: (uint)(FormatCaps.ManifestBytes + 1024));
    }

    // The inverse lie: the "mimetype" entry's real content (300 bytes) genuinely exceeds DfpReader's
    // private 256-byte MimetypeCapBytes cap, but its central-directory record is forged down to 64 bytes
    // — small enough to slip past the declared-size check (DfpReader.cs:150) so the read actually reaches
    // ReadCapped, whose overshoot bound (DfpReader.cs:177) is the one that must fire. No manifest.json is
    // written at all; the mimetype check runs first, so the container never needs one to prove this.
    private static byte[] BuildMimetypeDeclaresUndersizedBytes()
    {
        byte[] realMimetype = new byte[300];
        "application/x-darkfoto"u8.CopyTo(realMimetype);

        byte[] container = BuildContainer(manifest: null, mimetypeBytes: realMimetype);
        return ForgeEntryDeclaredSize(container, "mimetype", lie: 64);
    }

    // Patches ONLY the central directory's declared uncompressed-size field for the named entry (the
    // same field ZipArchiveEntry.Length reads, and the same field .NET's own Deflate reader bounds its
    // output at — leaving the local file header alone is sufficient; ZipArchive does not cross-validate
    // the two). This directly forges the one field DfpReader.cs:141's comment calls out as
    // attacker-controlled, in either direction: a bigger lie trips the declared-size reject before any
    // read; a smaller lie passes that check but lets ReadCapped's own overshoot bound catch the real
    // byte count once reading actually starts.
    private static byte[] ForgeEntryDeclaredSize(byte[] zip, string entryName, uint lie)
    {
        byte[] forged = (byte[])zip.Clone();
        byte[] nameBytes = Encoding.ASCII.GetBytes(entryName);
        for (int i = 0; i + 30 <= forged.Length; i++)
        {
            if (BitConverter.ToUInt32(forged, i) != 0x02014B50u) // central directory file header
                continue;
            int nameAt = i + 46;
            int sizeAt = i + 24; // uncompressed-size field
            if (nameAt + nameBytes.Length > forged.Length)
                continue;
            if (!forged.AsSpan(nameAt, nameBytes.Length).SequenceEqual(nameBytes))
                continue;
            BitConverter.TryWriteBytes(forged.AsSpan(sizeAt, 4), lie);
        }
        return forged;
    }

    private static byte[] BuildContainer(
        DfpManifest? manifest,
        byte[]? rawManifestBytes = null,
        (string Name, byte[] Bytes)[]? tiles = null,
        byte[]? mimetypeBytes = null
    )
    {
        byte[]? json =
            rawManifestBytes
            ?? (manifest is null ? null : JsonSerializer.SerializeToUtf8Bytes(manifest, DfpJsonContext.Default.DfpManifest));

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(zip, "mimetype", mimetypeBytes ?? "application/x-darkfoto"u8.ToArray(), CompressionLevel.NoCompression);
            if (json is not null)
                WriteEntry(zip, "manifest.json", json, CompressionLevel.Optimal);
            if (tiles is not null)
                foreach (var (name, bytes) in tiles)
                    WriteEntry(zip, name, bytes, CompressionLevel.NoCompression);
        }
        return ms.ToArray();
    }

    // ZipArchive.CreateEntry stamps LastWriteTime = DateTimeOffset.Now by default, which would make every
    // regenerated fixture differ byte-for-byte from the committed blob even when the builder that
    // produced it is unchanged. Pinning it to a fixed epoch makes regeneration reproducible.
    private static readonly DateTimeOffset FixedEntryTimestamp = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static void WriteEntry(ZipArchive zip, string name, byte[] bytes, CompressionLevel level)
    {
        var entry = zip.CreateEntry(name, level);
        entry.LastWriteTime = FixedEntryTimestamp;
        using var stream = entry.Open();
        stream.Write(bytes);
    }

    private sealed class OneChunkThenThrowStream(int firstChunkBytes) : Stream
    {
        public int ReadCalls { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ReadCalls++;
            if (ReadCalls > 1)
                throw new InvalidOperationException("read past the cap");
            int n = Math.Min(count, firstChunkBytes);
            Array.Clear(buffer, offset, n);
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
