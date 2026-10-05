using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

// A per-pixel coordinate ramp (R = x&255, G = y&255, B = 0, A = 255) painted directly onto a raster
// layer's surface: every pixel carries a value that trivially reveals where it moved from, which is
// exactly what the aligned-offset and clone-onto-itself feedback tests need to detect a smear.
file sealed class RampFillCommand(LayerId layer) : DocumentCommand
{
    public override string DisplayName => "Ramp fill";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.FindLayer(layer)!;
        var size = node.Surface.Size;
        using var writer = ctx.OpenWriter(node.Surface);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = writer.GetTileSpan(new TileIndex(tx, ty));
            for (int ly = 0; ly < 256; ly++)
            for (int lx = 0; lx < 256; lx++)
            {
                int x = tx * 256 + lx;
                int y = ty * 256 + ly;
                if (x >= size.Width || y >= size.Height)
                    continue;
                int idx = (ly * 256 + lx) * 4;
                span[idx] = 0; // B
                span[idx + 1] = (byte)(y & 255); // G
                span[idx + 2] = (byte)(x & 255); // R
                span[idx + 3] = 255; // A
            }
        }
        var surface = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkWholeCanvas();
        return ctx.With(
            root: TreeOps.Replace(
                ctx.Revision.Root,
                node.Id,
                node.WithSurface(surface, node.Offset)
            )
        );
    }
}

// FR-TOOL-0x clone stamp (doc 05 §Stroke tools), over the P2 dab engine. Every test drives a real
// Document.BeginBrushStroke(CloneStamp) gesture and reads the committed layer pixels — same shape as
// BrushStrokeTests, plus a coordinate-ramp fixture for the offset/feedback tests.
public sealed class CloneStampTests
{
    private static readonly LayerId Background = new(1);
    private static readonly LayerId Overlay = new(2);
    private static readonly ColorRgba White = new(255, 255, 255, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);
    private static readonly ColorRgba Green = new(0, 255, 0, 255);
    private static readonly ColorRgba Blue = new(0, 0, 255, 255);
    private static readonly ColorRgba Red = new(255, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static ulong Pack(ColorRgba c, ColorDepth depth)
    {
        if (depth == ColorDepth.Bpc8)
            return (ulong)c.B | ((ulong)c.G << 8) | ((ulong)c.R << 16) | ((ulong)c.A << 24);
        ulong b = DepthMath.Expand8To16(c.B),
            g = DepthMath.Expand8To16(c.G),
            r = DepthMath.Expand8To16(c.R),
            a = DepthMath.Expand8To16(c.A);
        return b | (g << 16) | (r << 32) | (a << 48);
    }

    private static RasterLayer Raster(
        LayerId id,
        ColorRgba fill,
        SizeI size,
        ColorDepth depth,
        TileStore store
    )
    {
        var format = DepthMath.ToTileFormat(depth, TileChannels.Bgra);
        var surface = TileSurface.CreateUniform(size, format, Pack(fill, depth), store);
        return new RasterLayer(
            new LayerCommon(
                id,
                $"L{id.Value}",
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
            surface,
            new PointI(0, 0)
        );
    }

    private static Document DocWith(
        EngineRuntime engine,
        SizeI size,
        ColorDepth depth,
        params RasterLayer[] layers
    )
    {
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(layers));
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
            DocumentSelection.Empty,
            null,
            0
        );
        return new Document(engine, DocumentId.New(), rev0);
    }

    private static Document SingleLayerDoc(
        EngineRuntime engine,
        ColorRgba fill,
        int size = 128,
        ColorDepth depth = ColorDepth.Bpc8
    )
    {
        var canvas = new SizeI(size, size);
        return DocWith(
            engine,
            canvas,
            depth,
            Raster(Background, fill, canvas, depth, engine.Store)
        );
    }

