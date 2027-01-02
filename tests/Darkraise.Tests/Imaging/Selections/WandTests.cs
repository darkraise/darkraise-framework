using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Selections;

// Wand tests build documents directly (mirroring GlobalSelectionCommandTests/ShapeRasterizerTests'
// TestDoc helpers) rather than through paint commands, since Stage 4 has no bucket/brush command that
// could lay down the color patches a wand test needs — the fixtures paint pixel content by hand with a
// raw SurfaceWriter instead.
file sealed class MeasuredCommand(DocumentCommand inner) : DocumentCommand
{
    public long Allocated { get; private set; }

    public override string DisplayName => inner.DisplayName;

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var next = inner.Apply(ctx);
        Allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        return next;
    }
}

file static class TestDoc
{
    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    public static async Task<Document> CreateAsync(int width, int height)
    {
        var engine = NewEngine();
        return await engine.Documents.CreateAsync(
            new SizeI(width, height),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
    }

    public static ulong Pack8(byte b, byte g, byte r, byte a) => (ulong)b | ((ulong)g << 8) | ((ulong)r << 16) | ((ulong)a << 24);

    public static ulong Pack16(ushort b, ushort g, ushort r, ushort a) =>
        (ulong)b | ((ulong)g << 16) | ((ulong)r << 32) | ((ulong)a << 48);

    public static TileSurface PaintRect(TileStore store, TileSurface content, RectI rect, ulong packed)
    {
        using var w = new SurfaceWriter(content, store);
        int bpp = content.Format.BytesPerPixel;
        Span<byte> pixel = stackalloc byte[8];
        BitConverter.TryWriteBytes(pixel, packed);
        foreach (var tile in TileMath.TilesCovering(rect))
        {
            var span = w.GetTileSpan(tile);
            int tx0 = tile.X * TileFormat.TileSize,
                ty0 = tile.Y * TileFormat.TileSize;
            var overlap = RectI.Intersect(rect, new RectI(tx0, ty0, TileFormat.TileSize, TileFormat.TileSize));
            for (int gy = overlap.Y; gy < overlap.Bottom; gy++)
            for (int gx = overlap.X; gx < overlap.Right; gx++)
            {
                int lx = gx - tx0,
                    ly = gy - ty0;
                int idx = ((ly * TileFormat.TileSize) + lx) * bpp;
                pixel[..bpp].CopyTo(span.Slice(idx, bpp));
            }
        }
        var result = w.Complete(out var delta);
        delta.Dispose();
        return result;
    }

    // Single background raster layer, optionally with an existing selection and/or one or more solid
    // color patches painted over a uniform background.
    public static (EngineRuntime Engine, Document Document, LayerId Layer) CreateWithPatches(
        int width,
        int height,
        ColorDepth depth,
        ulong backgroundPacked,
        Func<EngineRuntime, MaskSurface>? existingSelectionFactory,
        params (RectI Rect, ulong Color)[] patches
    )
    {
        var engine = NewEngine();
        var size = new SizeI(width, height);
        var format = ColorMapping.ToTileFormat(depth);
        var content = TileSurface.CreateUniform(size, format, backgroundPacked, engine.Store);
        foreach (var (rect, color) in patches)
            content = PaintRect(engine.Store, content, rect, color);
        // Any existing selection must be built from THIS engine's own TileStore: a mask carrying tile
        // handles rented from a different pool would corrupt MaskCombine.Combine's later writer, which
        // opens against ctx.Store (this engine's pool) and resolves handles into its own slot table.
        var existingSelection = existingSelectionFactory?.Invoke(engine);

        var layerId = new LayerId(1);
        var background = new RasterLayer(
            new LayerCommon(
                layerId,
                "Background",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            content,
            new PointI(0, 0)
        );
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(background));
        var selection = existingSelection is null
            ? DocumentSelection.Empty
            : new DocumentSelection(SelectionState.FromMask(existingSelection, 1), null, null);
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            size,
            72.0,
            depth,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            selection,
            null,
            0
        );
        return (engine, new Document(engine, DocumentId.New(), rev0), layerId);
    }

    // Opaque white bottom layer + a fully transparent top layer: the composite is uniform white, but
    // the active (top) layer is uniform transparent — the two sources disagree at every pixel.
    public static (EngineRuntime Engine, Document Document, LayerId Bottom, LayerId Top) CreateWhiteBaseWithEmptyTopLayer(
        int width,
        int height
    )
    {
        var engine = NewEngine();
        var size = new SizeI(width, height);
        var format = ColorMapping.ToTileFormat(ColorDepth.Bpc8);
        var bottomContent = TileSurface.CreateUniform(
            size,
            format,
            ColorMapping.ResolveFill(BackgroundFill.White, format),
            engine.Store
        );
        var topContent = TileSurface.CreateUniform(size, format, 0ul, engine.Store);
        var bottomId = new LayerId(1);
        var topId = new LayerId(2);
        var bottom = new RasterLayer(
            new LayerCommon(
                bottomId,
                "Background",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            bottomContent,
            new PointI(0, 0)
        );
        var top = new RasterLayer(
            new LayerCommon(
                topId,
                "Top",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            topContent,
            new PointI(0, 0)
        );
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(bottom, top));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            size,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            DocumentSelection.Empty,
            null,
            0
        );
        return (engine, new Document(engine, DocumentId.New(), rev0), bottomId, topId);
    }

    public static MaskSurface SolidMaskRect(TileStore store, SizeI size, RectI rect)
    {
        var src = MaskSurface.CreateUniform(size, 0);
        using var w = new SurfaceWriter(src.Surface, store);
        foreach (var tile in TileMath.TilesCovering(rect))
        {
            var span = w.GetTileSpan(tile);
            int tx0 = tile.X * TileFormat.TileSize,
                ty0 = tile.Y * TileFormat.TileSize;
            for (int gy = rect.Y; gy < rect.Bottom; gy++)
            for (int gx = rect.X; gx < rect.Right; gx++)
            {
                int lx = gx - tx0,
                    ly = gy - ty0;
                if (lx >= 0 && lx < TileFormat.TileSize && ly >= 0 && ly < TileFormat.TileSize)
                    span[(ly * TileFormat.TileSize) + lx] = 255;
            }
        }
        var mask = MaskSurface.FromSurface(w.Complete(out var d));
        d.Dispose();
        return mask;
    }

    public static int Sample(MaskSurface m, int x, int y)
    {
        var tile = new TileIndex(x / TileFormat.TileSize, y / TileFormat.TileSize);
        if (m.Surface.TryGetUniform(tile, out var v))
            return (byte)v;
        using var lease = m.Surface.ReadTile(tile);
        return lease.Pixels[((y % TileFormat.TileSize) * TileFormat.TileSize) + (x % TileFormat.TileSize)];
    }

    public static bool Covers(Document doc, int x, int y) =>
        doc.CurrentRevision.Selection.Active.IsActive && Sample(doc.CurrentRevision.Selection.Active.Mask, x, y) == 255;
}

