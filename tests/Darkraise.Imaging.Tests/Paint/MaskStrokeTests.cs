using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

// FR-DOC-06 / v0.7c: Document.BeginBrushStroke with a LayerMask target writes grayscale coverage into
// the node's mask. Mirrors BrushStrokeTests' fixture so the two files read as one pattern.
public sealed class MaskStrokeTests
{
    private static readonly LayerId Background = new(1);
    private static readonly LayerId Top = new(2);
    private static readonly ColorRgba White = new(255, 255, 255, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static ulong Pack(ColorRgba c) =>
        (ulong)c.B | ((ulong)c.G << 8) | ((ulong)c.R << 16) | ((ulong)c.A << 24);

    private static LayerCommon Common(LayerId id, LayerLocks locks = LayerLocks.None) =>
        new(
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
        );

    private static RasterLayer Raster(
        LayerId id,
        ColorRgba fill,
        SizeI size,
        TileStore store,
        LayerLocks locks = LayerLocks.None
    ) =>
        new(
            Common(id, locks),
            TileSurface.CreateUniform(size, TileFormat.Bgra8, Pack(fill), store),
            new PointI(0, 0)
        );

    private static Document DocWith(EngineRuntime engine, SizeI size, params LayerNode[] layers)
    {
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create(layers));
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
        return new Document(engine, DocumentId.New(), rev0);
    }

    private static Document SingleLayerDoc(EngineRuntime engine, ColorRgba fill, int size = 128)
    {
        var canvas = new SizeI(size, size);
        return DocWith(engine, canvas, Raster(Background, fill, canvas, engine.Store));
    }

    // Reads the rendered composite, not the mask surface: the claim under test is what a person sees.
    private static ColorRgba SampleComposite(Document doc, int x, int y)
    {
        var dst = new byte[TileFormat.Bgra8.BytesPerTile];
        new LayerCompositor(TileFormat.Bgra8).CompositeRootTile(
            doc.CurrentRevision,
            new TileIndex(x >> 8, y >> 8),
            dst
        );
        int p = (((y & 255) << 8) | (x & 255)) * 4;
        return new ColorRgba(dst[p + 2], dst[p + 1], dst[p], dst[p + 3]);
    }

    private static (byte B, byte G, byte R, byte A) LayerPixelAt(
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
        int idx = (((ly & 255) << 8) | (lx & 255)) * 4;
        var p = lease.Pixels;
        return (p[idx], p[idx + 1], p[idx + 2], p[idx + 3]);
    }

    private static BrushStrokeDescriptor MaskStroke(LayerId layer, ColorRgba color) =>
        new()
        {
            Tool = BrushToolKind.Brush,
            Target = new PaintTarget(layer, PaintTargetKind.LayerMask),
            Foreground = color,
            Brush = new BrushParameters
            {
                DiameterPx = 40,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
            },
        };

    private static void Dab(IInteractiveSession s, double x, double y) =>
        s.Update(
            InteractiveInput.Stroke(new StrokePoint(new PointD(x, y), 1f, PointerKind.Mouse, 0))
        );

    private static async Task AddRevealAllMask(Document doc, LayerId id)
    {
        var r = await doc.ExecuteAsync(
            new AddLayerMaskCommand(id, new MaskInitialContent.RevealAll()),
            ct: Ct
        );
        Assert.True(r.Succeeded);
    }

    private static async Task AddHideAllMask(Document doc, LayerId id)
    {
        var r = await doc.ExecuteAsync(
            new AddLayerMaskCommand(id, new MaskInitialContent.HideAll()),
            ct: Ct
        );
        Assert.True(r.Succeeded);
    }

    // The direct inverse of PaintingBlackOnAMask_HidesThatPartOfTheLayer: white paint on a hide-all
    // mask must REVEAL. This is what discriminates the handler's colour-to-grayscale mapping from a
    // mapping hardcoded to zero, which every black-painting test would still satisfy.
    [Fact]
    public async Task PaintingWhiteOnAHideAllMask_RevealsThatPartOfTheLayer()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddHideAllMask(doc, Background);
        Assert.Equal(0, SampleComposite(doc, 20, 20).A); // hidden to begin with

        using (var session = doc.BeginBrushStroke(MaskStroke(Background, White)))
        {
            Dab(session, 20, 20);
            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }

