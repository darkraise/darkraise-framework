using System.Collections.Immutable;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Viewports;
using Xunit;

namespace Darkraise.Imaging.Tests.Selections;

public sealed class OutlineExtractorTests
{
    private const int TileSize = TileFormat.TileSize;

    // --- fixtures ------------------------------------------------------------------------------

    private static TileStore Store() => TileStore.CreateForTests(64L * 1024 * 1024);

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static MaskSurface Disc(SizeI canvas, RectD bounds, TileStore store)
    {
        var deltas = new List<TileDeltaSet>();
        var mask = ShapeRasterizer.Rasterize(new EllipseShape(bounds), canvas, antiAlias: true, store, deltas.Add);
        foreach (var d in deltas)
            d.Dispose();
        return mask;
    }

    private static MaskSurface Rect(SizeI canvas, RectD rect, TileStore store)
    {
        var deltas = new List<TileDeltaSet>();
        var mask = ShapeRasterizer.Rasterize(new RectangleShape(rect), canvas, antiAlias: true, store, deltas.Add);
        foreach (var d in deltas)
            d.Dispose();
        return mask;
    }

    // A deterministic ~50%-density speckle: every pixel is set or clear by a fixed integer hash, so the
    // contour is maximal and reproducible across runs (no RNG state).
    private static MaskSurface Speckle(SizeI size, TileStore store, uint seed)
    {
        var src = MaskSurface.CreateUniform(size, 0);
        using var w = new SurfaceWriter(src.Surface, store);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = w.GetTileSpan(new TileIndex(tx, ty));
            int bx = tx * TileSize,
                by = ty * TileSize;
            int cols = Math.Min(TileSize, size.Width - bx);
            int rows = Math.Min(TileSize, size.Height - by);
            for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
                span[(y * TileSize) + x] = (Hash((uint)(bx + x), (uint)(by + y), seed) & 1u) == 0u ? (byte)255 : (byte)0;
        }
        var mask = MaskSurface.FromSurface(w.Complete(out var delta));
        delta.Dispose();
        return mask;
    }

    private static uint Hash(uint x, uint y, uint seed)
    {
        uint h = (x * 374761393u) + (y * 668265263u) + (seed * 362437u);
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    private static DocumentRevision Revision(
        MaskSurface? mask,
        SizeI size,
        ulong version,
        bool active = true,
        QuickMaskState? quickMask = null
    )
    {
        var root = GroupLayer.NewRoot(size);
        var state = active && mask is not null ? SelectionState.FromMask(mask, version) : SelectionState.None;
        var selection = new DocumentSelection(state, null, quickMask);
        return new DocumentRevision(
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
    }

    private static int Vertices(SelectionOutline o)
    {
        int n = 0;
        foreach (var pl in o.Polylines)
            n += pl.Points.Length;
        return n;
    }

    // --- brief step 1: round-trip + cross-tile ------------------------------------------------

    [Fact]
    public void Extract_RoundTrips_RasterizedOutlineMatchesThresholdedMask()
    {
        var store = Store();
        var canvas = new SizeI(200, 200);
        var sel = Disc(canvas, new RectD(50, 50, 100, 100), store); // centred disc, radius 50

        var outline = SelectionOutlineExtractor.Extract(Revision(sel, canvas, 1), new RectI(0, 0, 200, 200), level: 0);

        Assert.All(outline.Polylines, pl => Assert.True(pl.IsClosed)); // the disc contour closes

        var reRaster = RasterizePolylines(outline.Polylines, canvas);
        var thresholded = Threshold50(sel, canvas);
        Assert.True(
            AgreementOutside1pxBand(reRaster, thresholded, canvas) >= 0.999,
            "filled outline must reproduce the thresholded mask outside the 1-px contour band"
        );
    }

    [Fact]
    public void Extract_VertexBudgetExceeded_FallsBackToCoarserLevel_SetsTruncated()
    {
        var store = Store();
        var canvas = new SizeI(512, 512);
        var sel = Speckle(canvas, store, seed: 0x9E3779B9); // maximal contour: over budget at level 0
        var rev = Revision(sel, canvas, 1);
        var view = new RectI(0, 0, 512, 512);

        var outline = SelectionOutlineExtractor.Extract(rev, view, level: 0); // recurses until under budget
        Assert.True(outline.IsTruncated); // budget tripped => coarser fallback flagged
        Assert.True(Vertices(outline) <= 100_000, $"returned {Vertices(outline)} vertices");

        // Starting two levels coarser is under budget (the speckle's corner vertices count too, so one
        // level is not enough): not flagged, and no more vertices than the truncated result, which fell
        // back to at least this coarse a level.
        var coarser = SelectionOutlineExtractor.Extract(rev, view, level: 2);
        Assert.False(coarser.IsTruncated);
        Assert.True(Vertices(coarser) <= Vertices(outline));
    }

    [Fact]
    public void Extract_DiscSpanningTileBoundary_StitchesIntoOneClosedPolyline()
    {
        var store = Store();
        var canvas = new SizeI(512, 512);
        // Disc centred on the (256,256) tile corner: its contour crosses both tile seams.
        var sel = Disc(canvas, new RectD(156, 156, 200, 200), store);

        var outline = SelectionOutlineExtractor.Extract(Revision(sel, canvas, 1), new RectI(0, 0, 512, 512), level: 0);

        Assert.Single(outline.Polylines); // cross-tile edges stitched into ONE loop
        Assert.True(outline.Polylines[0].IsClosed);
    }

    // --- clip behaviour -----------------------------------------------------------------------

    [Fact]
    public void Extract_ContourLeavingClip_BecomesOpenPolyline()
    {
        var store = Store();
        var canvas = new SizeI(200, 200);
        var sel = Disc(canvas, new RectD(50, 50, 100, 100), store); // disc spans x in [50,150]

        // A narrow viewport: even inflated by the 64-px margin its right edge (x=74) cuts the disc.
        var outline = SelectionOutlineExtractor.Extract(Revision(sel, canvas, 1), new RectI(0, 0, 10, 200), level: 0);

        var pl = Assert.Single(outline.Polylines);
        Assert.False(pl.IsClosed); // the arc runs off the clip => open
        var pts = pl.Points.Span;
        Assert.InRange(pts[0].X, 73f, 77f); // both endpoints sit on the clip's right margin
        Assert.InRange(pts[^1].X, 73f, 77f);
    }

    [Fact]
    public void Extract_SelectAll_YieldsClosedRectangleAtCanvasBounds()
    {
        var canvas = new SizeI(200, 200);
        var sel = MaskSurface.CreateUniform(canvas, 255); // uniform full-canvas selection

        var outline = SelectionOutlineExtractor.Extract(Revision(sel, canvas, 1), new RectI(0, 0, 200, 200), level: 0);

        var pl = Assert.Single(outline.Polylines);
        Assert.True(pl.IsClosed);
        Assert.Equal(4, pl.Points.Length);
        var (minX, minY, maxX, maxY) = Bounds(pl.Points.Span);
        Assert.Equal(0f, minX);
        Assert.Equal(0f, minY);
        Assert.Equal(200f, maxX);
        Assert.Equal(200f, maxY);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Extract_RectSelection_RunsAlongItsPixelEdgesWithSquareCorners(int level)
    {
        // A zoomed-in canvas shows a bevelled corner as a rounded one, and a contour through pixel
        // centres as ants half a pixel off the selection.
        var store = Store();
        var canvas = new SizeI(200, 200);
        var sel = Rect(canvas, new RectD(10, 10, 30, 20), store);

        var outline = SelectionOutlineExtractor.Extract(Revision(sel, canvas, 1), new RectI(0, 0, 200, 200), level);

        var pl = Assert.Single(outline.Polylines);
        Assert.True(pl.IsClosed);
        Assert.Equal(
            new HashSet<Vector2> { new(10, 10), new(40, 10), new(40, 30), new(10, 30) },
            new HashSet<Vector2>(pl.Points.ToArray())
        );
    }

    [Fact]
    public void Extract_Disc_IsAStaircaseOfPixelEdges()
    {
        var store = Store();
        var canvas = new SizeI(200, 200);
        var sel = Disc(canvas, new RectD(50, 50, 100, 100), store);

        var outline = SelectionOutlineExtractor.Extract(Revision(sel, canvas, 1), new RectI(0, 0, 200, 200), level: 0);

        foreach (var pl in outline.Polylines)
        {
            var pts = pl.Points.Span;
            for (int i = 0; i < pts.Length; i++)
            {
                var a = pts[i];
                var b = pts[(i + 1) % pts.Length];
                Assert.True(a.X == b.X || a.Y == b.Y, $"diagonal segment {a} -> {b}");
                Assert.Equal(MathF.Round(a.X), a.X);
                Assert.Equal(MathF.Round(a.Y), a.Y);
            }
        }
    }

    // --- Document delivery: suppression + cache-key regression --------------------------------

    [Fact]
    public async Task GetSelectionOutline_QuickMaskOn_ReturnsNull()
    {
        var store = Store();
        var canvas = new SizeI(128, 128);
        var mask = Disc(canvas, new RectD(30, 30, 60, 60), store);
        await using var engine = NewEngine();
        var doc = new Document(engine, DocumentId.New(), Revision(mask, canvas, 1));
        try
        {
            var qm = Revision(mask, canvas, 1, quickMask: new QuickMaskState(mask, new ColorRgba(255, 0, 0, 255), 0.5f));
            Assert.Null(doc.GetSelectionOutline(qm, new RectI(0, 0, 128, 128), 0));
        }
        finally
        {
            await doc.CloseAsync();
        }
    }

    [Fact]
    public async Task GetSelectionOutline_NoActiveSelection_ReturnsNull()
    {
        var canvas = new SizeI(128, 128);
        await using var engine = NewEngine();
        var doc = new Document(engine, DocumentId.New(), Revision(null, canvas, 0, active: false));
        try
        {
            var none = Revision(null, canvas, 0, active: false);
            Assert.Null(doc.GetSelectionOutline(none, new RectI(0, 0, 128, 128), 0));
        }
        finally
        {
            await doc.CloseAsync();
        }
    }

    [Fact]
    public async Task GetSelectionOutline_SameVersionDifferentMask_ProducesDistinctOutlines()
    {
        // The S3 ledger watch: two revisions built outside a document's counter can carry the same
        // Version, so a Version-only cache key would serve the old ants for the new mask. The key includes
        // the mask's reference identity, so two masks sharing Version=1 must not collide.
        var store = Store();
        var canvas = new SizeI(256, 256);
        var maskA = Disc(canvas, new RectD(100, 100, 80, 80), store);
        var maskB = Rect(canvas, new RectD(10, 10, 50, 50), store);
        var revA = Revision(maskA, canvas, 1);
        var revB = Revision(maskB, canvas, 1);
        Assert.Equal(revA.Selection.Active.Version, revB.Selection.Active.Version); // same Version number

        await using var engine = NewEngine();
        var doc = new Document(engine, DocumentId.New(), revA);
        try
        {
            var view = new RectI(0, 0, 256, 256);
            var oA = doc.GetSelectionOutline(revA, view, 0);
            var oAagain = doc.GetSelectionOutline(revA, view, 0);
            var oB = doc.GetSelectionOutline(revB, view, 0);

            Assert.NotNull(oA);
            Assert.NotNull(oB);
            Assert.Same(oA, oAagain); // same mask => cache hit (identical instance)
            Assert.NotSame(oA, oB); // different mask, same Version => NOT served from A's entry

            var ba = Bounds(oA!.Polylines[0].Points.Span);
            var bb = Bounds(oB!.Polylines[0].Points.Span);
            Assert.NotEqual(ba, bb); // the two shapes really produce different geometry
        }
        finally
        {
            await doc.CloseAsync();
        }
    }

    // --- viewport-frame integration -----------------------------------------------------------

    [Fact]
    public async Task SetSelection_DeliversOutlineOnSubsequentViewportFrame()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        var outlines = new List<SelectionOutline?>();
        var vp = doc.CreateViewport(
            new ViewportSpec(new RectD(0, 0, 256, 256), 1.0, new SizeI(256, 256), MonitorProfileId.Default)
        );
        vp.FrameAvailable += f =>
        {
            lock (outlines)
                outlines.Add(f.Selection);
            f.Dispose();
        };

        await doc.ExecuteAsync(
            new SetSelectionShapeCommand(new EllipseShape(new RectD(64, 64, 128, 128)), SelectionCombineMode.Replace),
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(
            await WaitFor(() =>
            {
                lock (outlines)
                    return outlines.Exists(o => o is not null);
            })
        );
        SelectionOutline? delivered;
        lock (outlines)
            delivered = outlines.Find(o => o is not null);
        Assert.NotNull(delivered);
        Assert.False(delivered!.Polylines.IsDefaultOrEmpty); // real ants geometry rode the frame
    }

    private static async Task<bool> WaitFor(Func<bool> cond, int ms = 30000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (cond())
                return true;
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        return cond();
    }

    // --- round-trip helpers -------------------------------------------------------------------

    private static (float MinX, float MinY, float MaxX, float MaxY) Bounds(ReadOnlySpan<Vector2> pts)
    {
        float minX = float.MaxValue,
            minY = float.MaxValue,
            maxX = float.MinValue,
            maxY = float.MinValue;
        foreach (var p in pts)
        {
            minX = Math.Min(minX, p.X);
            minY = Math.Min(minY, p.Y);
            maxX = Math.Max(maxX, p.X);
            maxY = Math.Max(maxY, p.Y);
        }
        return (minX, minY, maxX, maxY);
    }

    private static bool[] RasterizePolylines(ImmutableArray<SelectionPolyline> polys, SizeI size)
    {
        var inside = new bool[size.Width * size.Height];
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x < size.Width; x++)
            if (PointInPolylines(polys, x + 0.5, y + 0.5))
                inside[(y * size.Width) + x] = true;
        return inside;
    }

    // Even-odd fill via horizontal ray casting with the half-open edge convention (an edge counts when
    // exactly one endpoint is strictly above the ray), which is robust to vertices lying on the ray.
    private static bool PointInPolylines(ImmutableArray<SelectionPolyline> polys, double px, double py)
    {
        bool c = false;
        foreach (var pl in polys)
        {
            var pts = pl.Points.Span;
            int n = pts.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                var pi = pts[i];
                var pj = pts[j];
                if ((pi.Y > py) != (pj.Y > py))
                {
                    double xint = pj.X + ((py - pj.Y) / (pi.Y - pj.Y) * (pi.X - pj.X));
                    if (px < xint)
                        c = !c;
                }
            }
        }
        return c;
    }

    private static bool[] Threshold50(MaskSurface m, SizeI size)
    {
        var b = new bool[size.Width * size.Height];
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x < size.Width; x++)
            b[(y * size.Width) + x] = SampleMask(m, x, y) >= 128;
        return b;
    }

    private static int SampleMask(MaskSurface m, int x, int y)
    {
        var tile = new TileIndex(x / TileSize, y / TileSize);
        if (m.Surface.TryGetUniform(tile, out var v))
            return (byte)v;
        using var lease = m.Surface.ReadTile(tile);
        return lease.Pixels[((y % TileSize) * TileSize) + (x % TileSize)];
    }

    // Agreement over pixels not within Chebyshev distance 1 of a threshold boundary — the 1-px band
    // where a half-pixel contour is legitimately ambiguous.
    private static double AgreementOutside1pxBand(bool[] a, bool[] b, SizeI size)
    {
        int w = size.Width,
            h = size.Height;
        var band = new bool[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            bool v = b[(y * w) + x];
            bool edge =
                (x > 0 && b[(y * w) + x - 1] != v)
                || (x < w - 1 && b[(y * w) + x + 1] != v)
                || (y > 0 && b[((y - 1) * w) + x] != v)
                || (y < h - 1 && b[((y + 1) * w) + x] != v);
            if (!edge)
                continue;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx,
                    ny = y + dy;
                if (nx >= 0 && nx < w && ny >= 0 && ny < h)
                    band[(ny * w) + nx] = true;
            }
        }

        int total = 0,
            agree = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (band[i])
                continue;
            total++;
            if (a[i] == b[i])
                agree++;
        }
        return total == 0 ? 1.0 : (double)agree / total;
    }

    [Fact]
    public void AnOutlineOverTheBudget_IsGivenUpEarly()
    {
        var canvas = new SizeI(1500, 1500);
        var rev = Revision(Speckle(canvas, Store(), seed: 0x9E3779B9), canvas, 1);

        long before = GC.GetAllocatedBytesForCurrentThread();
        var outline = SelectionOutlineExtractor.Extract(rev, new RectI(0, 0, canvas.Width, canvas.Height), level: 0);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(outline.IsTruncated);
        Assert.True(allocated < 60_000_000, $"{allocated / 1e6:F0} MB for an outline of {Vertices(outline)} points");
    }
}
