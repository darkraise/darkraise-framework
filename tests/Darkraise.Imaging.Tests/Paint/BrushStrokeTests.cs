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

// FR-TOOL-01/02: the dab engine, composite rule, and brush/pencil/eraser sessions (doc 05). Every test
// drives a real Document.BeginBrushStroke gesture and reads the committed layer pixels.
public sealed class BrushStrokeTests
{
    private static readonly LayerId Background = new(1);
    private static readonly ColorRgba White = new(255, 255, 255, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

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
        TileStore store,
        LayerLocks locks = LayerLocks.None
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
                locks,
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
        DocumentSelection selection,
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
            selection,
            null,
            0
        );
        return new Document(engine, DocumentId.New(), rev0);
    }

    private static Document SingleLayerDoc(
        EngineRuntime engine,
        ColorRgba fill,
        int size = 128,
        ColorDepth depth = ColorDepth.Bpc8,
        LayerLocks locks = LayerLocks.None,
        MaskSurface? selectionMask = null
    )
    {
        var canvas = new SizeI(size, size);
        var selection = selectionMask is null
            ? DocumentSelection.Empty
            : new DocumentSelection(SelectionState.FromMask(selectionMask, 1), null, null);
        return DocWith(
            engine,
            canvas,
            depth,
            selection,
            Raster(Background, fill, canvas, depth, engine.Store, locks)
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
        int idx = ((ly & 255) * 256 + (lx & 255));
        if (layer.Surface.Format.Depth == PixelDepth.Unorm16)
        {
            var s = MemoryMarshal.Cast<byte, ushort>(lease.Pixels);
            return (s[idx * 4], s[idx * 4 + 1], s[idx * 4 + 2], s[idx * 4 + 3]);
        }
        var p = lease.Pixels;
        return (p[idx * 4], p[idx * 4 + 1], p[idx * 4 + 2], p[idx * 4 + 3]);
    }

    private static int MaxChannel(Document doc, int x, int y)
    {
        var (b, g, r, _) = ReadPixel(doc, Background, x, y);
        return Math.Max(r, Math.Max(g, b));
    }

    private static IEnumerable<StrokePoint> BackAndForth(int x0, int x1, int y, int passes)
    {
        for (int i = 0; i <= passes; i++)
            yield return new StrokePoint(
                new PointD(i % 2 == 0 ? x0 : x1, y),
                1f,
                PointerKind.Mouse,
                0
            );
    }

    private static async Task Post(IInteractiveSession s, IEnumerable<StrokePoint> points)
    {
        foreach (var p in points)
            s.Update(InteractiveInput.Stroke(p));
        await s.CommitAsync(Ct);
    }

    // FR-TOOL-01 headline: a 50%-opacity stroke, no matter how many dabs overlap, never exceeds 50%.
    [Fact]
    public async Task Stroke_At50PercentOpacity_NeverExceeds50PercentCoverage_RegardlessOfOverlap()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black);
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Brush,
                Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                Foreground = White,
                Brush = new BrushParameters
                {
                    DiameterPx = 40,
                    Hardness = 1,
                    Opacity = 0.5f,
                    Flow = 1f,
                    SpacingFraction = 0.1f,
                },
            }
        );
        await Post(s, BackAndForth(56, 72, 64, passes: 40));
        Assert.True(
            MaxChannel(doc, 64, 64) <= 128 + 1,
            $"max channel {MaxChannel(doc, 64, 64)} exceeded the 50% cap"
        );
    }

    // Stroke points are document coordinates, so a stroke on a moved layer lands under the pointer.
    [Fact]
    public async Task Stroke_OnAMovedLayer_LandsAtTheDocumentPoint()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black, size: 256);
        await doc.ExecuteAsync(new MoveLayersCommand([Background], new PointI(60, 0)), null, Ct);
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Brush,
                Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                Foreground = White,
                Brush = new BrushParameters
                {
                    DiameterPx = 20,
                    Hardness = 1,
                    Opacity = 1f,
                    Flow = 1f,
                    SpacingFraction = 0.1f,
                },
            }
        );
        await Post(s, BackAndForth(100, 101, 128, passes: 1));

        Assert.Equal(255, MaxChannel(doc, 100, 128));
        Assert.Equal(0, MaxChannel(doc, 160, 128));
    }

    [Fact]
    public async Task Eraser_OnLayerWithAlpha_ErasesToTransparency()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White); // opaque white
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Eraser,
                Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                Brush = new BrushParameters
                {
                    DiameterPx = 40,
                    Hardness = 1,
                    Opacity = 1f,
                    Flow = 1f,
                    SpacingFraction = 0.25f,
                },
            }
        );
        s.Update(
            InteractiveInput.Stroke(new StrokePoint(new PointD(64, 64), 1f, PointerKind.Mouse, 0))
        );
        await s.CommitAsync(Ct);
        var (_, _, _, a) = ReadPixel(doc, Background, 64, 64);
        Assert.Equal(0, a); // out.α = pre.α·(1 − 1) = 0
    }

    // doc 05 open issue 2: a transparency-locked eraser paints the background color instead of erasing
    // to transparency — alpha is preserved, not driven to 0.
    [Fact]
    public async Task Eraser_OnTransparencyLockedLayer_PaintsBackground_AlphaPreserved()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White, locks: LayerLocks.Transparency);
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Eraser,
                Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                Background = new ColorRgba(255, 0, 0, 255), // red background paint
                Brush = new BrushParameters
                {
                    DiameterPx = 40,
                    Hardness = 1,
                    Opacity = 1f,
                    Flow = 1f,
                    SpacingFraction = 0.25f,
                },
            }
        );
        s.Update(
            InteractiveInput.Stroke(new StrokePoint(new PointD(64, 64), 1f, PointerKind.Mouse, 0))
        );
        await s.CommitAsync(Ct);
        var (b, g, r, a) = ReadPixel(doc, Background, 64, 64);
        Assert.Equal((255, 0, 0, 255), (r, g, b, a)); // painted red, alpha preserved (not erased)
    }

    [Fact]
    public async Task Stroke_OnLockedLayer_ThrowsLayerLocked_AtBegin()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White, locks: LayerLocks.Pixels);
        var descriptor = new BrushStrokeDescriptor
        {
            Tool = BrushToolKind.Brush,
            Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
            Foreground = Black,
            Brush = new BrushParameters
            {
                DiameterPx = 20,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
            },
        };
        Assert.Throws<LayerLockedException>(() => doc.BeginBrushStroke(descriptor));
    }

    // Amendment 5: painting through a uniform-128 selection equals the doc-04 coverage lerp exactly.
    [Fact]
    public async Task Paint_ThroughUniform128Selection_MatchesCoverageMathApply_ByteExact()
    {
        await using var engine = NewEngine();
        var mask = MaskSurface.CreateUniform(new SizeI(128, 128), 128);
        var doc = SingleLayerDoc(engine, Black, selectionMask: mask);
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Brush,
                Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                Foreground = White,
                Brush = new BrushParameters
                {
                    DiameterPx = 40,
                    Hardness = 1,
                    Opacity = 1f,
                    Flow = 1f,
                    SpacingFraction = 0.25f,
                },
            }
        );
        s.Update(
            InteractiveInput.Stroke(new StrokePoint(new PointD(64, 64), 1f, PointerKind.Mouse, 0))
        );
        await s.CommitAsync(Ct);

        // Full-selection paint at the saturated center is white (255); the uniform-128 selection lerps
        // from the black pre-pixel (0) exactly per CoverageMath.Apply.
        int expected = CoverageMath.Apply(0, 255, 128);
        var (b, g, r, _) = ReadPixel(doc, Background, 64, 64);
        Assert.Equal(expected, r);
        Assert.Equal(expected, g);
        Assert.Equal(expected, b);
        Assert.True(
            expected is > 120 and < 135,
            $"128-selection paint should be ~half; got {expected}"
        );
    }

    // Pencil: thresholded tip, no antialiasing — every committed channel is either pre or foreground.
    [Fact]
    public async Task Pencil_DiagonalStroke_ProducesNoIntermediateEdgePixels()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White); // white background, black pencil
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Pencil,
                Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                Foreground = Black,
                Brush = new BrushParameters
                {
                    DiameterPx = 6,
                    Hardness = 1,
                    Opacity = 1f,
                    Flow = 1f,
                    SpacingFraction = 0.1f,
                },
            }
        );
        s.Update(
            InteractiveInput.Stroke(new StrokePoint(new PointD(10, 10), 1f, PointerKind.Mouse, 0))
        );
        s.Update(
            InteractiveInput.Stroke(new StrokePoint(new PointD(50, 50), 1f, PointerKind.Mouse, 0))
        );
        await s.CommitAsync(Ct);

        bool sawPainted = false;
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            var (b, g, r, _) = ReadPixel(doc, Background, x, y);
            foreach (int v in new[] { b, g, r })
                Assert.True(
                    v == 0 || v == 255,
                    $"pencil left an antialiased value {v} at ({x},{y})"
                );
            if (r == 0)
                sawPainted = true;
        }
        Assert.True(sawPainted, "expected the diagonal pencil stroke to paint some pixels");
    }

    // The analytic brush tip antialiases its rim: at least one committed pixel is a partial blend.
    [Fact]
    public async Task Brush_ProducesAntialiasedEdge()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Brush,
                Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                Foreground = Black,
                Brush = new BrushParameters
                {
                    DiameterPx = 40,
                    Hardness = 1,
                    Opacity = 1f,
                    Flow = 1f,
                    SpacingFraction = 0.25f,
                },
            }
        );
        s.Update(
            InteractiveInput.Stroke(new StrokePoint(new PointD(64, 64), 1f, PointerKind.Mouse, 0))
        );
        await s.CommitAsync(Ct);

        bool sawIntermediate = false;
        for (int y = 40; y < 88 && !sawIntermediate; y++)
        for (int x = 40; x < 88; x++)
        {
            int v = ReadPixel(doc, Background, x, y).R;
            if (v is > 0 and < 255)
            {
                sawIntermediate = true;
                break;
            }
        }
        Assert.True(
            sawIntermediate,
            "the antialiased brush rim should produce intermediate values"
        );
    }

    // Flow < 1 accumulates toward, but never past, the opacity cap.
    [Fact]
    public async Task Stroke_LowFlow_ApproachesButNeverExceedsOpacityCap()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black);
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Brush,
                Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                Foreground = White,
                Brush = new BrushParameters
                {
                    DiameterPx = 40,
                    Hardness = 1,
                    Opacity = 0.5f,
                    Flow = 0.1f,
                    SpacingFraction = 0.1f,
                },
            }
        );
        await Post(s, BackAndForth(56, 72, 64, passes: 60));
        int v = MaxChannel(doc, 64, 64);
        Assert.True(v <= 128, $"low-flow stroke exceeded the 50% cap: {v}");
        Assert.True(v > 100, $"low-flow accumulation should approach the cap; only reached {v}");
    }

    [Fact]
    public async Task Stroke_On16BitDocument_PaintsAtFullDepth()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black, depth: ColorDepth.Bpc16);
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Brush,
                Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                Foreground = White,
                Brush = new BrushParameters
                {
                    DiameterPx = 40,
                    Hardness = 1,
                    Opacity = 1f,
                    Flow = 1f,
                    SpacingFraction = 0.25f,
                },
            }
        );
        s.Update(
            InteractiveInput.Stroke(new StrokePoint(new PointD(64, 64), 1f, PointerKind.Mouse, 0))
        );
        await s.CommitAsync(Ct);
        var (_, _, r, a) = ReadPixel(doc, Background, 64, 64);
        Assert.Equal(65535, r); // full white at 16-bit depth
        Assert.Equal(65535, a);
    }

    // The commit fold targets the descriptor's layer, not the default background raster.
    [Fact]
    public async Task Stroke_TargetsSpecifiedLayer_NotTheBackground()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(128, 128);
        var top = new LayerId(2);
        var doc = DocWith(
            engine,
            canvas,
            ColorDepth.Bpc8,
            DocumentSelection.Empty,
            Raster(Background, Black, canvas, ColorDepth.Bpc8, engine.Store),
            Raster(top, Black, canvas, ColorDepth.Bpc8, engine.Store)
        );
        using var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Brush,
                Target = new PaintTarget(top, PaintTargetKind.LayerPixels),
                Foreground = White,
                Brush = new BrushParameters
                {
                    DiameterPx = 40,
                    Hardness = 1,
                    Opacity = 1f,
                    Flow = 1f,
                    SpacingFraction = 0.25f,
                },
            }
        );
        s.Update(
            InteractiveInput.Stroke(new StrokePoint(new PointD(64, 64), 1f, PointerKind.Mouse, 0))
        );
        await s.CommitAsync(Ct);
        Assert.Equal(255, ReadPixel(doc, top, 64, 64).R); // top painted
        Assert.Equal(0, ReadPixel(doc, Background, 64, 64).R); // background untouched
    }

    [Fact]
    public async Task Stroke_OnNonRasterLayer_ThrowsInvalidLayerOperation()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        var descriptor = new BrushStrokeDescriptor
        {
            Tool = BrushToolKind.Brush,
            Target = new PaintTarget(LayerId.Root, PaintTargetKind.LayerPixels), // the group root
            Foreground = Black,
            Brush = new BrushParameters
            {
                DiameterPx = 20,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
            },
        };
        Assert.Throws<InvalidLayerOperationException>(() => doc.BeginBrushStroke(descriptor));
    }

    [Theory]
    [InlineData(PaintTargetKind.AlphaChannel)]
    public async Task Stroke_OnUnsupportedTargetKind_ThrowsNotSupported(PaintTargetKind kind)
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        var descriptor = new BrushStrokeDescriptor
        {
            Tool = BrushToolKind.Brush,
            Target = new PaintTarget(Background, kind),
            Foreground = Black,
            Brush = new BrushParameters
            {
                DiameterPx = 20,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
            },
        };
        Assert.Throws<NotSupportedException>(() => doc.BeginBrushStroke(descriptor));
    }

    [Fact]
    public async Task Cancel_LeavesDocumentUnchanged()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, Black);
        var before = doc.CurrentRevision;
        var s = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Brush,
                Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                Foreground = White,
                Brush = new BrushParameters
                {
                    DiameterPx = 40,
                    Hardness = 1,
                    Opacity = 1f,
                    Flow = 1f,
                    SpacingFraction = 0.25f,
                },
            }
        );
        s.Update(
            InteractiveInput.Stroke(new StrokePoint(new PointD(64, 64), 1f, PointerKind.Mouse, 0))
        );
        s.Cancel();
        Assert.Same(before, doc.CurrentRevision);
        Assert.Equal(0, MaxChannel(doc, 64, 64));
    }

    // S1 residence idiom: a committed stroke's tiles free once the document closes.
    [Fact]
    public async Task Stroke_CommitThenClose_ReturnsPoolToBaseline()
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
        using (
            var s = doc.BeginBrushStroke(
                new BrushStrokeDescriptor
                {
                    Tool = BrushToolKind.Brush,
                    Target = new PaintTarget(Background, PaintTargetKind.LayerPixels),
                    Foreground = White,
                    Brush = new BrushParameters
                    {
                        DiameterPx = 40,
                        Hardness = 1,
                        Opacity = 1f,
                        Flow = 1f,
                        SpacingFraction = 0.25f,
                    },
                }
            )
        )
        {
            s.Update(
                InteractiveInput.Stroke(
                    new StrokePoint(new PointD(64, 64), 1f, PointerKind.Mouse, 0)
                )
            );
            await s.CommitAsync(Ct);
        }
        Assert.True(pool.ResidentBytes > 0); // the committed tile(s) are resident while the doc is open
        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }
}
