using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Selections;

file static class ShapeTestDoc
{
    public static (EngineRuntime Engine, Document Document) New(int width, int height)
    {
        var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = engine
            .Documents.CreateAsync(
                new SizeI(width, height),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                TestContext.Current.CancellationToken
            )
            .GetAwaiter()
            .GetResult();
        return (engine, doc);
    }

    public static (EngineRuntime Engine, Document Document) WithSelection(int width, int height, MaskSurface mask)
    {
        var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var size = new SizeI(width, height);
        var format = ColorMapping.ToTileFormat(ColorDepth.Bpc8);
        var content = TileSurface.CreateUniform(
            size,
            format,
            ColorMapping.ResolveFill(BackgroundFill.White, format),
            engine.Store
        );
        var background = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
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
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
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
            selection,
            null,
            0
        );
        return (engine, new Document(engine, DocumentId.New(), rev0));
    }
}

public sealed class ShapeRasterizerTests
{
    private static TileStore Store() => TileStore.CreateForTests(64L * 1024 * 1024);

    // Rasterize keeping the freshly-written After tiles alive so the mask can be sampled; only the
    // uniform-0 Before pre-images are released (Dispose without ReleaseAfters), matching the combine
    // fixtures elsewhere in this suite.
    private static MaskSurface Rasterize(SelectionShape shape, SizeI canvas, bool antiAlias, TileStore store)
    {
        var deltas = new List<TileDeltaSet>();
        var mask = ShapeRasterizer.Rasterize(shape, canvas, antiAlias, store, deltas.Add);
        foreach (var d in deltas)
            d.Dispose();
        return mask;
    }

    private static MaskSurface Feather(MaskSurface m, double sigma, TileStore store)
    {
        var deltas = new List<TileDeltaSet>();
        var blurred = SelectionKernels.GaussianBlurMask(m, sigma, MaskCombine.TightBounds(m), store, deltas.Add);
        foreach (var d in deltas)
            d.Dispose();
        return blurred;
    }

    private static MaskSurface Combine(MaskSurface a, MaskSurface b, SelectionCombineMode mode, SizeI size, TileStore store)
    {
        var combined = MaskCombine.Combine(a, b, mode, new RectI(0, 0, size.Width, size.Height), store, out var delta);
        delta.Dispose();
        return combined;
    }

    private static MaskSurface SolidRect(TileStore store, SizeI size, RectI rect)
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

    private static int Sample(MaskSurface m, int x, int y)
    {
        var tile = new TileIndex(x / TileFormat.TileSize, y / TileFormat.TileSize);
        if (m.Surface.TryGetUniform(tile, out var v))
            return (byte)v;
        using var lease = m.Surface.ReadTile(tile);
        return lease.Pixels[((y % TileFormat.TileSize) * TileFormat.TileSize) + (x % TileFormat.TileSize)];
    }

    private static int SelectionSample(Document doc, int x, int y) => Sample(doc.CurrentRevision.Selection.Active.Mask, x, y);

