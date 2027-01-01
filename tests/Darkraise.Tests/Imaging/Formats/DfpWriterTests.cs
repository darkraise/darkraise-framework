using System.Collections.Immutable;
using System.IO.Compression;
using System.Text.Json;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Xunit;
using Crc32 = Darkraise.Imaging.Testing.Crc32;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DfpWriterTests
{
    private const int CompressionMethodStored = 0;
    private const int CompressionMethodDeflate = 8;

    // ZipArchiveEntry exposes no raw compression-method field; for entries whose CompressionLevel this writer
    // controls, STORED is exactly the case where the compressed size equals the uncompressed size.
    private static int RawMethod(ZipArchiveEntry e) =>
        e.CompressedLength == e.Length ? CompressionMethodStored : CompressionMethodDeflate;

    private static DfpWriter NewWriter(TileStore store) => new(store, new ColorEngine(), TestEngines.Text);

    [Fact]
    public void Write_ProducesZip_WithMimetypeStoredFirst_AndExtractablePreview()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        using var ms = new MemoryStream();

        var result = NewWriter(store)
            .Write(ms, revision, new DfpSaveOptions(), unknownNodes: null, progress: null, TestContext.Current.CancellationToken);

        Assert.True(result.BytesWritten > 0);
        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        Assert.Equal("mimetype", zip.Entries[0].FullName);
        Assert.Equal(CompressionMethodStored, RawMethod(zip.Entries[0]));
        using var mime = new StreamReader(zip.GetEntry("mimetype")!.Open());
        Assert.Equal("application/x-darkfoto", mime.ReadToEnd());
        Assert.NotNull(zip.GetEntry("manifest.json"));

        using var png = zip.GetEntry("preview.png")!.Open();
        Span<byte> sig = stackalloc byte[4];
        png.ReadExactly(sig);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, sig.ToArray());
    }

    // No backend: the preview is a PNG the engine's own decoder reads back, the canvas box-downscaled to fit.
    [Fact]
    public void Write_WithoutAnyBackend_EmbedsAPreviewTheEngineDecodes()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        using var ms = new MemoryStream();

        new DfpWriter(store, new ColorEngine(), text: null).Write(
            ms,
            revision,
            new DfpSaveOptions(PreviewMaxEdge: 100),
            unknownNodes: null,
            progress: null,
            TestContext.Current.CancellationToken
        );

        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        using var entry = zip.GetEntry("preview.png")!.Open();
        using var png = new MemoryStream();
        entry.CopyTo(png);
        var sink = new MemoryPixelSink();
        TestPng.Decode(png.ToArray(), sink, TestContext.Current.CancellationToken);
        Assert.Equal(new SizeI(94, 94), sink.Size); // 1024 / 11, the smallest whole factor that fits 100
        Assert.Equal(TileFormat.Bgra8, sink.Format);
        // Layer B paints only tile (0, 0), the top-left 256 px of the canvas, which the factor-11 preview
        // shrinks to its top-left 23 px; the rest is transparent.
        byte[] painted = sink.Pixel8At(5, 5);
        Assert.Equal(0x7F, painted[3]);
        Assert.Equal(painted[0], painted[1]);
        Assert.Equal(painted[1], painted[2]);
        // Preview pixel 23 averages source 253 to 263, three of them painted, so the transparent region starts at 24.
        for (int y = 0; y < 94; y++)
        for (int x = 0; x < 94; x++)
        {
            if (x >= 24 || y >= 24)
                Assert.True(sink.Pixel8At(x, y)[3] == 0, $"preview pixel ({x}, {y}) is not transparent");
        }
    }

    [Fact]
    public void Write_EmitsEntries_InMandatedOrder()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        using var ms = new MemoryStream();

        NewWriter(store)
            .Write(ms, revision, new DfpSaveOptions(), unknownNodes: null, progress: null, TestContext.Current.CancellationToken);

        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        var names = new List<string>();
        foreach (var e in zip.Entries)
            names.Add(e.FullName);

        // profiles/ and metadata/ are absent in M1 (no embedded ICC bytes; DocumentMetadata is dormant).
        Assert.Equal(new[] { "mimetype", "manifest.json", "preview.png", "tiles/000001.bin" }, names.ToArray());
        Assert.Equal(CompressionMethodStored, RawMethod(zip.GetEntry("mimetype")!));
        Assert.Equal(CompressionMethodDeflate, RawMethod(zip.GetEntry("manifest.json")!));
        Assert.Equal(CompressionMethodStored, RawMethod(zip.GetEntry("preview.png")!));
        Assert.Equal(CompressionMethodStored, RawMethod(zip.GetEntry("tiles/000001.bin")!));
    }

    [Fact]
    public void Write_ManifestTileOffsets_ReferenceRealDeflateData_ThatDecodesToTile()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        using var ms = new MemoryStream();

        NewWriter(store)
            .Write(ms, revision, new DfpSaveOptions(), unknownNodes: null, progress: null, TestContext.Current.CancellationToken);

        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        var manifest = ReadManifest(zip);

        DfpTileEntry? nonUniform = null;
        foreach (var entry in manifest.TileMap.Entries)
            if (entry.Encoding != "Uniform")
            {
                nonUniform = entry;
                break;
            }
        Assert.NotNull(nonUniform);
        var tile = nonUniform!;

        byte[] chunk = ReadAll(zip.GetEntry($"tiles/{tile.Chunk + 1:D6}.bin")!);
        byte[] stored = chunk.AsSpan((int)tile.Offset, tile.Length).ToArray();

        // This deliberately validates the engine-STAMPED crc32 (tile.Crc32, written by ChunkCollector via
        // Darkraise.IO.Crc32.Compute(ReadOnlySpan<byte>)) against an INDEPENDENT test-local
        // reimplementation: `Crc32` here resolves to WicTestImages' same-namespace Crc32.Compute(byte[],
        // byte[]) — a same-namespace type shadows the engine's `using`-imported one — not the engine's own
        // type. That shadowing is deliberate, not a bug: it is what makes this a genuine engine-vs-
        // independent-implementation cross-check. Do NOT "fix" it by aliasing/qualifying this call to the
        // engine's Crc32 — that would compare the engine against itself and make the assertion tautological,
        // silently weakening this test. (Crc32_MatchesIeeeKnownVector in DfpRoundTripTests is what pins the
        // engine's own implementation to the IEEE 802.3 standard vector; the two tests serve different ends.)
        Assert.Equal(tile.Crc32, Crc32.Compute(stored, []));

        // Those bytes must Deflate-decode to exactly one tile — the painted fill (0x7F) round-trips.
        var format = TileFormat.Bgra8;
        var decoded = new byte[format.BytesPerTile];
        new DeflateTileCodec().Decode(stored, Enum.Parse<TileEncoding>(tile.Encoding), format, decoded);
        foreach (byte b in decoded)
            Assert.Equal(0x7F, b);
    }

    [Fact]
    public void Write_Preview_IsPng_WithLongEdgeWithinMax_AndDownscales()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        using var ms = new MemoryStream();

        NewWriter(store)
            .Write(
                ms,
                revision,
                new DfpSaveOptions(PreviewMaxEdge: 256),
                unknownNodes: null,
                progress: null,
                TestContext.Current.CancellationToken
            );

        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        byte[] png = ReadAll(zip.GetEntry("preview.png")!);
        Assert.True(IsPng(png));
        var (w, h) = PngSize(png);
        Assert.True(Math.Max(w, h) <= 256, $"preview long edge {Math.Max(w, h)} exceeds 256");
        Assert.True(w < 1024, "1024px canvas must downscale toward the 256 cap");
    }

    [Fact]
    public void Write_SidecarUnknownNode_IsReEmittedIntoManifest()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        uint rootId = revision.Root.Id.Value;

        using var raw = JsonDocument.Parse("{\"kind\":\"futureFilter\",\"id\":9001,\"marker\":\"SIDECAR_ECHO\"}");
        var unknown = new DfpUnknownDto { Id = 9001, Raw = raw.RootElement.Clone() };
        var sidecar = new DfpUnknownNodeSidecar { Entries = ImmutableArray.Create(new DfpUnknownNodeEntry(rootId, 0, unknown)) };

        using var ms = new MemoryStream();
        NewWriter(store)
            .Write(ms, revision, new DfpSaveOptions(), sidecar, progress: null, TestContext.Current.CancellationToken);

        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        var manifest = ReadManifest(zip);
        var root = Assert.IsType<DfpGroupDto>(manifest.Root);

        DfpUnknownDto? echoed = null;
        foreach (var child in root.Children)
            if (child is DfpUnknownDto u)
            {
                echoed = u;
                break;
            }
        Assert.NotNull(echoed);
        Assert.True(echoed!.Raw.TryGetProperty("marker", out var marker));
        Assert.Equal("SIDECAR_ECHO", marker.GetString());
    }

    [Fact]
    public void Write_UniformDocument_ProducesNoTilePayload()
    {
        var (store, revision) = UniformDoc(TileFormat.Bgra8, 512);
        using var ms = new MemoryStream();

        var result = NewWriter(store)
            .Write(ms, revision, new DfpSaveOptions(), unknownNodes: null, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.TilesWritten);
        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (var e in zip.Entries)
            Assert.DoesNotContain("tiles/", e.FullName);

        var manifest = ReadManifest(zip);
        Assert.NotEmpty(manifest.TileMap.Entries);
        foreach (var entry in manifest.TileMap.Entries)
            Assert.Equal("Uniform", entry.Encoding);
    }

    [Fact]
    public void Write_16BitDocument_ProducesValidZipAndPreview()
    {
        var (store, revision) = UniformDoc(TileFormat.Bgra16, 300);
        using var ms = new MemoryStream();

        var result = NewWriter(store)
            .Write(ms, revision, new DfpSaveOptions(), unknownNodes: null, progress: null, TestContext.Current.CancellationToken);

        Assert.True(result.BytesWritten > 0);
        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        Assert.True(IsPng(ReadAll(zip.GetEntry("preview.png")!)));
        var manifest = ReadManifest(zip);
        Assert.Equal("Bpc16", manifest.Canvas.ColorDepth);
    }

    [Fact]
    public void Write_EmptyDocument_ProducesValidZipAndMinimalPreview()
    {
        var (store, revision) = EmptyDoc(64);
        using var ms = new MemoryStream();

        var result = NewWriter(store)
            .Write(ms, revision, new DfpSaveOptions(), unknownNodes: null, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.TilesWritten);
        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        byte[] png = ReadAll(zip.GetEntry("preview.png")!);
        Assert.True(IsPng(png));
        var (w, h) = PngSize(png);
        Assert.True(w >= 1 && h >= 1);
    }

    [Fact]
    public void Write_ReportsProgress()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        using var ms = new MemoryStream();
        var reports = new List<OperationProgress>();
        var progress = new SynchronousProgress(reports.Add);

        NewWriter(store)
            .Write(ms, revision, new DfpSaveOptions(), unknownNodes: null, progress, TestContext.Current.CancellationToken);

        Assert.NotEmpty(reports);
    }

    [Fact]
    public void Write_DoesNotLeakCompositePool()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        using var ms = new MemoryStream();

        // The document's own painted tiles stay resident; a leak-free save adds no NET resident bytes once the
        // preview compositor is disposed (its regenerable cache releases every pool ref).
        long before = store.Pool.ResidentBytes;
        NewWriter(store)
            .Write(ms, revision, new DfpSaveOptions(), unknownNodes: null, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(before, store.Pool.ResidentBytes);
    }

    [Fact]
    public void Write_LeavesTransparentTilesOutOfTheMap()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(512, 512);
        var clear = new RasterLayer(Common(1, "clear"), TileSurface.CreateUniform(size, TileFormat.Bgra8, 0, store), default);
        var root = GroupLayer.NewRoot(size).WithChildren([clear]);
        var revision = DocumentRevision.CreateInitial(new RevisionId(0), size, 72, ColorDepth.Bpc8, ColorProfileId.SRgb, root);
        try
        {
            var manifest = ManifestOf(WriteWithFingerprint(store, revision, null));

            Assert.Single(manifest.Surfaces);
            Assert.Empty(manifest.TileMap.Entries);
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void Write_RefusesAManifestOverTheReadersCap()
    {
        var (store, revision) = UniformDoc(TileFormat.Bgra8, 512);
        try
        {
            var writer = new DfpWriter(store, new ColorEngine(), TestEngines.Text, manifestCap: 200);
            using var output = new MemoryStream();

            var ex = Assert.Throws<SaveRefusedException>(() =>
                writer.Write(output, revision, new DfpSaveOptions(), null, null, TestContext.Current.CancellationToken)
            );

            Assert.Contains("200-byte cap", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            revision.Release();
        }
    }

    // ---- helpers ----------------------------------------------------------------------------------------

    private static DfpManifest ReadManifest(ZipArchive zip)
    {
        using var s = zip.GetEntry("manifest.json")!.Open();
        return JsonSerializer.Deserialize(s, DfpJsonContext.Default.DfpManifest)!;
    }

    private static byte[] ReadAll(ZipArchiveEntry e)
    {
        using var s = e.Open();
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    private static bool IsPng(byte[] b) =>
        b.Length >= 8
        && b[0] == 0x89
        && b[1] == 0x50
        && b[2] == 0x4E
        && b[3] == 0x47
        && b[4] == 0x0D
        && b[5] == 0x0A
        && b[6] == 0x1A
        && b[7] == 0x0A;

    private static (int Width, int Height) PngSize(byte[] png)
    {
        int w = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        int h = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        return (w, h);
    }

    private static LayerCommon Common(uint id, string name) =>
        new(new LayerId(id), name, true, 1f, 1f, BlendMode.Normal, LayerLocks.None, false, null, LayerEffectStack.Empty, 0);

    private static (TileStore, DocumentRevision) UniformDoc(TileFormat format, int px)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(px, px);
        var surface = TileSurface.CreateUniform(size, format, 0x0102030405060708ul, store);
        var raster = new RasterLayer(Common(1, "Solid"), surface, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(raster));
        var depth = format.Depth == PixelDepth.Unorm16 ? ColorDepth.Bpc16 : ColorDepth.Bpc8;
        var revision = DocumentRevision.CreateInitial(new RevisionId(0), size, 72.0, depth, ColorProfileId.SRgb, root);
        return (store, revision);
    }

    private static (TileStore, DocumentRevision) EmptyDoc(int px)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(px, px);
        var root = GroupLayer.NewRoot(size);
        var revision = DocumentRevision.CreateInitial(new RevisionId(0), size, 72.0, ColorDepth.Bpc8, ColorProfileId.SRgb, root);
        return (store, revision);
    }

    private sealed class SynchronousProgress(Action<OperationProgress> sink) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => sink(value);
    }

    private static MemoryStream WriteWithFingerprint(TileStore store, DocumentRevision revision, string? fingerprint)
    {
        var ms = new MemoryStream();
        NewWriter(store)
            .Write(ms, revision, new DfpSaveOptions(), null, fingerprint, null, TestContext.Current.CancellationToken);
        ms.Position = 0;
        return ms;
    }

    private static DfpManifest ManifestOf(MemoryStream ms)
    {
        using (ms)
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
        using (var entry = zip.GetEntry("manifest.json")!.Open())
            return JsonSerializer.Deserialize(entry, DfpJsonContext.Default.DfpManifest)!;
    }

    [Fact]
    public void Write_StoresTheSourceFingerprintItIsGiven_AndNoneOtherwise()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 256);
        try
        {
            Assert.Equal("fp-1", ManifestOf(WriteWithFingerprint(store, revision, "fp-1")).SourceFingerprint);
            Assert.Null(ManifestOf(WriteWithFingerprint(store, revision, null)).SourceFingerprint);

            using var plain = new MemoryStream();
            NewWriter(store)
                .Write(
                    plain,
                    revision,
                    new DfpSaveOptions(),
                    unknownNodes: null,
                    progress: null,
                    TestContext.Current.CancellationToken
                );
            plain.Position = 0;
            using var zip = new ZipArchive(plain, ZipArchiveMode.Read);
            using var reader = new StreamReader(zip.GetEntry("manifest.json")!.Open());
            Assert.DoesNotContain("sourceFingerprint", reader.ReadToEnd(), StringComparison.Ordinal);
        }
        finally
        {
            revision.Release();
        }
    }
}