public sealed class WandTests
{
    [Fact]
    public async Task Contiguous_SelectsOnlyClickedPatch_GlobalSelectsBoth()
    {
        var ct = TestContext.Current.CancellationToken;
        var white = TestDoc.Pack8(255, 255, 255, 255);
        var red = TestDoc.Pack8(0, 0, 255, 255);
        var (engine, doc, layer) = TestDoc.CreateWithPatches(
            320,
            160,
            ColorDepth.Bpc8,
            white,
            null,
            (new RectI(20, 20, 40, 40), red), // patch A: tile (0,0)
            (new RectI(260, 20, 40, 40), red) // patch B: tile (1,0), disjoint from A
        );
        try
        {
            var seed = new PointI(40, 40); // inside patch A
            var otherCenter = new PointI(280, 40); // inside patch B

            await doc.ExecuteAsync(
                new WandSelectCommand(
                    seed,
                    tolerance: 0,
                    contiguous: true,
                    sampleAllLayers: false,
                    antiAlias: false,
                    SelectionCombineMode.Replace,
                    layer
                ),
                null,
                ct
            );
            Assert.True(TestDoc.Covers(doc, seed.X, seed.Y));
            Assert.False(TestDoc.Covers(doc, otherCenter.X, otherCenter.Y));

            await doc.ExecuteAsync(
                new WandSelectCommand(
                    seed,
                    tolerance: 0,
                    contiguous: false,
                    sampleAllLayers: false,
                    antiAlias: false,
                    SelectionCombineMode.Replace,
                    layer
                ),
                null,
                ct
            );
            Assert.True(TestDoc.Covers(doc, seed.X, seed.Y));
            Assert.True(TestDoc.Covers(doc, otherCenter.X, otherCenter.Y));
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task ToleranceBoundary_ExactDeltaMatches_OneMoreDoesNot()
    {
        var ct = TestContext.Current.CancellationToken;
        var background = TestDoc.Pack8(100, 100, 100, 255);
        var atTolerance = TestDoc.Pack8(100, 100, 110, 255); // deltaR = 10
        var overTolerance = TestDoc.Pack8(100, 100, 111, 255); // deltaR = 11
        var (engine, doc, layer) = TestDoc.CreateWithPatches(
            64,
            64,
            ColorDepth.Bpc8,
            background,
            null,
            (new RectI(10, 10, 4, 4), atTolerance),
            (new RectI(40, 40, 4, 4), overTolerance)
        );
        try
        {
            await doc.ExecuteAsync(
                new WandSelectCommand(
                    new PointI(32, 32),
                    tolerance: 10,
                    contiguous: false,
                    sampleAllLayers: false,
                    antiAlias: false,
                    SelectionCombineMode.Replace,
                    layer
                ),
                null,
                ct
            );
            Assert.True(TestDoc.Covers(doc, 32, 32)); // background matches itself trivially
            Assert.True(TestDoc.Covers(doc, 12, 12)); // delta == tolerance: matches
            Assert.False(TestDoc.Covers(doc, 42, 42)); // delta == tolerance + 1: does not match
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task SixteenBit_ScalesToleranceByFactor257()
    {
        var ct = TestContext.Current.CancellationToken;
        const int tolerance = 5;
        const int nativeTol = tolerance * 257; // 1285
        var background = TestDoc.Pack16(0, 0, 1000, 65535);
        var atTolerance = TestDoc.Pack16(0, 0, 1000 + nativeTol, 65535);
        var overTolerance = TestDoc.Pack16(0, 0, 1000 + nativeTol + 1, 65535);
        var (engine, doc, layer) = TestDoc.CreateWithPatches(
            64,
            64,
            ColorDepth.Bpc16,
            background,
            null,
            (new RectI(10, 10, 4, 4), atTolerance),
            (new RectI(40, 40, 4, 4), overTolerance)
        );
        try
        {
            await doc.ExecuteAsync(
                new WandSelectCommand(
                    new PointI(32, 32),
                    tolerance,
                    contiguous: false,
                    sampleAllLayers: false,
                    antiAlias: false,
                    SelectionCombineMode.Replace,
                    layer
                ),
                null,
                ct
            );
            Assert.True(TestDoc.Covers(doc, 12, 12)); // native delta == tolerance*257: matches
            Assert.False(TestDoc.Covers(doc, 42, 42)); // native delta == tolerance*257 + 1: does not match
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task TransparentSeed_MatchesOnlyTransparentPixels()
    {
        var ct = TestContext.Current.CancellationToken;
        var opaqueBackground = TestDoc.Pack8(255, 255, 255, 255);
        var transparentPatch = TestDoc.Pack8(0, 0, 0, 0);
        var (engine, doc, layer) = TestDoc.CreateWithPatches(
            64,
            64,
            ColorDepth.Bpc8,
            opaqueBackground,
            null,
            (new RectI(20, 20, 10, 10), transparentPatch)
        );
        try
        {
            // A transparent seed (max tolerance) selects only the transparent patch, never the opaque
            // background, however close the tolerance would otherwise allow.
            await doc.ExecuteAsync(
                new WandSelectCommand(
                    new PointI(25, 25),
                    tolerance: 255,
                    contiguous: false,
                    sampleAllLayers: false,
                    antiAlias: false,
                    SelectionCombineMode.Replace,
                    layer
                ),
                null,
                ct
            );
            Assert.True(TestDoc.Covers(doc, 25, 25));
            Assert.False(TestDoc.Covers(doc, 5, 5));

            // An opaque seed never matches a transparent pixel either, even at max tolerance.
            await doc.ExecuteAsync(
                new WandSelectCommand(
                    new PointI(5, 5),
                    tolerance: 255,
                    contiguous: false,
                    sampleAllLayers: false,
                    antiAlias: false,
                    SelectionCombineMode.Replace,
                    layer
                ),
                null,
                ct
            );
            Assert.True(TestDoc.Covers(doc, 5, 5));
            Assert.False(TestDoc.Covers(doc, 25, 25));
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task AntiAlias_TentEdge_MatchesHandComputedCoverage()
    {
        var ct = TestContext.Current.CancellationToken;
        var white = TestDoc.Pack8(255, 255, 255, 255);
        var red = TestDoc.Pack8(0, 0, 255, 255);
        var (engine, doc, layer) = TestDoc.CreateWithPatches(
            64,
            64,
            ColorDepth.Bpc8,
            white,
            null,
            (new RectI(16, 16, 32, 32), red)
        );
        try
        {
            await doc.ExecuteAsync(
                new WandSelectCommand(
                    new PointI(32, 32),
                    tolerance: 0,
                    contiguous: false,
                    sampleAllLayers: false,
                    antiAlias: true,
                    SelectionCombineMode.Replace,
                    layer
                ),
                null,
                ct
            );
            var mask = doc.CurrentRevision.Selection.Active.Mask;
            Assert.Equal(255, TestDoc.Sample(mask, 32, 32)); // deep interior
            Assert.Equal(0, TestDoc.Sample(mask, 0, 0)); // deep exterior

            // Pixel (15,30) sits just outside the patch's left edge (patch spans x=16..47). Its 3x3
            // tent neighbourhood has one inside column (x=16, weight 1 across all three rows) contributing
            // weight mass S=4 out of 16: acc = 255*4 = 1020; round-to-nearest = (1020+8)/16 = 64.
            Assert.Equal(64, TestDoc.Sample(mask, 15, 30));
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task CombineMode_Add_UnionsWithExistingSelection()
    {
        var ct = TestContext.Current.CancellationToken;
        var white = TestDoc.Pack8(255, 255, 255, 255);
        var red = TestDoc.Pack8(0, 0, 255, 255);
        var (engine, doc, layer) = TestDoc.CreateWithPatches(
            64,
            64,
            ColorDepth.Bpc8,
            white,
            eng => TestDoc.SolidMaskRect(eng.Store, new SizeI(64, 64), new RectI(0, 0, 10, 10)),
            (new RectI(40, 40, 10, 10), red)
        );
        try
        {
            Assert.True(TestDoc.Covers(doc, 5, 5)); // pre-existing selection is active before the wand runs

            await doc.ExecuteAsync(
                new WandSelectCommand(
                    new PointI(45, 45),
                    tolerance: 0,
                    contiguous: false,
                    sampleAllLayers: false,
                    antiAlias: false,
                    SelectionCombineMode.Add,
                    layer
                ),
                null,
                ct
            );
            Assert.True(TestDoc.Covers(doc, 5, 5)); // existing selection preserved
            Assert.True(TestDoc.Covers(doc, 45, 45)); // new wand region added
            Assert.False(TestDoc.Covers(doc, 30, 30)); // unrelated background pixel stays unselected
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task SeedOutsideCanvas_ThrowsTyped_RevisionUnchanged()
    {
        var ct = TestContext.Current.CancellationToken;
        var doc = await TestDoc.CreateAsync(64, 64);
        await using var engine = doc.Runtime;
        var layer = doc.CurrentRevision.Root.Children[0].Id;
        var before = doc.CurrentRevision;

        var result = await doc.ExecuteAsync(
            new WandSelectCommand(
                new PointI(1000, 1000),
                tolerance: 0,
                contiguous: false,
                sampleAllLayers: false,
                antiAlias: false,
                SelectionCombineMode.Replace,
                layer
            ),
            null,
            ct
        );

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(InvalidSelectionOperationException), result.Failure!.Code);
        Assert.Same(before, doc.CurrentRevision);
    }

    [Fact]
    public async Task SampleAllLayers_ReadsComposite_ActiveLayerReadsOnlyItsOwnContent()
    {
        var ct = TestContext.Current.CancellationToken;
        var (engine, doc, bottom, top) = TestDoc.CreateWhiteBaseWithEmptyTopLayer(64, 64);
        try
        {
            var seed = new PointI(32, 32);

            // The active (top) layer is empty: sampling it directly sees a transparent pixel at the seed,
            // not the composite white underneath.
            var onActive = ColorSampler.Sample(
                doc.CurrentRevision,
                doc.Composite.TakeStamp(),
                doc.Composite,
                new PointD(32.5, 32.5),
                SampleScope.ActiveLayer,
                SampleAverage.Point,
                top
            );
            Assert.True(onActive is null || onActive.Value.A == 0);

            // sampleAllLayers=true reads the composite: a tolerance-0 global wand selects the whole
            // uniform white canvas.
            await doc.ExecuteAsync(
                new WandSelectCommand(
                    seed,
                    tolerance: 0,
                    contiguous: false,
                    sampleAllLayers: true,
                    antiAlias: false,
                    SelectionCombineMode.Replace
                ),
                null,
                ct
            );
            Assert.True(TestDoc.Covers(doc, seed.X, seed.Y));
            Assert.True(TestDoc.Covers(doc, 1, 1));

            // The same wand pinned to the (empty) top layer instead floods the transparent plane.
            await doc.ExecuteAsync(
                new WandSelectCommand(
                    seed,
                    tolerance: 0,
                    contiguous: false,
                    sampleAllLayers: false,
                    antiAlias: false,
                    SelectionCombineMode.Replace,
                    top
                ),
                null,
                ct
            );
            Assert.True(TestDoc.Covers(doc, seed.X, seed.Y));
            Assert.True(TestDoc.Covers(doc, 1, 1));
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task PoolBalance_ActiveLayerContiguousWithAntiAlias_ReturnsToBaselineOnClose()
    {
        var ct = TestContext.Current.CancellationToken;
        var white = TestDoc.Pack8(255, 255, 255, 255);
        var red = TestDoc.Pack8(0, 0, 255, 255);
        var (engine, doc, layer) = TestDoc.CreateWithPatches(
            300,
            150,
            ColorDepth.Bpc8,
            white,
            null,
            (new RectI(16, 16, 32, 32), red)
        );
        long baseline = engine.Store.Pool.ResidentBytes;
        try
        {
            var result = await doc.ExecuteAsync(
                new WandSelectCommand(
                    new PointI(32, 32),
                    tolerance: 0,
                    contiguous: true,
                    sampleAllLayers: false,
                    antiAlias: true,
                    SelectionCombineMode.Replace,
                    layer
                ),
                null,
                ct
            );
            Assert.True(result.Succeeded);
        }
        finally
        {
            await doc.CloseAsync();
            Assert.Equal(baseline, engine.Store.Pool.ResidentBytes);
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task PoolBalance_CompositeGlobalScan_ReturnsToBaselineOnClose()
    {
        var ct = TestContext.Current.CancellationToken;
        var white = TestDoc.Pack8(255, 255, 255, 255);
        var red = TestDoc.Pack8(0, 0, 255, 255);
        var (engine, doc, layer) = TestDoc.CreateWithPatches(
            300,
            150,
            ColorDepth.Bpc8,
            white,
            null,
            (new RectI(16, 16, 32, 32), red)
        );
        long baseline = engine.Store.Pool.ResidentBytes;
        try
        {
            var result = await doc.ExecuteAsync(
                new WandSelectCommand(
                    new PointI(32, 32),
                    tolerance: 0,
                    contiguous: false,
                    sampleAllLayers: true,
                    antiAlias: false,
                    SelectionCombineMode.Replace
                ),
                null,
                ct
            );
            Assert.True(result.Succeeded);
        }
        finally
        {
            await doc.CloseAsync();
            Assert.Equal(baseline, engine.Store.Pool.ResidentBytes);
            await engine.DisposeAsync();
        }
    }

    // A blank page is the worst case of the fill: every pixel is in one region.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ABlankPage_CostsAFewBytesAPixel(bool contiguous, bool sampleAllLayers)
    {
        const int Side = 2048;
        var (engine, doc, layer) = TestDoc.CreateWithPatches(
            Side,
            Side,
            ColorDepth.Bpc8,
            TestDoc.Pack8(255, 255, 255, 255),
            null
        );
        try
        {
            var command = new MeasuredCommand(
                new WandSelectCommand(
                    new PointI(5, 5),
                    10,
                    contiguous,
                    sampleAllLayers,
                    antiAlias: false,
                    SelectionCombineMode.Replace,
                    layer
                )
            );
            var result = await doc.ExecuteAsync(command, null, TestContext.Current.CancellationToken);

            Assert.True(result.Succeeded, result.Failure?.Message);
            Assert.True(TestDoc.Covers(doc, Side - 1, Side - 1));
            // The composite is read out tile by tile at four bytes a pixel, and the mask is one more.
            double perPixel = command.Allocated / (double)(Side * Side);
            Assert.True(perPixel < (sampleAllLayers ? 14 : 3), $"{perPixel:F1} bytes a pixel");
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    // Rows of different lengths, holes and an overhang that is reached only from below.
    [Fact]
    public async Task TheFill_ReachesEveryPixelOfAWindingRegion()
    {
        const int W = 300,
            H = 280;
        // A corridor that turns at the top and at the bottom, with bars across it, and a closed box.
        List<RectI> walls = [new(40, 100, 15, 1), new(40, 110, 15, 1), new(40, 100, 1, 11), new(54, 100, 1, 11)];
        for (int i = 0; i < 12; i++)
        {
            walls.Add(new RectI(12 + (24 * i), i % 2 * 9, 1, H - 9));
            for (int j = 0; j < 3; j++)
                walls.Add(new RectI(12 + (24 * i) + (j % 2 * 6), 60 + (70 * j), 18, 1));
        }
        bool Wall(int x, int y) => walls.Any(w => w.Contains(new PointI(x, y)));
        var (engine, doc, layer) = TestDoc.CreateWithPatches(
            W,
            H,
            ColorDepth.Bpc8,
            TestDoc.Pack8(255, 255, 255, 255),
            null,
            [.. walls.Select(w => (w, 0xFF000000ul))]
        );
        try
        {
            await doc.ExecuteAsync(
                new WandSelectCommand(new PointI(1, 1), 0, true, false, false, SelectionCombineMode.Replace, layer),
                null,
                TestContext.Current.CancellationToken
            );

            var reached = new bool[W, H];
            var open = new Queue<(int X, int Y)>([(1, 1)]);
            reached[1, 1] = true;
            while (open.TryDequeue(out var p))
                foreach (var (x, y) in new[] { (p.X - 1, p.Y), (p.X + 1, p.Y), (p.X, p.Y - 1), (p.X, p.Y + 1) })
                    if (x >= 0 && y >= 0 && x < W && y < H && !reached[x, y] && !Wall(x, y))
                    {
                        reached[x, y] = true;
                        open.Enqueue((x, y));
                    }
            var mask = doc.CurrentRevision.Selection.Active.Mask;
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                Assert.Equal(reached[x, y] ? 255 : 0, TestDoc.Sample(mask, x, y));
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }
}
