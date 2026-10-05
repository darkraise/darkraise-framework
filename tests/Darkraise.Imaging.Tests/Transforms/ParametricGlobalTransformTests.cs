using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using EngineRectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Transforms;

// T6-staleness class regression pins (final-review IMPORTANT-1): T6 made text/shape render in the compositor
// and gave them the ITransformableContent adapter, but the pre-T6 global-transform / move commands routed
// them through dormant pass-throughs. Each facet below now routes the parametric content through the adapter
// (like X8's Free Transform), so a committed text/shape layer moves, rotates, flips, and scales with the
// document. Composite probes follow the ParametricCompositeTests idioms.
public sealed class ParametricGlobalTransformTests
{
    private static readonly ColorRgba Black = new(0, 0, 0, 255);
    private static readonly ColorRgba Red = new(255, 0, 0, 255);
    private static readonly ColorRgba White = new(255, 255, 255, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e, SizeI size) =>
        e.Documents.CreateAsync(
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    private static TextStyle Style(double sizePt) =>
        new()
        {
            FontFamily = "Segoe UI",
            Weight = new FontWeight(400),
            Style = FontStyle.Normal,
            SizePt = sizePt,
            Color = Black,
            Alignment = TextAlignment.Left,
        };

    private static async Task<LayerId> AddText(
        Document doc,
        PointD anchor,
        double sizePt,
        string text
    )
    {
        using var s = doc.BeginTextEdit(TextEditDescriptor.NewPointText(anchor, Style(sizePt)));
        s.InsertText(text);
        await s.CommitAsync(Ct);
        return doc.CurrentRevision.Root.Children[^1].Id;
    }

    private static TextContent InkText(string text, PointD anchor) =>
        new()
        {
            Kind = TextKind.Point,
            Text = text,
            Style = Style(40),
            Anchor = anchor,
        };

    private static LayerCommon Common(uint id, bool visible = true, LayerMask? mask = null) =>
        new(
            new LayerId(id),
            $"L{id}",
            visible,
            1f,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            mask,
            LayerEffectStack.Empty,
            id
        );

    private static RasterLayer UniformRaster(
        uint id,
        ColorRgba color,
        SizeI size,
        TileStore store
    ) =>
        new(
            Common(id),
            TileSurface.CreateUniform(
                size,
                TileFormat.Bgra8,
                (ulong)color.B
                    | ((ulong)color.G << 8)
                    | ((ulong)color.R << 16)
                    | ((ulong)color.A << 24),
                store
            ),
            new PointI(0, 0)
        );

    private static DocumentRevision Rev(
        TileStore store,
        SizeI canvas,
        params LayerNode[] children
    ) =>
        DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(canvas).WithChildren(children.ToImmutableArray())
        );

    private static Document DocWith(EngineRuntime engine, SizeI canvas, params LayerNode[] layers)
    {
        var root = GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(layers));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            canvas,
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
        return new Document(engine, DocumentId.New(), rev0);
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

    // ── Facet A: Move / nudge shifts the glyphs AND the linked mask follows registered ────────────

    [Fact]
    public async Task Nudge_TextLayer_ShiftsGlyphsInComposite_AndKeepsLinkedMaskRegistered()
    {
        await using var e = NewEngine();
        var canvas = new SizeI(200, 120);
        var mask = new LayerMask(
            MaskSurface.CreateUniform(canvas, 255), // full reveal so the glyphs show
            255,
            new PointI(0, 0),
            enabled: true,
            linkedToLayer: true
        );
        var text = new TextLayer(Common(2, mask: mask), InkText("Hg", new PointD(20, 30)));
        // A white backdrop under the text so the composite ink probe measures glyph coverage, not the
        // transparent canvas; only the text (id 2) moves.
        var doc = DocWith(e, canvas, UniformRaster(1, White, canvas, e.Store), text);

        var before = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);
        var (inkB, cxB, cyB) = Ink(before, 128);
        Assert.True(inkB > 40, $"baseline glyphs must composite, got {inkB}");

        var result = await doc.ExecuteAsync(
            new MoveLayersCommand([new LayerId(2)], new PointI(50, 0)),
            null,
            Ct
        );
        Assert.True(result.Succeeded);

        var moved = Assert.IsType<TextLayer>(doc.CurrentRevision.FindLayer(new LayerId(2)));
        // Content moved by composing the translation into the parametric transform (still editable).
        Assert.InRange(moved.Content.Transform.Tx, 49.999, 50.001);
        Assert.InRange(moved.Content.Transform.Ty, -0.001, 0.001);
        // The linked mask followed by the SAME delta — content-and-mask stay registered.
        Assert.Equal(new PointI(50, 0), moved.Mask!.Offset);

