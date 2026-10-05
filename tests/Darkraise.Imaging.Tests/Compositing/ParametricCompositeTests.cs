using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;
using Xunit;
using EngineRectI = Darkraise.Imaging.Primitives.RectI;
using TextContent = Darkraise.Imaging.Text.TextContent;

namespace Darkraise.Imaging.Tests.Compositing;

// T6 compositor parametric hook (doc 07): a committed text/shape layer with real ink now participates in the
// composite through the same raster pipeline (opacity, blend, mask, clipping, groups). These close the plan
// gap — T2/T4 built the rasterizers and T3/T5 commit the layers, but the compositor previously skipped them
// as dormant. The session-driven cases prove commit → composite end to end; the direct-compositor cases pin
// the compositor mechanics and raster-only byte-invariance.
public sealed class ParametricCompositeTests
{
    private const int T = TileFormat.TileSize;
    private static readonly ColorRgba Blue = new(40, 80, 220, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e, ColorDepth depth = ColorDepth.Bpc8) =>
        e.Documents.CreateAsync(
            new SizeI(200, 120),
            72,
            depth,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    private static TextStyle Style(double sizePt, ColorRgba color) =>
        new()
        {
            FontFamily = "Segoe UI",
            Weight = new FontWeight(400),
            Style = Darkraise.Imaging.Text.FontStyle.Normal,
            SizePt = sizePt,
            Color = color,
            Alignment = TextAlignment.Left,
        };

    // ── Session-driven: commit through the real edit sessions, then composite ─────────────────────

    [Fact]
    public async Task BeginTextEdit_Commit_CompositeShowsGlyphs_OverKnockoutBackground()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        using (
            var s = doc.BeginTextEdit(
                TextEditDescriptor.NewPointText(new PointD(20, 20), Style(40, Black))
            )
        )
        {
            s.InsertText("Hg");
            await s.CommitAsync(Ct);
        }
        Assert.IsType<Darkraise.Imaging.Documents.TextLayer>(doc.CurrentRevision.Root.Children[^1]);

        var buf = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);
        var (ink, _, _) = Ink(buf, threshold: 128);
        Assert.True(ink > 40, $"expected composited glyph ink, got {ink} dark pixels");
        // The white background knocks through where there is no glyph coverage.
        AssertWhite(buf, 5, 5);
        AssertWhite(buf, 195 - 1, 115);
    }

    [Fact]
    public async Task BeginShapeCreate_Commit_CompositeShowsFill()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        using (
            var s = doc.BeginShapeCreate(
                new ShapeCreateDescriptor(ShapeKind.Rectangle, new SolidPaint(Blue), Stroke: null),
                new PointD(40, 30)
            )
        )
        {
            await s.DragToAsync(
                new PointD(160, 100),
                constrain: false,
                fromCenter: false,
                TestContext.Current.CancellationToken
            );
            await s.CommitAsync(Ct);
        }
        Assert.IsType<Darkraise.Imaging.Documents.ShapeLayer>(doc.CurrentRevision.Root.Children[^1]);

        var buf = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);
        AssertColor(buf, 100, 65, Blue.R, Blue.G, Blue.B); // interior filled blue
        AssertWhite(buf, 5, 5); // outside the rect: background shows
    }

    // FR-DOC-11 acceptance: an affine free-transform on a committed text layer keeps it PARAMETRIC (still a
    // TextLayer) and the composite shows the transformed glyphs shifted to the new position.
    [Fact]
    public async Task FreeTransform_AffineOnText_StaysParametric_CompositeShiftsGlyphs()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        using (
            var s = doc.BeginTextEdit(
                TextEditDescriptor.NewPointText(new PointD(20, 30), Style(40, Black))
            )
        )
        {
            s.InsertText("Hg");
            await s.CommitAsync(Ct);
        }
        var id = doc.CurrentRevision.Root.Children[^1].Id;

        var before = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);
        var (_, cxBefore, _) = Ink(before, 160);

        using (
            var s = doc.BeginTransform(
                new TransformDescriptor { Target = TransformTarget.Layers([id]) }
            )
        )
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(60, 0)));
            await s.CommitAsync(Ct);
        }

        // Still parametric — not rasterized into a RasterLayer.
        var layer = Assert.IsType<Darkraise.Imaging.Documents.TextLayer>(
            doc.CurrentRevision.FindLayer(id)
        );
        Assert.NotEqual(Matrix3x2D.Identity, layer.Content.Transform); // affine composed into the content

        var after = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);
        var (inkAfter, cxAfter, _) = Ink(after, 160);
        Assert.True(inkAfter > 40, $"transformed glyphs must still composite, got {inkAfter}");
        Assert.True(
            cxAfter - cxBefore > 40,
            $"ink should shift right ~60px: {cxBefore} -> {cxAfter}"
        );
    }

    [Fact]
    public async Task TextComposite_On16BitDocument_ShowsGlyphs()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, ColorDepth.Bpc16);
        using (
            var s = doc.BeginTextEdit(
                TextEditDescriptor.NewPointText(new PointD(20, 20), Style(40, Black))
            )
        )
        {
            s.InsertText("Hg");
            await s.CommitAsync(Ct);
        }

        var buf = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);
        int ink = 0;
        for (int y = 0; y < buf.Height; y++)
        for (int x = 0; x < buf.Width; x++)
            if (buf.SampleAt(x, y, 0) < 128 * 257)
                ink++;
        Assert.True(ink > 40, $"16-bit composite should show glyph ink, got {ink}");
    }

    // Pool balance: composite (which caches a tile from the store pool) then close returns the pool to zero.
    // The parametric hook rents its scratch from ArrayPool and disposes the text adapter's DirectWrite factory,
    // so it must not leak store tiles per composited frame.
    [Fact]
    public async Task ParametricComposite_ThenClose_ReturnsPoolToZero()
    {
        await using var e = NewEngine();
        var pool = e.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);
        var doc = await NewDoc(e);
        using (
            var s = doc.BeginTextEdit(
                TextEditDescriptor.NewPointText(new PointD(20, 20), Style(40, Black))
            )
        )
        {
            s.InsertText("Hg");
            await s.CommitAsync(Ct);
        }

        using (
            var lease = doc.Composite.ReadCompositeRegion(
                doc.CurrentRevision,
                doc.Composite.TakeStamp(),
                new EngineRectI(0, 0, 200, 120),
                ct: Ct
            )
        )
            Assert.True(lease.Pixels.Length > 0);
        Assert.True(pool.ResidentBytes > 0); // the composite cache holds tiles

        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes); // no leaked store tiles
    }

    // ── Direct compositor: mechanics + raster-only byte-invariance ────────────────────────────────

    [Fact]
    public void TextLayer_Opacity_And_MultiplyBlend_FlowThroughHook()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var text = InkText();

        // Full opacity, Normal: find the darkest composited pixel (a glyph core).
        var full = Composite(store, White(1), Node(2, text));
        var (x, y, fullR) = Darkest(full);
        Assert.True(fullR < 96, $"expected a dark glyph core, got R={fullR}");

        // 0.5 opacity: the same pixel lightens toward the white backdrop (opacity flows through the hook).
        var half = Composite(store, White(1), Node(2, text, opacity: 0.5f));
        Assert.True(PixelR(half, x, y) > fullR + 40, "opacity 0.5 must lighten the glyph");

        // Multiply of near-black ink over white stays dark where covered — the blend mode is honored.
        var mult = Composite(store, White(1), Node(2, text, mode: BlendMode.Multiply));
        Assert.True(PixelR(mult, x, y) < 96, "multiply of dark ink over white stays dark");
    }

    // "Per the raster rules" made literal: the same text ink baked into a RasterLayer via the SurfaceWriter
    // path must composite byte-identically to the parametric hook under opacity + Multiply — the hook runs
    // text through the SAME pixel pipeline as a raster layer, not a parallel approximation.
    [Fact]
    public void TextHook_IsByteIdentical_ToEquivalentRasterLayer_UnderOpacityAndBlend()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var text = InkText();

        TileSurface baked;
        using (var content = new TextParametricContent(text, 72))
        {
            var surface = TileSurface.CreateUniform(new SizeI(T, T), TileFormat.Bgra8, 0ul, store);
            using var w = new SurfaceWriter(surface, store);
            content.Rasterize(
                new ContentRasterRequest(
                    new EngineRectI(0, 0, T, T),
                    1.0,
                    w,
                    CancellationToken.None
                )
            );
            baked = w.Complete(out var delta);
            delta.Dispose();
        }
        var rasterTwin = new RasterLayer(
            Common(2, opacity: 0.5f, mode: BlendMode.Multiply),
            baked,
            new PointI(0, 0)
        );
        var parametric = Node(2, text, opacity: 0.5f, mode: BlendMode.Multiply);

        var viaHook = Composite(store, White(1), parametric);
        var viaRaster = Composite(store, White(1), rasterTwin);
        Assert.Equal(viaRaster, viaHook);
    }

    [Fact]
    public void MaskedTextLayer_ClipsInkToRevealedRegion()
    {
        var store = TileStore.CreateForTests(1L << 30);
        // Mask reveals only the left half of the tile (x < 100).
        var maskSurface = TileSurface.CreateUniform(new SizeI(T, T), TileFormat.Alpha8, 0ul, store);
        using (var w = new SurfaceWriter(maskSurface, store))
        {
            var span = w.GetTileSpan(new TileIndex(0, 0));
            span.Clear();
            for (int yy = 0; yy < T; yy++)
            for (int xx = 0; xx < 100; xx++)
                span[yy * T + xx] = 255;
            maskSurface = w.Complete(out var d);
            d.Dispose();
        }
        var mask = new LayerMask(
            MaskSurface.FromSurface(maskSurface),
            defaultValue: 0,
            offset: new PointI(0, 0),
            enabled: true,
            linkedToLayer: false
        );
        // Wide text spanning both halves so the mask visibly clips it.
        var text = InkText("Hello", anchor: new PointD(10, 40));
        var buf = Composite(store, White(1), Node(2, text, mask: mask));

        int leftInk = InkInColumns(buf, 0, 100, 128);
        int rightInk = InkInColumns(buf, 100, T, 128);
        Assert.True(leftInk > 20, $"revealed half must show ink, got {leftInk}");
        Assert.Equal(0, rightInk); // masked-out half is clipped
    }

    [Fact]
    public void GroupNestedText_CompositesThrough_IsolatedAndPassThroughGroups()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var text = InkText();

        foreach (var mode in new[] { BlendMode.Normal, BlendMode.PassThrough })
        {
            var group = new GroupLayer(
                Common(3, mode: mode),
                ImmutableArray.Create<LayerNode>(Node(2, text))
            );
            var buf = Composite(store, White(1), group);
            int ink = InkInColumns(buf, 0, T, 128);
            Assert.True(ink > 40, $"grouped text ({mode}) must composite, got {ink}");
        }
    }

    // Raster-only byte-invariance: an EMPTY text layer and an empty (no fill/stroke) shape layer contribute
    // nothing, so the composite is byte-identical to the raster-only tree (the HasInk gate keeps them skipped).
    [Fact]
    public void EmptyParametricLayers_DoNotPerturbRasterOnlyComposite()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var raster = OpaqueRed(1);
        var emptyText = Node(2, TextContent.Empty);
        var emptyShape = new Darkraise.Imaging.Documents.ShapeLayer(
            Common(3),
            new ShapeContent(
                new RectangleGeometry(new RectD(10, 10, 50, 50), 0),
                Fill: null,
                Stroke: null,
                Matrix3x2D.Identity
            )
        );

        var withParametric = Composite(store, raster, emptyText, emptyShape);
        var rasterOnly = Composite(store, raster);
        Assert.Equal(rasterOnly, withParametric);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────

    private static TextContent InkText(string text = "Hg", PointD? anchor = null) =>
        new()
        {
            Kind = TextKind.Point,
            Text = text,
            Style = Style(40, Black),
            Anchor = anchor ?? new PointD(20, 30),
        };

    private static LayerCommon Common(
        uint id,
        float opacity = 1f,
        BlendMode mode = BlendMode.Normal,
        LayerMask? mask = null
    ) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            opacity,
            1f,
            mode,
            LayerLocks.None,
            false,
            mask,
            LayerEffectStack.Empty,
            id
        );

    private static Darkraise.Imaging.Documents.TextLayer Node(
        uint id,
        TextContent content,
        float opacity = 1f,
        BlendMode mode = BlendMode.Normal,
        LayerMask? mask = null
    ) => new(Common(id, opacity, mode, mask), content);

    private static RasterLayer White(uint id) => UniformRaster(id, 0xFFFFFFFFul);

    private static RasterLayer OpaqueRed(uint id) => UniformRaster(id, 0xFF0000FFul); // B=0,G=0,R=255,A=255

    private static RasterLayer UniformRaster(uint id, ulong bgra)
    {
        var store = TileStore.CreateForTests(1L << 20);
        return new RasterLayer(
            Common(id),
            TileSurface.CreateUniform(new SizeI(T, T), TileFormat.Bgra8, bgra, store),
            new PointI(0, 0)
        );
    }

    private static byte[] Composite(TileStore store, params LayerNode[] children)
    {
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(T, T),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(new SizeI(T, T)).WithChildren(children.ToImmutableArray())
        );
        var comp = new LayerCompositor(TileFormat.Bgra8);
        var dst = new byte[T * T * 4];
        comp.CompositeRootTile(rev, new TileIndex(0, 0), dst);
        return dst;
    }

    // buf is a direct-composite BGRA tile buffer; RenderProbe buffers are R,G,B,A. Both expose "R" — for the
    // direct path R sits at byte offset 2, for RenderProbe at channel 0. Ink/Darkest below take the RenderProbe
    // PixelBuffer path; the direct byte[] path uses PixelR/Darkest.
    private static int PixelR(byte[] bgra, int x, int y) => bgra[(y * T + x) * 4 + 2];

    private static (int X, int Y, int R) Darkest(byte[] bgra)
    {
        int bestR = 256,
            bx = 0,
            by = 0;
        for (int y = 0; y < T; y++)
        for (int x = 0; x < T; x++)
        {
            int r = bgra[(y * T + x) * 4 + 2];
            if (r < bestR)
            {
                bestR = r;
                bx = x;
                by = y;
            }
        }
        return (bx, by, bestR);
    }

    private static int InkInColumns(byte[] bgra, int x0, int x1, int threshold)
    {
        int count = 0;
        for (int y = 0; y < T; y++)
        for (int x = x0; x < x1; x++)
            if (bgra[(y * T + x) * 4 + 2] < threshold)
                count++;
        return count;
    }

    private static (int Count, double Cx, double Cy) Ink(PixelBuffer buf, int threshold)
    {
        int count = 0;
        double sx = 0,
            sy = 0;
        for (int y = 0; y < buf.Height; y++)
        for (int x = 0; x < buf.Width; x++)
            if (buf.SampleAt(x, y, 0) < threshold)
            {
                count++;
                sx += x;
                sy += y;
            }
        return (count, count > 0 ? sx / count : 0, count > 0 ? sy / count : 0);
    }

    private static void AssertWhite(PixelBuffer buf, int x, int y)
    {
        Assert.True(
            buf.SampleAt(x, y, 0) > 240,
            $"({x},{y}) R should be white, got {buf.SampleAt(x, y, 0)}"
        );
        Assert.True(buf.SampleAt(x, y, 3) > 240, "background should be opaque");
    }

    private static void AssertColor(PixelBuffer buf, int x, int y, int r, int g, int b)
    {
        Assert.InRange(buf.SampleAt(x, y, 0), r - 4, r + 4);
        Assert.InRange(buf.SampleAt(x, y, 1), g - 4, g + 4);
        Assert.InRange(buf.SampleAt(x, y, 2), b - 4, b + 4);
    }
}