    private static double MaskSum(MaskSurface m, SizeI size)
    {
        double sum = 0;
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var tile = new TileIndex(tx, ty);
            int bx = tx * TileFormat.TileSize,
                by = ty * TileFormat.TileSize;
            int cols = Math.Min(TileFormat.TileSize, size.Width - bx);
            int rows = Math.Min(TileFormat.TileSize, size.Height - by);
            if (m.Surface.TryGetUniform(tile, out var v))
            {
                sum += (byte)v / 255.0 * cols * rows;
                continue;
            }
            using var lease = m.Surface.ReadTile(tile);
            var px = lease.Pixels;
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                sum += px[(r * TileFormat.TileSize) + c] / 255.0;
        }
        return sum;
    }

    private static double OracleEllipseArea(RectD b, int ss)
    {
        double rx = b.Width / 2,
            ry = b.Height / 2,
            cx = b.X + rx,
            cy = b.Y + ry;
        int x0 = (int)Math.Floor(b.X),
            x1 = (int)Math.Ceiling(b.X + b.Width);
        int y0 = (int)Math.Floor(b.Y),
            y1 = (int)Math.Ceiling(b.Y + b.Height);
        double area = 0;
        for (int py = y0; py < y1; py++)
        for (int px = x0; px < x1; px++)
        {
            int inside = 0;
            for (int j = 0; j < ss; j++)
            for (int i = 0; i < ss; i++)
            {
                double sx = px + ((i + 0.5) / ss),
                    sy = py + ((j + 0.5) / ss);
                double dx = (sx - cx) / rx,
                    dy = (sy - cy) / ry;
                if ((dx * dx) + (dy * dy) <= 1.0)
                    inside++;
            }
            area += (double)inside / (ss * ss);
        }
        return area;
    }

    private static PolygonShape FivePointStar(double cx, double cy, double radius)
    {
        // {5/2} pentagram: vertices stepped by 144 degrees, connected consecutively (auto-closed).
        // Self-intersecting, so the central pentagon has winding number 2 — filled only under nonzero.
        var pts = ImmutableArray.CreateBuilder<PointD>(5);
        for (int k = 0; k < 5; k++)
        {
            double a = (-Math.PI / 2) + (k * 4 * Math.PI / 5);
            pts.Add(new PointD(cx + (radius * Math.Cos(a)), cy + (radius * Math.Sin(a))));
        }
        return new PolygonShape(pts.MoveToImmutable());
    }

    [Fact]
    public void Ellipse_AnalyticCoverage_MatchesSupersampledOracleWithin1()
    {
        var store = Store();
        var bounds = new RectD(8, 8, 200, 120);
        var mask = Rasterize(new EllipseShape(bounds), new SizeI(256, 256), antiAlias: true, store);
        double area = MaskSum(mask, new SizeI(256, 256));
        double oracle = OracleEllipseArea(bounds, 16);
        Assert.True(Math.Abs(area - oracle) / oracle < 0.005, $"area {area} vs oracle {oracle}");
        Assert.Equal(255, Sample(mask, 108, 68)); // deep interior fully covered
        Assert.Equal(0, Sample(mask, 4, 4)); // corner outside the ellipse
    }

    [Fact]
    public void RoundedRectangle_CutsItsCornersAndKeepsItsSides()
    {
        var store = Store();
        var size = new SizeI(100, 100);
        var mask = Rasterize(new RoundedRectangleShape(new RectD(10, 10, 60, 40), 10), size, true, store);

        // A rectangle less the four corners a radius-10 quarter circle leaves outside: (4 - pi) r^2.
        double expected = (60 * 40) - ((4 - Math.PI) * 100);
        double area = MaskSum(mask, size);
        // The corners are flattened to the ellipse's 0.2 px chord bound, so the same 0.5% as its oracle test.
        Assert.True(Math.Abs(area - expected) / expected < 0.005, $"area {area} vs {expected}");
        Assert.Equal(0, Sample(mask, 10, 10)); // the cut corner
        Assert.Equal(255, Sample(mask, 40, 10)); // the straight top side
        Assert.Equal(255, Sample(mask, 10, 30)); // the straight left side
        Assert.Equal(255, Sample(mask, 20, 20)); // the arc's centre
    }

    [Fact]
    public void RoundedRectangle_RadiusIsCappedAtHalfTheShorterSide()
    {
        var store = Store();
        var size = new SizeI(64, 64);
        var capped = Rasterize(new RoundedRectangleShape(new RectD(10, 10, 40, 20), 500), size, true, store);
        var stadium = Rasterize(new RoundedRectangleShape(new RectD(10, 10, 40, 20), 10), size, true, store);

        Assert.Equal(MaskSum(stadium, size), MaskSum(capped, size), 6);
        double pill = (40 * 20) - ((4 - Math.PI) * 100);
        Assert.True(Math.Abs(MaskSum(capped, size) - pill) / pill < 0.005);
    }

    [Fact]
    public void RoundedRectangle_WithNoRadius_IsTheRectangle()
    {
        var store = Store();
        var size = new SizeI(64, 64);
        var rounded = Rasterize(new RoundedRectangleShape(new RectD(8.5, 4, 30, 20), 0), size, true, store);
        var square = Rasterize(new RectangleShape(new RectD(8.5, 4, 30, 20)), size, true, store);

        Assert.Equal(MaskSum(square, size), MaskSum(rounded, size), 6);
        Assert.Equal(Sample(square, 8, 4), Sample(rounded, 8, 4));
    }

    [Fact]
    public void PolygonSelfIntersection_UsesNonzeroWinding()
    {
        var store = Store();
        var star = Rasterize(FivePointStar(64, 64, 50), new SizeI(128, 128), true, store);
        Assert.Equal(255, Sample(star, 64, 64)); // center filled under nonzero winding
    }

    [Fact]
    public void Rectangle_ExactFractionalCoverage_OnSubPixelEdges()
    {
        var store = Store();
        var size = new SizeI(128, 64);
        // Left edge at x=8.5, right edge at x=108.5; full canvas height.
        var mask = Rasterize(new RectangleShape(new RectD(8.5, 0, 100, 64)), size, true, store);
        Assert.Equal(255, Sample(mask, 50, 30)); // interior fully covered
        Assert.Equal(0, Sample(mask, 7, 30)); // left of the left edge
        Assert.Equal(128, Sample(mask, 8, 30)); // left rim: 0.5 coverage -> round(127.5)=128
        Assert.Equal(128, Sample(mask, 108, 30)); // right rim: 0.5 coverage
        Assert.Equal(0, Sample(mask, 109, 30)); // right of the right edge
    }

    [Fact]
    public void AntiAliasFalse_ThresholdsAtFiftyPercent_BinaryCoverageOnly()
    {
        var store = Store();
        // Left rim coverage 0.6 (>=0.5) must round up to fully selected.
        var over = Rasterize(new RectangleShape(new RectD(8.4, 0, 50, 32)), new SizeI(64, 32), false, store);
        Assert.Equal(255, Sample(over, 8, 16));
        // Left rim coverage 0.4 (<0.5) must drop to unselected.
        var under = Rasterize(new RectangleShape(new RectD(8.6, 0, 50, 32)), new SizeI(64, 32), false, store);
        Assert.Equal(0, Sample(under, 8, 16));

        // Every pixel of a hard-edged ellipse is strictly 0 or 255.
        var size = new SizeI(64, 48);
        var ellipse = Rasterize(new EllipseShape(new RectD(4, 4, 40, 30)), size, false, store);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var tile = new TileIndex(tx, ty);
            int bx = tx * TileFormat.TileSize,
                by = ty * TileFormat.TileSize;
            int cols = Math.Min(TileFormat.TileSize, size.Width - bx);
            int rows = Math.Min(TileFormat.TileSize, size.Height - by);
            if (ellipse.Surface.TryGetUniform(tile, out var v))
            {
                Assert.True((byte)v == 0 || (byte)v == 255);
                continue;
            }
            using var lease = ellipse.Surface.ReadTile(tile);
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                byte b = lease.Pixels[(r * TileFormat.TileSize) + c];
                Assert.True(b == 0 || b == 255, $"pixel ({bx + c},{by + r}) = {b}");
            }
        }
    }

    [Theory]
    [InlineData(1e-170)] // its square is 0
    [InlineData(1e-150)]
    [InlineData(0.05)]
    public void Feather_NarrowerThanAPixel_LeavesTheMask(double sigma)
    {
        var store = Store();
        var mask = Rasterize(new RectangleShape(new RectD(10, 12, 40, 30)), new SizeI(100, 90), true, store);

        var feathered = Feather(mask, sigma, store);

        for (int y = 0; y < 90; y++)
        for (int x = 0; x < 100; x++)
            Assert.Equal(Sample(mask, x, y), Sample(feathered, x, y));
    }

    [Fact]
    public void GaussianFeatherKernel_PreservesUniformInterior()
    {
        var store = Store();
        // A rect large relative to the feather radius: the interior far from any edge must survive the
        // blur at full 255 (kernel taps sum to exactly 65536 — no quantization droop).
        var region = Rasterize(new RectangleShape(new RectD(20, 20, 60, 60)), new SizeI(128, 128), true, store);
        var feathered = Feather(region, sigma: 3, store);
        Assert.Equal(255, Sample(feathered, 50, 50)); // deep interior unchanged
        // The feathered edge is a soft ramp: strictly between 0 and 255 across the boundary.
        int edge = Sample(feathered, 20, 50);
        Assert.True(edge > 0 && edge < 255, $"edge sample = {edge}");
    }

    [Fact]
    public void Feather_AppliedBeforeCombine_PreservesExistingHardEdge()
    {
        var store = Store();
        var size = new SizeI(48, 48);
        // Existing selection A: solid rect with a hard left edge at x=8.
        var a = SolidRect(store, size, new RectI(8, 8, 12, 32));
        // New region B: a rect far to the right.
        var bShape = new RectangleShape(new RectD(30, 8, 10, 32));
        var bRegion = Rasterize(bShape, size, true, store);

        double sigma = 3; // radius 9
        // Photoshop / committed order: feather the NEW region, THEN union it in. A stays hard.
        var featherB = Feather(bRegion, sigma, store);
        var beforeOrder = Combine(a, featherB, SelectionCombineMode.Add, size, store);
        // Wrong order: union first, then feather the whole thing — softens A's hard edge outward.
        var union = Combine(a, bRegion, SelectionCombineMode.Add, size, store);
        var afterOrder = Feather(union, sigma, store);

        // Just outside A's left edge, out of B's feather reach: the two orders disagree.
        Assert.Equal(0, Sample(beforeOrder, 6, 24));
        Assert.True(Sample(afterOrder, 6, 24) > 0);
        Assert.NotEqual(Sample(beforeOrder, 6, 24), Sample(afterOrder, 6, 24));
    }

    [Fact]
    public async Task SetSelectionShape_MarqueeReplace_ThenLassoAdd_CombinesAndBumpsVersion()
    {
        var (engine, doc) = ShapeTestDoc.New(64, 64);
        var ct = TestContext.Current.CancellationToken;
        try
        {
            await doc.ExecuteAsync(
                new SetSelectionShapeCommand(new RectangleShape(new RectD(8, 8, 20, 20)), SelectionCombineMode.Replace),
                null,
                ct
            );
            Assert.True(doc.CurrentRevision.Selection.Active.IsActive);
            ulong v1 = doc.CurrentRevision.Selection.Active.Version;
            Assert.Equal(255, SelectionSample(doc, 15, 15)); // inside the marquee
            Assert.Equal(0, SelectionSample(doc, 47, 47)); // outside

            var triangle = new PolygonShape(ImmutableArray.Create(new PointD(40, 40), new PointD(55, 40), new PointD(47, 55)));
            await doc.ExecuteAsync(new SetSelectionShapeCommand(triangle, SelectionCombineMode.Add), null, ct);
            ulong v2 = doc.CurrentRevision.Selection.Active.Version;
            Assert.True(v2 > v1); // version bumped on the new active mask
            Assert.Equal(255, SelectionSample(doc, 15, 15)); // marquee kept by the union
            Assert.Equal(255, SelectionSample(doc, 47, 45)); // lasso region now selected
        }
        finally
        {
            await engine.Documents.CloseAsync(doc.Id);
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task SetSelectionShape_OffCanvasRect_AutoDeselectsWithWarning()
    {
        var (engine, doc) = ShapeTestDoc.New(64, 64);
        var ct = TestContext.Current.CancellationToken;
        try
        {
            var result = await doc.ExecuteAsync(
                new SetSelectionShapeCommand(new RectangleShape(new RectD(100, 100, 20, 20)), SelectionCombineMode.Replace),
                null,
                ct
            );
            Assert.True(result.Succeeded);
            Assert.False(doc.CurrentRevision.Selection.Active.IsActive); // nothing selected -> deselect
            Assert.Contains(result.Warnings, w => w.Code == "NoPixelsSelected");
        }
        finally
        {
            await engine.Documents.CloseAsync(doc.Id);
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task SetSelectionShape_FeathersBeforeCombine_MatchesHandBuiltOrder()
    {
        var store = Store();
        var size = new SizeI(48, 48);
        var a = SolidRect(store, size, new RectI(8, 8, 12, 32));
        var (engine, doc) = ShapeTestDoc.WithSelection(48, 48, a);
        var ct = TestContext.Current.CancellationToken;
        try
        {
            var bShape = new RectangleShape(new RectD(30, 8, 10, 32));
            await doc.ExecuteAsync(
                new SetSelectionShapeCommand(
                    bShape,
                    SelectionCombineMode.Add,
                    antiAlias: true,
                    featherRadius: 6 // sigma = 3
                ),
                null,
                ct
            );
            var result = doc.CurrentRevision.Selection.Active.Mask;

            // Hand-build both orders in a scratch store for comparison.
            var scratch = Store();
            var a2 = SolidRect(scratch, size, new RectI(8, 8, 12, 32));
            var bRegion = Rasterize(bShape, size, true, scratch);
            var featherB = Feather(bRegion, 3, scratch);
            var beforeOrder = Combine(a2, featherB, SelectionCombineMode.Add, size, scratch);
            var union = Combine(a2, bRegion, SelectionCombineMode.Add, size, scratch);
            var afterOrder = Feather(union, 3, scratch);

            // The command must match feather-before-combine at A's preserved hard edge, not after.
            Assert.Equal(Sample(beforeOrder, 6, 24), Sample(result, 6, 24));
            Assert.Equal(0, Sample(result, 6, 24));
            Assert.True(Sample(afterOrder, 6, 24) > 0);
            // And it must actually have feathered B (soft ramp on B's left edge).
            int bEdge = Sample(result, 29, 24);
            Assert.True(bEdge > 0 && bEdge < 255, $"B edge = {bEdge}");
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task SetSelectionFromMask_OversizeMask_ClipsToCanvas()
    {
        var store = Store();
        // Author-supplied mask larger than the canvas; only the on-canvas region should select.
        var oversize = SolidRect(store, new SizeI(128, 128), new RectI(16, 16, 96, 96));
        var (engine, doc) = ShapeTestDoc.New(64, 64);
        var ct = TestContext.Current.CancellationToken;
        try
        {
            await doc.ExecuteAsync(new SetSelectionFromMaskCommand(oversize, SelectionCombineMode.Replace), null, ct);
            Assert.True(doc.CurrentRevision.Selection.Active.IsActive);
            Assert.Equal(255, SelectionSample(doc, 40, 40)); // inside both mask and canvas
            Assert.Equal(0, SelectionSample(doc, 8, 8)); // inside canvas, outside mask
            var bounds = doc.CurrentRevision.Selection.Active.Bounds;
            Assert.True(bounds.Right <= 64 && bounds.Bottom <= 64); // clipped to canvas
        }
        finally
        {
            await engine.Documents.CloseAsync(doc.Id);
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task RasterizeAndFeather_ViaCommand_ReturnsPoolToBaselineOnClose()
    {
        var (engine, doc) = ShapeTestDoc.New(128, 128);
        var ct = TestContext.Current.CancellationToken;
        long baseline = engine.Store.Pool.ResidentBytes;
        try
        {
            await doc.ExecuteAsync(
                new SetSelectionShapeCommand(
                    new EllipseShape(new RectD(16, 16, 80, 64)),
                    SelectionCombineMode.Replace,
                    antiAlias: true,
                    featherRadius: 8
                ),
                null,
                ct
            );
            Assert.True(doc.CurrentRevision.Selection.Active.IsActive);
        }
        finally
        {
            await engine.Documents.CloseAsync(doc.Id);
            Assert.Equal(baseline, engine.Store.Pool.ResidentBytes);
            await engine.DisposeAsync();
        }
    }
}
