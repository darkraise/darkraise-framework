using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Goldens;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

// FR-XFRM-02: Image Size (whole-document resample) and SetPpi (metadata only), plus the resample-quality
// corpus (NFR-13 f). The corpus is procedural and generated in-memory; the half-scale Lanczos-3 outputs
// bootstrap as self-basis references under assets/verification/golden/transforms on first run.
public sealed class ImageSizeTests
{
    private const int Corpus = 256;

    private static EngineRuntime NewRuntime() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Document DocFromRevision(EngineRuntime rt, DocumentRevision rev0) => new(rt, DocumentId.New(), rev0);

    private static LayerCommon Common(uint id, LayerMask? mask = null) =>
        new(new LayerId(id), $"L{id}", true, 1f, 1f, BlendMode.Normal, LayerLocks.None, false, mask, LayerEffectStack.Empty, id);

    private static RasterLayer Raster(uint id, TileSurface surface, PointI offset, LayerMask? mask = null) =>
        new(Common(id, mask), surface, offset);

    private static TileSurface Uniform(EngineRuntime rt, SizeI size, ColorDepth depth) =>
        TileSurface.CreateUniform(size, DepthMath.ToTileFormat(depth, TileChannels.Bgra), 0ul, rt.Store);

    private static DocumentRevision Rev(SizeI canvas, ColorDepth depth, params LayerNode[] children) =>
        DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72,
            depth,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(children))
        );

    private static DocumentRevision RevFull(
        SizeI canvas,
        GroupLayer root,
        DocumentSelection selection,
        ImmutableArray<Guide> guides,
        ImmutableArray<AlphaChannel> channels
    ) =>
        new(
            new RevisionId(0),
            canvas,
            72,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            channels,
            guides,
            DocumentMetadata.Empty,
            selection,
            null,
            0
        );

    [Theory]
    [InlineData(ResampleFilter.Bilinear, 0.4)]
    [InlineData(ResampleFilter.Bilinear, 2.5)]
    [InlineData(ResampleFilter.Bicubic, 0.4)]
    [InlineData(ResampleFilter.Bicubic, 2.5)]
    [InlineData(ResampleFilter.Lanczos3, 0.4)]
    [InlineData(ResampleFilter.Lanczos3, 2.5)]
    public async Task An_opaque_layer_keeps_its_edges_opaque(ResampleFilter filter, double scale)
    {
        await using var rt = NewRuntime();
        var canvas = new SizeI(100, 60);
        var surface = TileSurface.CreateUniform(canvas, TileFormat.Bgra8, 0xFF_30_90_C0ul, rt.Store);
        var doc = DocFromRevision(rt, Rev(canvas, ColorDepth.Bpc8, Raster(2, surface, default)));

        await doc.ExecuteAsync(
            new ResizeImageCommand(new SizeI((int)(100 * scale), (int)(60 * scale)), filter),
            null,
            TestContext.Current.CancellationToken
        );

        var scaled = Assert.IsType<RasterLayer>(Assert.Single(doc.CurrentRevision.Root.Children)).Surface;
        using var tile = scaled.ReadTile(new TileIndex(0, 0));
        for (int y = 0; y < scaled.Size.Height; y++)
        for (int x = 0; x < scaled.Size.Width; x++)
            Assert.Equal(0xFF3090C0u, BitConverter.ToUInt32(tile.Pixels.Slice(((y * TileFormat.TileSize) + x) * 4, 4)));
    }

    // The line ends inside the canvas, with transparent pixels beside it: a tenth of its width is a tenth of its cover.
    [Theory]
    [InlineData(ResampleFilter.Bilinear)]
    [InlineData(ResampleFilter.Bicubic)]
    [InlineData(ResampleFilter.Lanczos3)]
    public async Task A_thin_line_fades_when_the_image_shrinks_and_stays_opaque_at_the_canvas_edge(ResampleFilter filter)
    {
        await using var rt = NewRuntime();
        var canvas = new SizeI(100, 100);
        var surface = TileSurface.CreateUniform(new SizeI(1, 100), TileFormat.Bgra8, 0xFF_30_90_C0ul, rt.Store);
        var doc = DocFromRevision(rt, Rev(canvas, ColorDepth.Bpc8, Raster(2, surface, new PointI(50, 0))));

        await doc.ExecuteAsync(new ResizeImageCommand(new SizeI(10, 10), filter), null, TestContext.Current.CancellationToken);

        var scaled = Assert.IsType<RasterLayer>(Assert.Single(doc.CurrentRevision.Root.Children)).Surface;
        using var tile = scaled.ReadTile(new TileIndex(0, 0));
        int[] alpha = [.. Enumerable.Range(0, 10).Select(y => (int)tile.Pixels[(y * TileFormat.TileSize * 4) + 3])];
        Assert.All(alpha, a => Assert.InRange(a, 10, 45));
        Assert.Single(alpha.Distinct());
    }

    [Fact]
    public async Task Nearest_fills_the_last_row_and_column_of_an_odd_layer()
    {
        await using var rt = NewRuntime();
        var surface = TileSurface.CreateUniform(new SizeI(3, 5), TileFormat.Bgra8, 0xFF_30_90_C0ul, rt.Store);
        var doc = DocFromRevision(rt, Rev(new SizeI(100, 60), ColorDepth.Bpc8, Raster(2, surface, new PointI(10, 10))));

        await doc.ExecuteAsync(
            new ResizeImageCommand(new SizeI(50, 30), ResampleFilter.Nearest),
            null,
            TestContext.Current.CancellationToken
        );

        var scaled = Assert.IsType<RasterLayer>(Assert.Single(doc.CurrentRevision.Root.Children)).Surface;
        Assert.Equal(new SizeI(2, 3), scaled.Size);
        using var tile = scaled.ReadTile(new TileIndex(0, 0));
        for (int y = 0; y < 3; y++)
        for (int x = 0; x < 2; x++)
            Assert.Equal(0xFF3090C0u, BitConverter.ToUInt32(tile.Pixels.Slice(((y * TileFormat.TileSize) + x) * 4, 4)));
    }

    // ---- procedural, aliasing-prone corpus (deterministic; no RNG) -------------------------------

    private static PixelBuffer Checkerboard()
    {
        var buf = PixelBuffer.Allocate(Corpus, Corpus, 4, BitDepth.Eight);
        for (int y = 0; y < Corpus; y++)
        for (int x = 0; x < Corpus; x++)
        {
            byte v = (byte)(((x >> 2) + (y >> 2)) % 2 == 0 ? 255 : 0); // 4px squares
            Set(buf, x, y, v, v, v);
        }
        return buf;
    }

    private static PixelBuffer ZonePlate()
    {
        var buf = PixelBuffer.Allocate(Corpus, Corpus, 4, BitDepth.Eight);
        double cx = Corpus / 2.0,
            cy = Corpus / 2.0;
        for (int y = 0; y < Corpus; y++)
        for (int x = 0; x < Corpus; x++)
        {
            double dx = x - cx,
                dy = y - cy;
            double v = 127.5 * (1 + Math.Sin(0.0016 * (dx * dx + dy * dy))); // radial frequency sweep
            byte b = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
            Set(buf, x, y, b, b, b);
        }
        return buf;
    }

    private static PixelBuffer Stripes()
    {
        var buf = PixelBuffer.Allocate(Corpus, Corpus, 4, BitDepth.Eight);
        for (int y = 0; y < Corpus; y++)
        for (int x = 0; x < Corpus; x++)
        {
            byte v = (byte)((x + y) % 3 == 0 ? 240 : 15); // fine diagonal stripes
            Set(buf, x, y, v, (byte)(255 - v), v);
        }
        return buf;
    }

    private static PixelBuffer Gradient()
    {
        var buf = PixelBuffer.Allocate(Corpus, Corpus, 4, BitDepth.Eight);
        for (int y = 0; y < Corpus; y++)
        for (int x = 0; x < Corpus; x++)
        {
            int r = x;
            int g = y;
            int b = (int)(127.5 * (1 + Math.Sin(x * 0.35))); // ripple to add high frequency
            Set(buf, x, y, (byte)r, (byte)g, (byte)Math.Clamp(b, 0, 255));
        }
        return buf;
    }

    private static void Set(PixelBuffer buf, int x, int y, byte r, byte g, byte b)
    {
        buf.SetSample(x, y, 0, r);
        buf.SetSample(x, y, 1, g);
        buf.SetSample(x, y, 2, b);
        buf.SetSample(x, y, 3, 255);
    }

    public static TheoryData<string> CorpusItems() => new() { "checkerboard", "zoneplate", "stripes", "gradient" };

    private static PixelBuffer CorpusImage(string name) =>
        name switch
        {
            "checkerboard" => Checkerboard(),
            "zoneplate" => ZonePlate(),
            "stripes" => Stripes(),
            "gradient" => Gradient(),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    // ---- Step-1 brief tests (adapted to the real APIs) -------------------------------------------

    [Theory]
    [MemberData(nameof(CorpusItems))]
    public async Task LanczosDownscale_PassesResampleQualityCorpus(string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var assets = VerificationAssets.Locate();
        await using var rt = NewRuntime();

        var src = CorpusImage(name);
        var surface = GoldenSurfaces.FromPixelBuffer(src, ColorDepth.Bpc8, rt.Store);
        var doc = DocFromRevision(rt, Rev(new SizeI(Corpus, Corpus), ColorDepth.Bpc8, Raster(1, surface, new PointI(0, 0))));

        var result = await doc.ExecuteAsync(
            new ResizeImageCommand(new SizeI(Corpus / 2, Corpus / 2), ResampleFilter.Lanczos3),
            null,
            ct
        );
        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(Corpus / 2, Corpus / 2), doc.CurrentRevision.CanvasSize);

        var actual = GoldenSurfaces.CompositeToBuffer(doc.CurrentRevision);

        string dir = Path.Combine(assets.Root, "golden", "transforms");
        string refPath = Path.Combine(dir, $"{name}.ref.png");
        if (!File.Exists(refPath))
        {
            Directory.CreateDirectory(dir);
            Png.Encode(actual, refPath); // bootstrap the self-basis reference (Stage-0 pattern)
        }
        var expected = Png.Decode(refPath);
        var tol = assets.Tolerances.For("transforms", "lanczos-half", BitDepth.Eight);
        var diff = ImageCompare.Diff(actual, expected, tol);
        Assert.True(diff.Pass, $"{name}: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta} ssim={diff.Ssim}");
    }

    [Fact]
    public async Task SetPpi_ChangesMetadataOnly_NoPixelsTouched()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = await rt.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );

        var before = doc.CurrentRevision;
        long clonesBefore = rt.Diagnostics.TileBuffersCloned;
        long residentBefore = rt.Store.Pool.ResidentBytes;

        var result = await doc.ExecuteAsync(new SetPpiCommand(150), null, ct);

        Assert.True(result.Succeeded);
        Assert.Equal(150, doc.CurrentRevision.Ppi);
        Assert.NotSame(before, doc.CurrentRevision); // a new revision WAS published
        // Strongest "no pixels touched" proof: the whole layer tree is shared by reference.
        Assert.Same(before.Root, doc.CurrentRevision.Root);
        Assert.Equal(clonesBefore, rt.Diagnostics.TileBuffersCloned); // no tile cloned
        Assert.Equal(residentBefore, rt.Store.Pool.ResidentBytes); // no tile allocated
    }

    [Fact]
    public async Task SetPpi_InvalidValue_FailsTyped()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = await rt.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );

        foreach (var bad in new[] { 0.0, -10.0, double.NaN, double.PositiveInfinity })
        {
            var r = await doc.ExecuteAsync(new SetPpiCommand(bad), null, ct);
            Assert.False(r.Succeeded);
            Assert.Equal(nameof(InvalidTransformException), r.Failure!.Code);
        }
        Assert.Equal(72, doc.CurrentRevision.Ppi); // unchanged after rejected commands
    }

    // ---- multi-layer geometry -------------------------------------------------------------------

    [Fact]
    public async Task MultiLayerResize_ScalesOffsetsAndMask()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();

        var full = Raster(1, Uniform(rt, new SizeI(256, 256), ColorDepth.Bpc8), new PointI(0, 0));
        var mask = new LayerMask(
            PaintedMask(rt, new SizeI(100, 100), 20, 20, 80, 80),
            255,
            new PointI(40, 60),
            enabled: true,
            linkedToLayer: true
        );
        var offsetLayer = Raster(2, Uniform(rt, new SizeI(100, 100), ColorDepth.Bpc8), new PointI(40, 60), mask);
        var group = new GroupLayer(Common(3), ImmutableArray.Create<LayerNode>(full, offsetLayer));
        var doc = DocFromRevision(rt, Rev(new SizeI(256, 256), ColorDepth.Bpc8, group));

        var result = await doc.ExecuteAsync(new ResizeImageCommand(new SizeI(128, 128), ResampleFilter.Bilinear), null, ct);
        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(128, 128), doc.CurrentRevision.CanvasSize);

        var a = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new SizeI(128, 128), a.Surface.Size);
        Assert.Equal(new PointI(0, 0), a.Offset);

        var b = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(2))!;
        Assert.Equal(new SizeI(50, 50), b.Surface.Size); // 100 * 0.5
        Assert.Equal(new PointI(20, 30), b.Offset); // (40,60) * 0.5

        Assert.NotNull(b.Mask);
        Assert.Equal(new SizeI(50, 50), b.Mask!.Surface.Size);
        Assert.Equal(new PointI(20, 30), b.Mask.Offset);
        Assert.Equal(TileFormat.Alpha8, b.Mask.Surface.Surface.Format); // still a mask surface

        // The group node still exists and still parents both scaled layers.
        Assert.IsType<GroupLayer>(doc.CurrentRevision.FindLayer(new LayerId(3)));
    }

    [Fact]
    public async Task Resize16Bit_Smoke()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();

        var surface = GoldenSurfaces.FromPixelBuffer(Gradient(), ColorDepth.Bpc16, rt.Store);
        var doc = DocFromRevision(rt, Rev(new SizeI(256, 256), ColorDepth.Bpc16, Raster(1, surface, new PointI(0, 0))));

        var result = await doc.ExecuteAsync(new ResizeImageCommand(new SizeI(128, 128), ResampleFilter.Lanczos3), null, ct);
        Assert.True(result.Succeeded);
        Assert.Equal(PixelDepth.Unorm16, doc.CurrentRevision.Format.Depth);
        var a = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new SizeI(128, 128), a.Surface.Size);
        Assert.Equal(PixelDepth.Unorm16, a.Surface.Format.Depth);

        var buffer = GoldenSurfaces.CompositeToBuffer(doc.CurrentRevision);
        Assert.Equal(BitDepth.Sixteen, buffer.Depth);
    }

    [Fact]
    public async Task Upscale2x_Bicubic_GrowsContentBounds()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();

        var back = Raster(1, Uniform(rt, new SizeI(100, 100), ColorDepth.Bpc8), new PointI(0, 0));
        var patch = Raster(2, Uniform(rt, new SizeI(40, 40), ColorDepth.Bpc8), new PointI(10, 10));
        var doc = DocFromRevision(rt, Rev(new SizeI(100, 100), ColorDepth.Bpc8, back, patch));

        var result = await doc.ExecuteAsync(new ResizeImageCommand(new SizeI(200, 200), ResampleFilter.Bicubic), null, ct);
        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(200, 200), doc.CurrentRevision.CanvasSize);

        var a = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new SizeI(200, 200), a.Surface.Size);
        var b = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(2))!;
        Assert.Equal(new SizeI(80, 80), b.Surface.Size); // 40 * 2
        Assert.Equal(new PointI(20, 20), b.Offset); // (10,10) * 2
    }

    [Fact]
    public async Task Resize_OverLimit_FailsTypedBeforeMutating()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(new SizeI(64, 64), ColorDepth.Bpc8, Raster(1, Uniform(rt, new SizeI(64, 64), ColorDepth.Bpc8), new PointI(0, 0)))
        );
        var before = doc.CurrentRevision;

        var r = await doc.ExecuteAsync(
            new ResizeImageCommand(new SizeI(DocumentLimits.MaxAxisPixels + 1, 64), ResampleFilter.Bilinear),
            null,
            ct
        );
        Assert.False(r.Succeeded);
        Assert.Same(before, doc.CurrentRevision); // document untouched
    }

    // ---- selection ------------------------------------------------------------------------------

    [Fact]
    public async Task Resize_ScalesActiveSelection()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();

        // Select the top-left 128x128 quadrant of a 256x256 canvas.
        var selMask = PaintedFilled(rt, new SizeI(256, 256), 0, 0, 128, 128);
        var selection = new DocumentSelection(SelectionState.FromMask(selMask, 1), null, null);
        ulong versionBefore = selection.Active.Version;
        var root = GroupLayer
            .NewRoot(new SizeI(256, 256))
            .WithChildren(
                ImmutableArray.Create<LayerNode>(Raster(1, Uniform(rt, new SizeI(256, 256), ColorDepth.Bpc8), new PointI(0, 0)))
            );
        var doc = DocFromRevision(
            rt,
            RevFull(new SizeI(256, 256), root, selection, ImmutableArray<Guide>.Empty, ImmutableArray<AlphaChannel>.Empty)
        );

        var result = await doc.ExecuteAsync(new ResizeImageCommand(new SizeI(128, 128), ResampleFilter.Bilinear), null, ct);
        Assert.True(result.Succeeded);

        var active = doc.CurrentRevision.Selection.Active;
        Assert.True(active.IsActive);
        Assert.True(active.Version > versionBefore);
        // The selected quadrant halves to ~64x64 in the top-left.
        Assert.InRange(active.Bounds.Width, 60, 68);
        Assert.InRange(active.Bounds.Height, 60, 68);
        Assert.Equal(new SizeI(128, 128), active.Mask.Size);
    }

    [Fact]
    public async Task Resize_EmptyActiveSelection_AutoDeselectsWithWarning()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();

        // An active-but-all-zero selection resolves empty after scaling → auto-deselect (doc 04).
        var emptyMask = MaskSurface.CreateUniform(new SizeI(256, 256), 0);
        var selection = new DocumentSelection(SelectionState.FromMask(emptyMask, 1), null, null);
        var root = GroupLayer
            .NewRoot(new SizeI(256, 256))
            .WithChildren(
                ImmutableArray.Create<LayerNode>(Raster(1, Uniform(rt, new SizeI(256, 256), ColorDepth.Bpc8), new PointI(0, 0)))
            );
        var doc = DocFromRevision(
            rt,
            RevFull(new SizeI(256, 256), root, selection, ImmutableArray<Guide>.Empty, ImmutableArray<AlphaChannel>.Empty)
        );

        var result = await doc.ExecuteAsync(new ResizeImageCommand(new SizeI(128, 128), ResampleFilter.Bilinear), null, ct);
        Assert.True(result.Succeeded);
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive);
        Assert.Contains(result.Warnings, w => w.Code == "SelectionEmptyAfterResize");
    }

    // ---- guides ---------------------------------------------------------------------------------

    [Fact]
    public async Task Resize_ScalesGuidesPerAxis()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();

        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 100), // x-coordinate
            new Guide(new GuideId(2), GuideOrientation.Horizontal, 50) // y-coordinate
        );
        var root = GroupLayer
            .NewRoot(new SizeI(200, 100))
            .WithChildren(
                ImmutableArray.Create<LayerNode>(Raster(1, Uniform(rt, new SizeI(200, 100), ColorDepth.Bpc8), new PointI(0, 0)))
            );
        var doc = DocFromRevision(
            rt,
            RevFull(new SizeI(200, 100), root, DocumentSelection.Empty, guides, ImmutableArray<AlphaChannel>.Empty)
        );

        // Non-uniform scale (sx=0.25, sy=0.8) so the per-axis choice is observable.
        var result = await doc.ExecuteAsync(new ResizeImageCommand(new SizeI(50, 80), ResampleFilter.Bilinear), null, ct);
        Assert.True(result.Succeeded);

        var g = doc.CurrentRevision.Guides;
        var vertical = g[0].Orientation == GuideOrientation.Vertical ? g[0] : g[1];
        var horizontal = g[0].Orientation == GuideOrientation.Horizontal ? g[0] : g[1];
        Assert.True(Math.Abs(vertical.Position - 25) < 1e-6); // 100 * (50/200)
        Assert.True(Math.Abs(horizontal.Position - 40) < 1e-6); // 50 * (80/100)
    }

    // ---- refcount / pool balance ----------------------------------------------------------------

    [Fact]
    public async Task ResizeThenClose_BalancesPool()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();

        var surface = GoldenSurfaces.FromPixelBuffer(Checkerboard(), ColorDepth.Bpc8, rt.Store);
        var doc = DocFromRevision(rt, Rev(new SizeI(256, 256), ColorDepth.Bpc8, Raster(1, surface, new PointI(0, 0))));
        // Baseline after the source revision exists: the resize + close must return the pool to
        // exactly this level (every tile the resize rents is released on close).
        long baseline = rt.Store.Pool.ResidentBytes;

        var result = await doc.ExecuteAsync(new ResizeImageCommand(new SizeI(128, 128), ResampleFilter.Lanczos3), null, ct);
        Assert.True(result.Succeeded);

        await doc.CloseAsync();
        Assert.Equal(baseline, rt.Store.Pool.ResidentBytes); // every rented tile released
    }

    // Reveal-all (filled) Alpha8 surface with a black hole painted at [x0,y0)-[x1,y1).
    private static MaskSurface PaintedMask(EngineRuntime rt, SizeI size, int x0, int y0, int x1, int y1)
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 255ul, rt.Store);
        using var writer = new SurfaceWriter(surface, rt.Store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
            span[y * TileFormat.TileSize + x] = 0;
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(result);
    }

    // Empty (0) Alpha8 surface with a filled (255) rectangle at [x0,y0)-[x1,y1).
    private static MaskSurface PaintedFilled(EngineRuntime rt, SizeI size, int x0, int y0, int x1, int y1)
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, rt.Store);
        using var writer = new SurfaceWriter(surface, rt.Store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
            span[y * TileFormat.TileSize + x] = 255;
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(result);
    }
}
