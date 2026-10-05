using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using EngineRectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Formats;

// FR-FILE-13 (doc 10 §Place): PlacedSourceLoader decodes a file through the SAME hardened open path
// OpenAsync uses and hands back an immutable source surface the caller adopts into a placed layer, leaving
// the file on disk untouched. Two things make these tests non-vacuous. The pixel case uses a 64x600 source
// so the 256-row ingest loop runs three times — a fixture inside one band hides every per-band offset bug
// (canon, established by neutering during S7-02b). And the centre-and-fit cases assert an independently
// derived matrix rather than round-tripping the implementation's own arithmetic.
public sealed class PlacedSourceLoaderTests
{
    private const int T = TileFormat.TileSize;
    private static readonly SizeI Tall = new(64, 600); // three tile bands
    private static readonly long TileBytes = TileFormat.Bgra8.BytesPerTile;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine(IReadOnlyList<IImageCodecPlugin>? codecs = null) =>
        EngineRuntime.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = codecs,
            }
        );

    private static async Task<string> WriteTempAsync(string extension, byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    private static Task<string> WritePngAsync(byte[] bgra, SizeI size) =>
        WriteTempAsync(".png", PngBuilder.FromBgra8(bgra, size));

    private static LayerCommon Common(uint id) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            1f,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            null,
            LayerEffectStack.Empty,
            id
        );

    // Reads a whole surface back into packed BGRA8. The inverse of PlacedLayerTests.BuildSource, and the
    // reason a 600-row fixture is worth its runtime: it walks every tile band, not just band 0.
    private static byte[] ReadBgra(TileSurface surface)
    {
        var size = surface.Size;
        var data = new byte[size.Width * size.Height * 4];
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            for (int py = 0; py < T; py++)
            for (int px = 0; px < T; px++)
            {
                int x = (tx * T) + px,
                    y = (ty * T) + py;
                if (x >= size.Width || y >= size.Height)
                    continue;
                int d = ((y * size.Width) + x) * 4;
                int s = ((py * T) + px) * 4;
                for (int c = 0; c < 4; c++)
                    data[d + c] = lease.Pixels[s + c];
            }
        }
        return data;
    }

    private static async Task<string> HashAsync(string path)
    {
        byte[] bytes = await File.ReadAllBytesAsync(path, Ct);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static Task<Document> NewDocAsync(
        EngineRuntime engine,
        SizeI canvas,
        ColorDepth depth
    ) =>
        engine.Documents.CreateAsync(
            canvas,
            72.0,
            depth,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );

    private static Task<CommandResult> PlaceAsync(
        Document doc,
        uint id,
        PlacedSourceResult source,
        SizeI canvas
    ) =>
        doc.ExecuteAsync(
            new AddLayerCommand(
                new PlacedLayer(
                    Common(id),
                    new PlacedContent
                    {
                        Source = source.Surface,
                        Transform = PlacedSourceLoader.CenterAndFit(source.Surface.Size, canvas),
                    }
                ),
                LayerInsertion.AboveTop
            ),
            null,
            Ct
        );

    private static PlacedLayer PlacedOf(Document doc, uint id) =>
        (PlacedLayer)doc.CurrentRevision.FindLayer(new LayerId(id))!;

    private static MemoryStream WriteDoc(TileStore store, DocumentRevision revision)
    {
        using var factory = new WicFactory();
        var ms = new MemoryStream();
        new DfpWriter(new WicEncoder(factory), store, new ColorEngine()).Write(
            ms,
            revision,
            new DfpSaveOptions(),
            null,
            progress: null,
            Ct
        );
        ms.Position = 0;
        return ms;
    }

    private static DfpManifest ReadManifest(MemoryStream dfp)
    {
        dfp.Position = 0;
        using var zip = new ZipArchive(dfp, ZipArchiveMode.Read, leaveOpen: true);
        using var s = zip.GetEntry("manifest.json")!.Open();
        return JsonSerializer.Deserialize(s, DfpJsonContext.Default.DfpManifest)!;
    }

    // ── The source matches the file, across every band, and the file is not touched ────────────────

    [Fact]
    public async Task LoadAsync_Png_DecodesEveryBand_AndLeavesTheFileByteIdentical()
    {
        await using var engine = NewEngine();
        byte[] pixels = SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 17);
        string path = await WritePngAsync(pixels, Tall);
        try
        {
            string before = await HashAsync(path);

            using (var result = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct))
            {
                Assert.Equal(Tall, result.Surface.Size);
                Assert.Equal(TileFormat.Bgra8, result.Surface.Format);
                Assert.Equal(3, result.Surface.TilesY); // the 256-row loop really did run three times
                Assert.Empty(result.Warnings);
                ImageAssert.PixelExact(pixels, ReadBgra(result.Surface), Tall);
            }

            // FR-FILE-13, "the original file remains untouched" — asserted, not assumed.
            Assert.Equal(before, await HashAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LoadAsync_WebP_GoesThroughTheSameLoader()
    {
        await using var engine = NewEngine([new FixtureCodecPlugin()]);
        var size = new SizeI(40, 24);
        byte[] pixels = SyntheticImage.Gradient(size.Width, size.Height);
        string path = await WriteTempAsync(".webp", FixtureWebP.Encode(pixels, size));
        try
        {
            using var result = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);
            Assert.Equal(size, result.Surface.Size);
            ImageAssert.PixelExact(pixels, ReadBgra(result.Surface), size); // lossless WebP
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── Progress reaches the caller (S7-16c, FR-ENG-07: every operation over 50 ms exposes progress) ─

    private sealed class RecordingProgress : IProgress<OperationProgress>
    {
        public List<OperationProgress> Reports { get; } = [];

        public void Report(OperationProgress value) => Reports.Add(value);
    }

    /// <summary>
    /// Place shares OpenAsync's hardened decode (ProbeForDecodeAsync then DecodeToSurfaceAsync), so it
    /// must forward the same two reports rather than discarding them the way it did before this task.
    /// The decode step is asserted with a null Fraction, not a collapsed 0: doc 10 §Open flow reports
    /// the whole decode as one indeterminate step because WIC/libwebp give no mid-decode callback, and a
    /// caller that clamped null to 0 would misrepresent that as measurable progress.
    /// </summary>
    [Fact]
    public async Task LoadAsync_ReportsProbingThenIndeterminateDecoding_WithoutCollapsingTheNullFraction()
    {
        await using var engine = NewEngine();
        byte[] pixels = SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 5);
        string path = await WritePngAsync(pixels, Tall);
        var recorder = new RecordingProgress();
        try
        {
            using var result = await engine.Documents.PlacedSources.LoadAsync(path, recorder, Ct);

            Assert.Equal(2, recorder.Reports.Count);
            Assert.Equal(0.0, recorder.Reports[0].Fraction);
            Assert.Equal("Probing", recorder.Reports[0].Phase);
            Assert.Null(recorder.Reports[1].Fraction);
            Assert.Equal("Decoding", recorder.Reports[1].Phase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── Centre-and-fit: fit only if larger, then centre ───────────────────────────────────────────

    // Each expectation is derived by hand from s = min(1, min(cw/sw, ch/sh)), t = (canvas - source*s)/2:
    //   400x200 into 100x100 -> s = min(0.25, 0.5) = 0.25, scaled 100x50, so ty = (100-50)/2 = 25
    //   400x100 into 100x100 -> s = min(0.25, 1.0) = 0.25, scaled 100x25, so ty = (100-25)/2 = 37.5
    //    40x20  into 100x100 -> s = 1 (never upscaled), so tx = 30 and ty = 40
    //   100x100 into 100x100 -> identity
    [Theory]
    [InlineData(400, 200, 100, 100, 0.25, 0.0, 25.0)]
    [InlineData(400, 100, 100, 100, 0.25, 0.0, 37.5)]
    [InlineData(40, 20, 100, 100, 1.0, 30.0, 40.0)]
    [InlineData(100, 100, 100, 100, 1.0, 0.0, 0.0)]
    public void CenterAndFit_ScalesOnlyDown_ThenCentres(
        int sw,
        int sh,
        int cw,
        int ch,
        double scale,
        double tx,
        double ty
    )
    {
        var matrix = PlacedSourceLoader.CenterAndFit(new SizeI(sw, sh), new SizeI(cw, ch));
        Assert.Equal(new Matrix3x2D(scale, 0, 0, scale, tx, ty), matrix);
    }

    [Fact]
    public void CenterAndFit_ACanvasSizedSource_IsExactlyIdentity()
    {
        var size = new SizeI(320, 240);
        Assert.Equal(Matrix3x2D.Identity, PlacedSourceLoader.CenterAndFit(size, size));
    }

    // The matrix is only right if the compositor agrees with its convention: a translation composed on the
    // wrong side, or the axes swapped, still satisfies the arithmetic above. This renders the placed layer
    // and looks at where the ink actually lands.
    [Fact]
    public async Task Place_ALargerSource_RendersScaledAndCentred()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(100, 100);
        var sourceSize = new SizeI(400, 200); // -> 0.25 scale, a 100x50 band centred at y in [25,75)
        string path = await WritePngAsync(
            SyntheticImage.Bgra8(sourceSize.Width, sourceSize.Height, seed: 4),
            sourceSize
        );
        try
        {
            var doc = await NewDocAsync(engine, canvas, ColorDepth.Bpc8);
            using (var result = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct))
                await PlaceAsync(doc, 50, result, canvas);

            var buffer = RenderProbe.RenderRegion(
                doc,
                new EngineRectI(0, 0, canvas.Width, canvas.Height),
                ct: Ct
            );
            int Alpha(int x, int y) => buffer.SampleAt(x, y, 3);

            Assert.NotEqual(0, Alpha(50, 50)); // the band covers the middle of the canvas
            Assert.NotEqual(0, Alpha(2, 50)); // …across its full width
            Assert.NotEqual(0, Alpha(97, 50));
            // Above and below the band nothing is drawn. At 0.25 the filter upgrades to Lanczos3 with
            // widen 4, so coverage can bleed at most radius*widen/widen = 3 device pixels past the edges
            // at y = 25 and y = 75; y = 10 and y = 90 sit well clear of that.
            Assert.Equal(0, Alpha(50, 10));
            Assert.Equal(0, Alpha(50, 90));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── FR-DOC-12 survives Place: transforming a placed layer never touches the loaded source ─────

    [Fact]
    public async Task Place_ThenTransform_ComposesTheMatrix_AndKeepsTheLoadedSourceInstance()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(200, 200);
        string path = await WritePngAsync(
            SyntheticImage.Bgra8(400, 400, seed: 6),
            new SizeI(400, 400)
        );
        try
        {
            var doc = await NewDocAsync(engine, canvas, ColorDepth.Bpc8);
            TileSurface loaded;
            using (var result = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct))
            {
                loaded = result.Surface;
                await PlaceAsync(doc, 50, result, canvas);
            }

            var fit = PlacedSourceLoader.CenterAndFit(new SizeI(400, 400), canvas);
            Assert.Same(loaded, PlacedOf(doc, 50).Content.Source);

            var scale = Matrix3x2D.Scale(0.5, 0.5);
            using (
                var session = doc.BeginTransform(
                    new TransformDescriptor
                    {
                        Target = TransformTarget.Layers(ImmutableArray.Create(new LayerId(50))),
                    }
                )
            )
            {
                session.Update(InteractiveInput.AffineMatrix(scale));
                await session.CommitAsync(Ct);
            }

            var after = PlacedOf(doc, 50);
            Assert.Equal(scale * fit, after.Content.Transform);
            Assert.Same(loaded, after.Content.Source); // never resampled into a new surface
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── Ownership: one transient reference, dropped exactly once ──────────────────────────────────

    [Fact]
    public async Task Load_Adopt_Dispose_ThenClose_ReturnsThePoolToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);

        string path = await WritePngAsync(
            SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 23),
            Tall
        );
        try
        {
            var doc = await NewDocAsync(engine, Tall, ColorDepth.Bpc8);
            Assert.Equal(0, pool.ResidentBytes); // a uniform background allocates no tile buffers

            long sourceBytes = 3 * TileBytes; // 64x600 -> one tile column, three tile rows
            var result = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);
            Assert.Equal(sourceBytes, pool.ResidentBytes);

            await PlaceAsync(doc, 50, result, Tall);
            result.Dispose(); // the adopting revision AddRef'd; this drops the loader's transient ref
            Assert.Equal(sourceBytes, pool.ResidentBytes); // the document is now sole owner

            await engine.Documents.CloseAsync(doc.Id);
            Assert.Equal(0, pool.ResidentBytes); // …and it owned exactly one reference
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── Hostile and unsupported input ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task LoadAsync_OversizedDeclaredPng_ThrowsMalformedFileException_AndLeaksNothing()
    {
        await using var engine = NewEngine();
        // The NFR-10 decompression-bomb guard lives in the shared decode step: the header lies about a
        // 40k x 40k image and is rejected before a byte is allocated. Place inherits that only because it
        // runs through the same path.
        string path = await WriteTempAsync(
            ".png",
            MalformedImages.PngWithDeclaredDims(40_000, 40_000)
        );
        try
        {
            await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await engine.Documents.PlacedSources.LoadAsync(path, null, Ct)
            );
            Assert.Equal(0, engine.Store.Pool.ResidentBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LoadAsync_CorruptPng_ThrowsMalformedFileException_AndLeaksNothing()
    {
        await using var engine = NewEngine();
        byte[] corrupt = new byte[128];
        // A real PNG signature so the probe routes it to WIC, then nothing WIC can decode.
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(corrupt);
        for (int i = 8; i < corrupt.Length; i++)
            corrupt[i] = (byte)(i * 31);
        string path = await WriteTempAsync(".png", corrupt);
        try
        {
            await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await engine.Documents.PlacedSources.LoadAsync(path, null, Ct)
            );
            Assert.Equal(0, engine.Store.Pool.ResidentBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LoadAsync_ADfpDocument_IsRejectedRatherThanFlattened()
    {
        await using var engine = NewEngine();
        using var dfp = TestDocs.DfpBytesWithMinReader(1);
        string path = await WriteTempAsync(".dfp", dfp.ToArray());
        try
        {
            var ex = await Assert.ThrowsAsync<UnsupportedPlaceSourceException>(async () =>
                await engine.Documents.PlacedSources.LoadAsync(path, null, Ct)
            );
            Assert.Equal(path, ex.Path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── A depth-mismatched placed source is a structural break for an older reader ────────────────

    [Fact]
    public async Task Placing_An8BitSourceIntoA16BitDocument_RaisesMinReader()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(300, 300);
        string path = await WritePngAsync(
            SyntheticImage.Bgra8(200, 200, seed: 31),
            new SizeI(200, 200)
        );
        try
        {
            var doc = await NewDocAsync(engine, canvas, ColorDepth.Bpc16);
            using (var result = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct))
            {
                Assert.Equal(TileFormat.Bgra8, result.Surface.Format); // mismatched with the canvas
                await PlaceAsync(doc, 50, result, canvas);
            }

            using var saved = WriteDoc(engine.Store, doc.CurrentRevision);
            Assert.Equal(2, ReadManifest(saved).MinReader);

            // This build reads it back whole…
            saved.Position = 0;
            var reopened = await new DfpReader().ReadAsync(saved, engine, null, Ct);
            var placed = Assert.IsType<PlacedLayer>(
                reopened.Document.CurrentRevision.Root.Children[1]
            );
            Assert.Equal(TileFormat.Bgra8, placed.Content.Source!.Format);

            // …and a reader at the older level names the version rather than calling the file malformed.
            saved.Position = 0;
            var ex = await Assert.ThrowsAsync<UnsupportedFormatVersionException>(async () =>
                await new DfpReader(new DeflateTileCodec(), supportedReader: 1).ReadAsync(
                    saved,
                    engine,
                    null,
                    Ct
                )
            );
            Assert.Equal(2, ex.FileMinReader);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The positive control: without it, a writer that stamped minReader 2 unconditionally would pass the
    // test above while making every placed document unreadable by an older build.
    [Fact]
    public async Task Placing_AMatchingDepthSource_LeavesMinReaderAtOne()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(300, 300);
        string path = await WritePngAsync(
            SyntheticImage.Bgra8(200, 200, seed: 32),
            new SizeI(200, 200)
        );
        try
        {
            var doc = await NewDocAsync(engine, canvas, ColorDepth.Bpc8);
            using (var result = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct))
                await PlaceAsync(doc, 50, result, canvas);

            using var saved = WriteDoc(engine.Store, doc.CurrentRevision);
            Assert.Equal(1, ReadManifest(saved).MinReader);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