        Assert.Equal(255, SampleComposite(doc, 20, 20).A); // revealed where painted
        Assert.Equal(0, SampleComposite(doc, 100, 100).A); // still hidden elsewhere
    }

    // A deliberately asymmetric foreground pins the exact luma weights, not merely "not zero".
    // Orange (255, 128, 0) under HslMath.Luma601 = 0.299·255 + 0.587·128 + 0.114·0
    //                                            = 76.245 + 75.136 + 0 = 151.38 → 151.
    // A plausible-but-wrong conversion lands elsewhere: a channel average gives 128, a max gives 255,
    // and swapping the red and blue weights gives 0.114·255 + 0.587·128 = 104. All are outside the
    // tolerance below, so this test fails on any of them.
    [Fact]
    public async Task PaintingAnAsymmetricColourOnAMask_UsesItsLuma601Value()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddRevealAllMask(doc, Background);

        var orange = new ColorRgba(255, 128, 0, 255);
        Assert.Equal(
            151,
            (int)MathF.Round(HslMath.Luma601(255 / 255f, 128 / 255f, 0 / 255f) * 255f)
        );

        using (var session = doc.BeginBrushStroke(MaskStroke(Background, orange)))
        {
            Dab(session, 20, 20);
            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }

        // The layer is opaque white, so the composite alpha IS the mask coverage at that pixel.
        Assert.InRange(SampleComposite(doc, 20, 20).A, 150, 152);
    }

    // A linked mask moves with its layer, and a stroke on it still lands under the document point.
    [Fact]
    public async Task PaintingOnTheMaskOfAMovedLayer_LandsAtTheDocumentPoint()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White, size: 256);
        await AddRevealAllMask(doc, Background);
        await doc.ExecuteAsync(new MoveLayersCommand([Background], new PointI(60, 0)), null, Ct);
        Assert.Equal(new PointI(60, 0), doc.CurrentRevision.FindLayer(Background)!.Mask!.Offset);

        using (var session = doc.BeginBrushStroke(MaskStroke(Background, Black)))
        {
            Dab(session, 100, 40);
            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }

        Assert.Equal(0, SampleComposite(doc, 100, 40).A);
        Assert.Equal(255, SampleComposite(doc, 160, 40).A);
    }

    [Fact]
    public async Task PaintingBlackOnAMask_HidesThatPartOfTheLayer()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddRevealAllMask(doc, Background);

        using (var session = doc.BeginBrushStroke(MaskStroke(Background, Black)))
        {
            Dab(session, 20, 20);
            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }

        Assert.Equal(0, SampleComposite(doc, 20, 20).A); // masked away entirely
        Assert.Equal(255, SampleComposite(doc, 100, 100).A); // still fully revealed
    }

    [Fact]
    public async Task PaintingOnAMask_LeavesTheLayerPixelsUntouched()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddRevealAllMask(doc, Background);
        var before = LayerPixelAt(doc, Background, 20, 20);

        using (var session = doc.BeginBrushStroke(MaskStroke(Background, Black)))
        {
            Dab(session, 20, 20);
            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }

        Assert.Equal(before, LayerPixelAt(doc, Background, 20, 20));
    }

    // doc 05 §Stroke tools: "On mask targets it paints black."
    [Fact]
    public async Task TheEraser_PaintsBlackOnAMask()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddRevealAllMask(doc, Background);

        var descriptor = MaskStroke(Background, White) with { Tool = BrushToolKind.Eraser };
        using (var session = doc.BeginBrushStroke(descriptor))
        {
            Dab(session, 20, 20);
            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }

        Assert.Equal(0, SampleComposite(doc, 20, 20).A);
    }

    [Fact]
    public async Task AMaskStroke_OnALayerWithNoMask_IsRejected()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        var ex = Assert.Throws<InvalidLayerOperationException>(() =>
            doc.BeginBrushStroke(MaskStroke(Background, Black))
        );
        Assert.Equal(LayerOperationError.MaskStateInvalid, ex.Reason);
    }

    // The pixel and transparency locks govern layer content; a mask is not content.
    [Fact]
    public async Task PixelAndTransparencyLocks_DoNotBlockAMaskStroke()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddRevealAllMask(doc, Background);
        Assert.True(
            (
                await doc.ExecuteAsync(
                    new SetLayerPropertiesCommand(
                        Background,
                        new LayerPropertyChanges(Locks: LayerLocks.Pixels | LayerLocks.Transparency)
                    ),
                    ct: Ct
                )
            ).Succeeded
        );

        using var session = doc.BeginBrushStroke(MaskStroke(Background, Black));
        Dab(session, 20, 20);
        Assert.True((await session.CommitAsync(Ct)).Succeeded);

        Assert.Equal(0, SampleComposite(doc, 20, 20).A);
    }

    [Fact]
    public async Task LockAll_DoesBlockAMaskStroke()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddRevealAllMask(doc, Background);
        Assert.True(
            (
                await doc.ExecuteAsync(
                    new SetLayerPropertiesCommand(
                        Background,
                        new LayerPropertyChanges(Locks: LayerLocks.All)
                    ),
                    ct: Ct
                )
            ).Succeeded
        );

        Assert.Throws<LayerLockedException>(() =>
            doc.BeginBrushStroke(MaskStroke(Background, Black))
        );
    }

    [Fact]
    public async Task CloneStamp_IsRefusedOnAMaskTarget()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddRevealAllMask(doc, Background);

        var descriptor = MaskStroke(Background, Black) with
        {
            Tool = BrushToolKind.CloneStamp,
            CloneOptions = new CloneOptions(
                new PointD(60, 60),
                Background,
                Aligned: false,
                SampleAllLayers: false
            ),
        };
        Assert.Throws<NotSupportedException>(() => doc.BeginBrushStroke(descriptor));
    }

    // Deleting the mask mid-stroke breaks the rule that nothing else commits during a gesture, so only the
    // commit's refusal is checked. The refused commit then restores the stroke's baseline, which still
    // holds the mask, and that end state is not something callers may rely on.
    [Fact]
    public async Task AMaskDeletedMidStroke_FailsWithTheTypedMaskError()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddRevealAllMask(doc, Background);

        using var session = doc.BeginBrushStroke(MaskStroke(Background, Black));
        Dab(session, 20, 20);
        // A preview is built from the stroke's baseline, which still holds the deleted node, so one landing
        // after the deletion would bring it back. Let the dab's preview land first.
        await ((InteractiveSession)session).WaitForIdleForTests();
        Assert.True(
            (await doc.ExecuteAsync(new DeleteLayerMaskCommand(Background), ct: Ct)).Succeeded
        );

        var result = await session.CommitAsync(Ct);
        Assert.False(result.Succeeded);
        Assert.Equal(nameof(LayerOperationError.MaskStateInvalid), result.Failure!.Code);
    }

    // The sibling of the mask case: the whole TARGET LAYER vanishes between begin and commit. The commit
    // must fail through the typed InvalidLayerOperationException path, not a NullReferenceException.
    [Fact]
    public async Task ALayerDeletedMidStroke_FailsWithTheTypedLayerError()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(128, 128);
        var doc = DocWith(
            engine,
            canvas,
            Raster(Background, White, canvas, engine.Store),
            Raster(Top, White, canvas, engine.Store)
        );
        await AddRevealAllMask(doc, Top);

        using var session = doc.BeginBrushStroke(MaskStroke(Top, Black));
        Dab(session, 20, 20);
        // A preview is built from the stroke's baseline, which still holds the deleted node, so one landing
        // after the deletion would bring it back. Let the dab's preview land first.
        await ((InteractiveSession)session).WaitForIdleForTests();
        Assert.True(
            (
                await doc.ExecuteAsync(new DeleteLayersCommand(ImmutableArray.Create(Top)), ct: Ct)
            ).Succeeded
        );
        Assert.Null(doc.CurrentRevision.FindLayer(Top));

        var result = await session.CommitAsync(Ct);
        Assert.False(result.Succeeded);
        Assert.Equal(nameof(LayerOperationError.UnknownLayer), result.Failure!.Code);
    }

    // FR-DOC-06's fourth acceptance criterion: painting on the built-in mask limits where the
    // adjustment applies.
    [Fact]
    public async Task PaintingAnAdjustmentLayersMask_LimitsWhereItApplies()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(128, 128);
        var doc = DocWith(
            engine,
            canvas,
            Raster(Background, White, canvas, engine.Store),
            new AdjustmentLayer(Common(Top), AdjustmentKind.Invert, new InvertParameters())
        );
        await AddRevealAllMask(doc, Top);

        using (var session = doc.BeginBrushStroke(MaskStroke(Top, Black)))
        {
            Dab(session, 20, 20);
            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }

        // Where the mask is black the invert does not apply, so the white layer stays white.
        Assert.Equal(255, SampleComposite(doc, 20, 20).R);
        Assert.Equal(0, SampleComposite(doc, 100, 100).R);
    }

    // The mask analogue of the baseline-composite guarantee: overlapping dabs composite ONCE against
    // the pinned baseline, so a stroke that doubles back cannot go past its own opacity.
    [Fact]
    public async Task AMaskStrokeAtHalfOpacity_NeverExceedsHalf()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddRevealAllMask(doc, Background);

        var descriptor = MaskStroke(Background, Black);
        descriptor = descriptor with { Brush = descriptor.Brush with { Opacity = 0.5f } };
        using (var session = doc.BeginBrushStroke(descriptor))
        {
            // Back and forth over the same pixel: three passes, one composite.
            Dab(session, 20, 20);
            Dab(session, 30, 20);
            Dab(session, 20, 20);
            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }

        // Half-hidden, not more. A per-dab composite would drive this toward 0.
        Assert.InRange(SampleComposite(doc, 20, 20).A, 126, 129);
    }

    [Fact]
    public async Task AMaskStroke_IsOneUndoStep()
    {
        await using var engine = NewEngine();
        var doc = SingleLayerDoc(engine, White);
        await AddRevealAllMask(doc, Background);

        using (var session = doc.BeginBrushStroke(MaskStroke(Background, Black)))
        {
            Dab(session, 20, 20);
            Dab(session, 40, 40);
            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }
        Assert.Equal(0, SampleComposite(doc, 20, 20).A);

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Equal(255, SampleComposite(doc, 20, 20).A);
    }
}