    private static (int B, int G, int R, int A) ReadPixel(
        Document doc,
        LayerId layerId,
        int x,
        int y
    )
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(layerId)!;
        int lx = x - layer.Offset.X,
            ly = y - layer.Offset.Y;
        using var lease = layer.Surface.ReadTile(new TileIndex(lx >> 8, ly >> 8));
        int idx = (ly & 255) * 256 + (lx & 255);
        if (layer.Surface.Format.Depth == PixelDepth.Unorm16)
        {
            var s = MemoryMarshal.Cast<byte, ushort>(lease.Pixels);
            return (s[idx * 4], s[idx * 4 + 1], s[idx * 4 + 2], s[idx * 4 + 3]);
        }
        var p = lease.Pixels;
        return (p[idx * 4], p[idx * 4 + 1], p[idx * 4 + 2], p[idx * 4 + 3]);
    }

    private static async Task PaintDab(
        Document doc,
        LayerId target,
        PointD at,
        ColorRgba color,
        double diameter = 20
    )
    {
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Pencil,
                Target = new PaintTarget(target, PaintTargetKind.LayerPixels),
                Foreground = color,
                Brush = new BrushParameters
                {
                    DiameterPx = diameter,
                    Hardness = 1,
                    Opacity = 1,
                    Flow = 1,
                    SpacingFraction = 0.25f,
                },
            }
        );
        s.Update(InteractiveInput.Stroke(new StrokePoint(at, 1f, PointerKind.Mouse, 0)));
        await s.CommitAsync(Ct);
    }

    private static async Task EraseDab(
        Document doc,
        LayerId target,
        PointD at,
        double diameter = 20
    )
    {
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Eraser,
                Target = new PaintTarget(target, PaintTargetKind.LayerPixels),
                Brush = new BrushParameters
                {
                    DiameterPx = diameter,
                    Hardness = 1,
                    Opacity = 1,
                    Flow = 1,
                    SpacingFraction = 0.25f,
                },
            }
        );
        s.Update(InteractiveInput.Stroke(new StrokePoint(at, 1f, PointerKind.Mouse, 0)));
        await s.CommitAsync(Ct);
    }

    private static async Task CloneDab(
        Document doc,
        LayerId target,
        CloneOptions clone,
        PointD at,
        double diameter = 20
    )
    {
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.CloneStamp,
                Target = new PaintTarget(target, PaintTargetKind.LayerPixels),
                CloneOptions = clone,
                Brush = new BrushParameters
                {
                    DiameterPx = diameter,
                    Hardness = 1,
                    Opacity = 1,
                    Flow = 1,
                    SpacingFraction = 0.25f,
                },
            }
        );
        s.Update(InteractiveInput.Stroke(new StrokePoint(at, 1f, PointerKind.Mouse, 0)));
        await s.CommitAsync(Ct);
    }

    // Basic displacement: a marker painted at the source point reappears, byte-exact, at the
    // destination — full opacity/hardness so every asserted pixel sits at saturated (C=1) coverage,
    // never on the tip's one-pixel AA rim.
    [Fact]
    public async Task Clone_DisplacesMarkedRegion_PixelExact()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black);
        await PaintDab(doc, Background, new PointD(60, 60), White, diameter: 12);

        var clone = new CloneOptions(
            new PointD(60, 60),
            Background,
            Aligned: true,
            SampleAllLayers: false
        );
        await CloneDab(doc, Background, clone, new PointD(20, 20), diameter: 12);

        Assert.Equal((255, 255, 255, 255), ReadPixel(doc, Background, 20, 20)); // marker displaced exactly
        Assert.Equal((255, 255, 255, 255), ReadPixel(doc, Background, 60, 60)); // source untouched
        Assert.Equal((0, 0, 0, 255), ReadPixel(doc, Background, 100, 100)); // elsewhere unaffected
    }

    // Both the destination and the source point are in document space, so on a moved layer the marker
    // lands where the destination point is, not shifted by the layer's offset.
    [Fact]
    public async Task Clone_OnAMovedLayer_LandsAtTheDocumentPoint()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black, size: 256);
        await PaintDab(doc, Background, new PointD(60, 60), White, diameter: 12);
        await doc.ExecuteAsync(new MoveLayersCommand([Background], new PointI(40, 0)), null, Ct);
        Assert.Equal((255, 255, 255, 255), ReadPixel(doc, Background, 100, 60)); // the marker moved

        var clone = new CloneOptions(
            new PointD(100, 60),
            Background,
            Aligned: true,
            SampleAllLayers: false
        );
        await CloneDab(doc, Background, clone, new PointD(60, 140), diameter: 12);

        Assert.Equal((255, 255, 255, 255), ReadPixel(doc, Background, 60, 140));
        Assert.Equal((0, 0, 0, 255), ReadPixel(doc, Background, 100, 140));
    }

    // Aligned: the offset resolved at the first stroke's first dab is reused, unchanged, by a later
    // stroke that starts somewhere else entirely (the two strokes share one CloneOptions instance —
    // see CloneOptions' aligned-offset design note).
    [Fact]
    public async Task Aligned_ReusesOffsetAcrossStrokes()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black);
        await doc.ExecuteAsync(new RampFillCommand(Background), ct: Ct);

        var clone = new CloneOptions(
            new PointD(10, 10),
            Background,
            Aligned: true,
            SampleAllLayers: false
        );
        await CloneDab(doc, Background, clone, new PointD(60, 60), diameter: 4); // offset := (-50,-50)
        await CloneDab(doc, Background, clone, new PointD(90, 90), diameter: 4); // reuses (-50,-50)

        var (_, g, r, _) = ReadPixel(doc, Background, 90, 90);
        Assert.Equal(40, r); // source (90,90)+(-50,-50) = (40,40)
        Assert.Equal(40, g);
    }

    // Non-aligned: a second stroke re-derives its own offset from its own first dab, so the same
    // destination pixel samples a DIFFERENT source than the aligned case above.
    [Fact]
    public async Task NonAligned_RederivesOffsetPerStroke()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black);
        await doc.ExecuteAsync(new RampFillCommand(Background), ct: Ct);

        var clone = new CloneOptions(
            new PointD(10, 10),
            Background,
            Aligned: false,
            SampleAllLayers: false
        );
        await CloneDab(doc, Background, clone, new PointD(60, 60), diameter: 4); // offset (-50,-50), this stroke only
        await CloneDab(doc, Background, clone, new PointD(90, 90), diameter: 4); // re-derived: (-80,-80)

        var (_, g, r, _) = ReadPixel(doc, Background, 90, 90);
        Assert.Equal(10, r); // source (90,90)+(-80,-80) = (10,10) == SourcePoint itself
        Assert.Equal(10, g);
    }

    // Composite vs. named-layer source (two-layer doc): Overlay is fully opaque and sits ON TOP of
    // Background across the whole canvas, so the composite always equals Overlay's own color while
    // Background's own surface (read layer-only) never sees it — a distinction that holds regardless
    // of the compositor's blend rounding, since a fully-opaque top layer always wins outright.
    [Fact]
    public async Task CompositeSource_DiffersFromLayerOnlySource_TwoLayerDoc()
    {
        var size = new SizeI(128, 128);

        await using (var engineA = NewEngine())
        {
            var docA = DocWith(
                engineA,
                size,
                ColorDepth.Bpc8,
                Raster(Background, Blue, size, ColorDepth.Bpc8, engineA.Store),
                Raster(Overlay, Red, size, ColorDepth.Bpc8, engineA.Store)
            );
            var cloneLayer = new CloneOptions(
                new PointD(90, 90),
                Background,
                Aligned: true,
                SampleAllLayers: false
            );
            await CloneDab(docA, Background, cloneLayer, new PointD(20, 20));
            Assert.Equal((255, 0, 0, 255), ReadPixel(docA, Background, 20, 20)); // layer-only: Background's own Blue
        }

        await using (var engineB = NewEngine())
        {
            var docB = DocWith(
                engineB,
                size,
                ColorDepth.Bpc8,
                Raster(Background, Blue, size, ColorDepth.Bpc8, engineB.Store),
                Raster(Overlay, Red, size, ColorDepth.Bpc8, engineB.Store)
            );
            var cloneComposite = new CloneOptions(
                new PointD(90, 90),
                null,
                Aligned: true,
                SampleAllLayers: true
            );
            await CloneDab(docB, Background, cloneComposite, new PointD(20, 20));
            Assert.Equal((0, 0, 255, 255), ReadPixel(docB, Background, 20, 20)); // composite: Overlay's Red on top
        }
    }

    // The classic feedback test: cloning a region onto itself, shifted, across a densely overlapping
    // multi-dab stroke must reproduce a clean single-shift copy of the ORIGINAL ramp — never a
    // compounded/smeared shift, which is what reading in-flight output (instead of the pinned begin
    // revision) would produce once later dabs' source reads land on earlier dabs' own writes.
    [Fact]
    public async Task Clone_OntoItself_Shifted_ReadsBeginRevision_NotSmeared()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black);
        await doc.ExecuteAsync(new RampFillCommand(Background), ct: Ct);

        var clone = new CloneOptions(
            new PointD(60, 64),
            Background,
            Aligned: true,
            SampleAllLayers: false
        );
        using (
            var s = doc.BeginBrushStroke(
                new BrushStrokeDescriptor
                {
                    Tool = BrushToolKind.CloneStamp,
                    Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                    CloneOptions = clone,
                    Brush = new BrushParameters
                    {
                        DiameterPx = 20,
                        Hardness = 1,
                        Opacity = 1,
                        Flow = 1,
                        SpacingFraction = 0.2f,
                    },
                }
            )
        )
        {
            foreach (var x in new[] { 40, 44, 48, 52, 56, 60, 64, 68 })
                s.Update(
                    InteractiveInput.Stroke(
                        new StrokePoint(new PointD(x, 64), 1f, PointerKind.Mouse, 0)
                    )
                );
            await s.CommitAsync(Ct);
        }

        foreach (var x in new[] { 48, 56, 64 })
        {
            var (_, g, r, _) = ReadPixel(doc, Background, x, 64);
            Assert.Equal((x + 20) & 255, r); // clean shift by exactly the offset, not a compounded one
            Assert.Equal(64, g);
        }
    }

    // Cloning from a transparent source erases the destination toward transparency at the stroke's
    // own opacity — the destination's OWN pre-existing RGB survives (it is not overwritten by the
    // source's stale color), only alpha drops. This is the deliberate semantics (doc 05, matching
    // Photoshop's clone stamp over a layer's transparent regions), not "no visible change".
    [Fact]
    public async Task TransparentSource_ErasesDestinationTowardTransparency_RgbPreserved()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Green); // base color everywhere
        await PaintDab(doc, Background, new PointD(20, 20), White, diameter: 20); // dest's pre-existing color
        await EraseDab(doc, Background, new PointD(60, 60), diameter: 20); // transparent hole; RGB stays Green

        var clone = new CloneOptions(
            new PointD(60, 60),
            Background,
            Aligned: true,
            SampleAllLayers: false
        );
        await CloneDab(doc, Background, clone, new PointD(20, 20), diameter: 20);

        Assert.Equal((255, 255, 255, 0), ReadPixel(doc, Background, 20, 20)); // White RGB kept, alpha erased
    }

    [Fact]
    public async Task Clone_On16BitDocument_CopiesAtFullDepth()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black, depth: ColorDepth.Bpc16);
        await PaintDab(doc, Background, new PointD(60, 60), White, diameter: 12);

        var clone = new CloneOptions(
            new PointD(60, 60),
            Background,
            Aligned: true,
            SampleAllLayers: false
        );
        await CloneDab(doc, Background, clone, new PointD(20, 20), diameter: 12);

        Assert.Equal((65535, 65535, 65535, 65535), ReadPixel(doc, Background, 20, 20));
    }

    // Begin-time validation (mirrors the target-layer check in BrushStrokeHandler.Create): a
    // SourceLayer that names no layer at all must throw before the session pins anything or mutates
    // the document — not silently fall through to cloning the whole composite at stamp time.
    [Fact]
    public async Task CloneSourceLayer_UnknownId_ThrowsInvalidLayerOperation_NoMutation()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black);
        var before = ReadPixel(doc, Background, 20, 20);

        var clone = new CloneOptions(
            new PointD(60, 60),
            new LayerId(999), // no such layer in this document
            Aligned: true,
            SampleAllLayers: false
        );
        var descriptor = new BrushStrokeDescriptor
        {
            Tool = BrushToolKind.CloneStamp,
            Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
            CloneOptions = clone,
            Brush = new BrushParameters
            {
                DiameterPx = 12,
                Hardness = 1,
                Opacity = 1,
                Flow = 1,
                SpacingFraction = 0.25f,
            },
        };
        Assert.Throws<InvalidLayerOperationException>(() => doc.BeginBrushStroke(descriptor));
        Assert.Equal(before, ReadPixel(doc, Background, 20, 20)); // untouched by the failed begin
    }

    // Same seam, non-raster case: SourceLayer naming the group root (a GroupLayer, not a RasterLayer)
    // must also throw at begin, not resolve to null and silently fall through to the composite.
    [Fact]
    public async Task CloneSourceLayer_NamesGroupLayer_ThrowsInvalidLayerOperation_NoMutation()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black);
        var before = ReadPixel(doc, Background, 20, 20);

        var clone = new CloneOptions(
            new PointD(60, 60),
            LayerId.Root, // the group root — not a RasterLayer
            Aligned: true,
            SampleAllLayers: false
        );
        var descriptor = new BrushStrokeDescriptor
        {
            Tool = BrushToolKind.CloneStamp,
            Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
            CloneOptions = clone,
            Brush = new BrushParameters
            {
                DiameterPx = 12,
                Hardness = 1,
                Opacity = 1,
                Flow = 1,
                SpacingFraction = 0.25f,
            },
        };
        Assert.Throws<InvalidLayerOperationException>(() => doc.BeginBrushStroke(descriptor));
        Assert.Equal(before, ReadPixel(doc, Background, 20, 20)); // untouched by the failed begin
    }

    // S1 residence idiom (mirrors BrushStrokeTests): a committed clone stroke's tiles free once the
    // document closes.
    [Fact]
    public async Task CloneStroke_CommitThenClose_ReturnsPoolToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);
        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );
        await PaintDab(doc, Background, new PointD(60, 60), White, diameter: 20);

        var clone = new CloneOptions(
            new PointD(60, 60),
            Background,
            Aligned: true,
            SampleAllLayers: false
        );
        await CloneDab(doc, Background, clone, new PointD(150, 150), diameter: 20);

        Assert.True(pool.ResidentBytes > 0);
        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }
}