        var after = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);
        var (inkA, cxA, cyA) = Ink(after, 128);
        Assert.True(inkA > 40, $"moved glyphs must still composite, got {inkA}");
        Assert.True(cxA - cxB > 35, $"ink should shift right ~50px: {cxB:F1} -> {cxA:F1}");
        Assert.True(Math.Abs(cyA - cyB) < 3, $"vertical position unchanged: {cyB:F1} -> {cyA:F1}");
    }

    // ── Facet B: auto-select picks a visible text layer by ink bounds, skips it when invisible ────

    [Fact]
    public void HitTest_PicksVisibleTextByInkBounds_FallsThroughWhenInvisible()
    {
        using var store = new TestStore();
        var canvas = new SizeI(200, 120);
        var backdrop = UniformRaster(1, Red, canvas, store.Store); // opaque everywhere
        var text = new TextLayer(Common(2), InkText("Hg", new PointD(20, 30)));
        var rev = Rev(store.Store, canvas, backdrop, text);

        var ink = TransformGeometry.GetContentBounds(rev, ImmutableArray.Create(new LayerId(2)));
        var inside = new PointD(ink.X + ink.Width / 2.0, ink.Y + ink.Height / 2.0);

        // Inside the text's ink bounds: the top text layer wins over the raster behind it.
        Assert.Equal(new LayerId(2), LayerHitTest.TopmostAt(rev, inside));
        // Well outside the ink bounds: the pick falls through to the opaque backdrop.
        Assert.Equal(new LayerId(1), LayerHitTest.TopmostAt(rev, new PointD(195, 118)));

        // Invisible text is not selectable: the pick falls through to the backdrop even inside its ink.
        var invisibleText = new TextLayer(
            Common(2, visible: false),
            InkText("Hg", new PointD(20, 30))
        );
        var revInvisible = Rev(store.Store, canvas, backdrop, invisibleText);
        Assert.Equal(new LayerId(1), LayerHitTest.TopmostAt(revInvisible, inside));
    }

    // ── Facet C: canvas Cw90 rotates the text; four Cw90s return to a bit-identical composite ─────

    [Fact]
    public async Task CanvasRotateCw90_RotatesTextInComposite()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, new SizeI(200, 120));
        var id = await AddText(doc, new PointD(20, 30), 40, "Hg");

        var before = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);
        var (_, cxB, cyB) = Ink(before, 128);

        var result = await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), null, Ct);
        Assert.True(result.Succeeded);
        Assert.IsType<TextLayer>(doc.CurrentRevision.FindLayer(id));
        Assert.Equal(new SizeI(120, 200), doc.CurrentRevision.CanvasSize);

        var after = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 120, 200), ct: Ct);
        var (inkA, cxA, cyA) = Ink(after, 128);
        Assert.True(inkA > 40, $"rotated glyphs must composite, got {inkA}");
        // Cw90 maps a document point (x,y) -> (CH-y, x) with CH = 120 (old canvas height).
        Assert.True(Math.Abs(cxA - (120 - cyB)) <= 3, $"cx: expected {120 - cyB:F1}, got {cxA:F1}");
        Assert.True(Math.Abs(cyA - cxB) <= 3, $"cy: expected {cxB:F1}, got {cyA:F1}");
    }

    [Fact]
    public async Task CanvasRotateCw90_TimesFour_IsIdentityComposite_ForText()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, new SizeI(200, 120));
        var id = await AddText(doc, new PointD(20, 30), 40, "Hg");
        var before = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);

        for (int i = 0; i < 4; i++)
            Assert.True(
                (
                    await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), null, Ct)
                ).Succeeded
            );

        Assert.Equal(new SizeI(200, 120), doc.CurrentRevision.CanvasSize);
        var text = Assert.IsType<TextLayer>(doc.CurrentRevision.FindLayer(id));
        // The integer ortho matrices compose losslessly, so four Cw90s return the content transform to
        // exact identity (and, being deterministic, the composite is bit-identical to the original).
        Assert.Equal(Matrix3x2D.Identity, text.Content.Transform);

        var after = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);
        AssertBuffersEqual(before, after);
    }

    // ── Facet D: Image Size scales the text (ink bounds double at 2x) ─────────────────────────────

    [Fact]
    public async Task ImageResize2x_ScalesText_InkBoundsDouble_AndComposites()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, new SizeI(200, 120));
        var id = await AddText(doc, new PointD(20, 30), 40, "Hg");

        var inkBefore = TransformGeometry.GetContentBounds(
            doc.CurrentRevision,
            ImmutableArray.Create(id)
        );

        var result = await doc.ExecuteAsync(
            new ResizeImageCommand(new SizeI(400, 240), ResampleFilter.Bicubic),
            null,
            Ct
        );
        Assert.True(result.Succeeded);
        Assert.IsType<TextLayer>(doc.CurrentRevision.FindLayer(id)); // still parametric
        Assert.Equal(new SizeI(400, 240), doc.CurrentRevision.CanvasSize);

        var inkAfter = TransformGeometry.GetContentBounds(
            doc.CurrentRevision,
            ImmutableArray.Create(id)
        );
        Assert.InRange(inkAfter.Width, inkBefore.Width * 2 - 3, inkBefore.Width * 2 + 3);
        Assert.InRange(inkAfter.Height, inkBefore.Height * 2 - 3, inkBefore.Height * 2 + 3);

        var after = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 400, 240), ct: Ct);
        var (inkA, _, _) = Ink(after, 128);
        Assert.True(inkA > 80, $"scaled glyphs must composite, got {inkA}");
    }

    // ── helpers ───────────────────────────────────────────────────────────────────────────────────

    private static void AssertBuffersEqual(PixelBuffer a, PixelBuffer b)
    {
        Assert.Equal(a.Width, b.Width);
        Assert.Equal(a.Height, b.Height);
        for (int y = 0; y < a.Height; y++)
        for (int x = 0; x < a.Width; x++)
        for (int c = 0; c < 4; c++)
            if (a.SampleAt(x, y, c) != b.SampleAt(x, y, c))
                Assert.Fail(
                    $"pixel ({x},{y}) ch{c}: {a.SampleAt(x, y, c)} != {b.SampleAt(x, y, c)}"
                );
    }

    private sealed class TestStore : IDisposable
    {
        public TileStore Store { get; } = TileStore.CreateForTests(1L << 30);

        public void Dispose() { }
    }
}
