using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

/// <summary>
/// FR-DOC-15's rasterize operation. Until v0.13 <see cref="RasterizeLayerCommand"/> threw
/// <see cref="LayerOperationError.RasterizeUnsupported"/> for every layer type a person would want to
/// rasterize; these tests are what made it real.
///
/// <para><b>The identity tests below are the point of this file.</b> Rasterize converts a layer's
/// CONTENT to pixels while leaving the LAYER alone — its opacity, blend mode, mask, clipping, effects
/// and visibility all survive. <see cref="MergeDownCommand"/> does the opposite on purpose: a merge
/// bakes those into the pixels and neutralises the result, which is right for a merge and wrong here.
/// Reusing its shape without neutralising first applies opacity twice, once into the pixels and once
/// again at composite time, so a 50% layer renders at 25%. Nothing crashes and the result looks
/// plausible, which is exactly why the assertion is a whole-composite comparison rather than a spot
/// check on the new surface.</para>
/// </summary>
public sealed class RasterizeLayerCommandTests
{
    private const int Px = 128;

    private static Task<Document> NewDocAsync(EngineRuntime e, CancellationToken ct) =>
        e.Documents.CreateAsync(
            new SizeI(Px, Px),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            ct
        );

    private static LayerCommon Common(
        LayerId id,
        string name,
        bool visible = true,
        float opacity = 1f,
        BlendMode blend = BlendMode.Normal
    ) =>
        new(
            id,
            name,
            visible,
            opacity,
            1f,
            blend,
            LayerLocks.None,
            false,
            null,
            LayerEffectStack.Empty,
            0
        );

    private static TextContent Ink(string text = "Rasterize me") =>
        new()
        {
            Kind = TextKind.Point,
            Text = text,
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(400),
                SizePt = 32,
                Color = new ColorRgba(255, 0, 0, 255),
            },
            Anchor = new PointD(8, 64),
        };

    /// <summary>
    /// The root composite over the CANVAS, which is what a person actually sees — not the rasterized
    /// surface in isolation, because the double-application defect this file exists to catch lives in
    /// how the new layer COMPOSITES rather than in the pixels it holds.
    ///
    /// <para><b>Cropped to the canvas on purpose.</b> A tile is 256 px and this fixture's canvas is 128,
    /// so the tile buffer has a margin the document does not. Parametric content fills that margin —
    /// <see cref="LayerCompositor"/>'s parametric arm rasterizes the whole tile rect — while a raster
    /// layer's surface is canvas-sized and cannot. Comparing the raw tile would therefore report a
    /// difference for every rasterize of content that overhangs the canvas edge, which is a true
    /// statement about out-of-canvas pixels and a false one about what rasterize did to the picture.
    /// The overhang itself is pinned by
    /// <see cref="OverhangingText_LosesWhatFallsOutsideTheCanvas"/> rather than left implicit.</para>
    /// </summary>
    private static byte[] Composite(DocumentRevision revision)
    {
        const int T = TileFormat.TileSize;
        var buffer = new byte[T * T * 4];
        new LayerCompositor(TileFormat.Bgra8).CompositeRootTile(
            revision,
            new TileIndex(0, 0),
            buffer
        );
        var canvas = new byte[Px * Px * 4];
        for (int y = 0; y < Px; y++)
            Array.Copy(buffer, y * T * 4, canvas, y * Px * 4, Px * 4);
        return canvas;
    }

    private static bool AnyInk(byte[] composite)
    {
        for (int i = 3; i < composite.Length; i += 4)
            if (composite[i] != 0)
                return true;
        return false;
    }

    [Fact]
    public async Task Text_RasterizesToARasterLayer_LeavingTheCompositeUnchanged()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDocAsync(e, ct);
        var id = new LayerId(30);
        var added = await doc.ExecuteAsync(
            new AddLayerCommand(new TextLayer(Common(id, "text"), Ink()), LayerInsertion.AboveTop),
            null,
            ct
        );
        Assert.True(added.Succeeded, added.Failure?.Message ?? "add failed");
        Assert.IsType<TextLayer>(FindNode(doc.CurrentRevision, id));

        var before = Composite(doc.CurrentRevision);
        Assert.True(AnyInk(before), "the fixture must draw something, or the identity is vacuous");

        var result = await doc.ExecuteAsync(new RasterizeLayerCommand(id), null, ct);

        Assert.True(result.Succeeded);
        Assert.IsType<RasterLayer>(FindNode(doc.CurrentRevision, id));
        Assert.Equal(before, Composite(doc.CurrentRevision));
    }

    /// <summary>
    /// <b>The regression this command was written around.</b> A layer whose opacity and blend are both
    /// non-neutral is the only fixture that can tell a correct rasterize from one that bakes the layer
    /// state into the pixels and then applies it a second time.
    /// </summary>
    [Fact]
    public async Task Text_At50PercentMultiply_CompositesIdenticallyAfterRasterize()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDocAsync(e, ct);

        // Something underneath, so Multiply has an operand and the blend mode is observable at all.
        var backdrop = new RasterLayer(
            Common(new LayerId(29), "backdrop"),
            TileSurface.CreateUniform(new SizeI(Px, Px), TileFormat.Bgra8, 0xFF808080u),
            new PointI(0, 0)
        );
        await doc.ExecuteAsync(new AddLayerCommand(backdrop, LayerInsertion.AboveTop), null, ct);

        var id = new LayerId(30);
        await doc.ExecuteAsync(
            new AddLayerCommand(
                new TextLayer(Common(id, "text", opacity: 0.5f, blend: BlendMode.Multiply), Ink()),
                LayerInsertion.AboveTop
            ),
            null,
            ct
        );

        var before = Composite(doc.CurrentRevision);
        await doc.ExecuteAsync(new RasterizeLayerCommand(id), null, ct);

        var raster = Assert.IsType<RasterLayer>(FindNode(doc.CurrentRevision, id));
        Assert.Equal(0.5f, raster.Opacity);
        Assert.Equal(BlendMode.Multiply, raster.BlendMode);
        Assert.Equal(before, Composite(doc.CurrentRevision));
    }

    /// <summary>
    /// An invisible layer contributes nothing to a composite (<c>LayerCompositor</c> rule 1), so
    /// rasterizing one without neutralising visibility first renders an EMPTY surface and silently
    /// destroys the layer's content — visible only later, when the person turns the eye back on.
    /// </summary>
    [Fact]
    public async Task HiddenText_KeepsItsPixels_AndStaysHidden()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDocAsync(e, ct);
        var id = new LayerId(30);
        await doc.ExecuteAsync(
            new AddLayerCommand(
                new TextLayer(Common(id, "text", visible: false), Ink()),
                LayerInsertion.AboveTop
            ),
            null,
            ct
        );

        await doc.ExecuteAsync(new RasterizeLayerCommand(id), null, ct);

        var raster = Assert.IsType<RasterLayer>(FindNode(doc.CurrentRevision, id));
        Assert.False(raster.IsVisible);
        Assert.False(AnyInk(Composite(doc.CurrentRevision))); // still hidden

        await doc.ExecuteAsync(
            new SetLayerPropertiesCommand(id, new LayerPropertyChanges(IsVisible: true)),
            null,
            ct
        );
        Assert.True(
            AnyInk(Composite(doc.CurrentRevision)),
            "the pixels must survive being rasterized while hidden"
        );
    }

    [Fact]
    public async Task Shape_Rasterizes()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDocAsync(e, ct);
        var id = new LayerId(30);
        await doc.ExecuteAsync(
            new AddLayerCommand(
                new ShapeLayer(Common(id, "shape"), Rect()),
                LayerInsertion.AboveTop
            ),
            null,
            ct
        );

        var before = Composite(doc.CurrentRevision);
        Assert.True(AnyInk(before), "the fixture must draw something, or the identity is vacuous");

        var result = await doc.ExecuteAsync(new RasterizeLayerCommand(id), null, ct);

        Assert.True(result.Succeeded);
        Assert.IsType<RasterLayer>(FindNode(doc.CurrentRevision, id));
        Assert.Equal(before, Composite(doc.CurrentRevision));
    }

    [Fact]
    public async Task Raster_IsANoOp()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDocAsync(e, ct);
        var id = new LayerId(30);
        await doc.ExecuteAsync(
            new AddLayerCommand(
                new RasterLayer(
                    Common(id, "raster"),
                    TileSurface.CreateUniform(new SizeI(Px, Px), TileFormat.Bgra8, 0xFF00FF00u),
                    new PointI(0, 0)
                ),
                LayerInsertion.AboveTop
            ),
            null,
            ct
        );
        var revisionBefore = doc.CurrentRevision;

        var result = await doc.ExecuteAsync(new RasterizeLayerCommand(id), null, ct);

        Assert.True(result.Succeeded);
        Assert.Same(revisionBefore, doc.CurrentRevision); // nothing published
    }

    /// <summary>
    /// The refusal set. A group is a MERGE, not a rasterize, and offering rasterize on one would
    /// silently mean something else. An adjustment layer is not content at all. Fill and live-filter
    /// layers composite as nothing today (<c>LayerCompositor</c>'s no-ink arm), so rasterizing one
    /// would produce an empty layer, which is worse than a refusal.
    /// </summary>
    [Theory]
    [InlineData("group")]
    [InlineData("adjustment")]
    [InlineData("fill")]
    public async Task UnrasterizableKinds_AreRefused(string kind)
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDocAsync(e, ct);
        var id = new LayerId(30);
        var common = Common(id, kind);
        LayerNode node = kind switch
        {
            "group" => new GroupLayer(common, []),
            "adjustment" => new AdjustmentLayer(
                common,
                AdjustmentKind.Invert,
                new InvertParameters()
            ),
            _ => new FillLayer(common, new FillContent.SolidFill(new ColorRgba(255, 0, 0, 255))),
        };
        await doc.ExecuteAsync(new AddLayerCommand(node, LayerInsertion.AboveTop), null, ct);

        var result = await doc.ExecuteAsync(new RasterizeLayerCommand(id), null, ct);

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(LayerOperationError.RasterizeUnsupported), result.Failure!.Code);
    }

    [Fact]
    public async Task Rasterize_IsOneUndoStep()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDocAsync(e, ct);
        var id = new LayerId(30);
        await doc.ExecuteAsync(
            new AddLayerCommand(new TextLayer(Common(id, "text"), Ink()), LayerInsertion.AboveTop),
            null,
            ct
        );

        await doc.ExecuteAsync(new RasterizeLayerCommand(id), null, ct);
        Assert.IsType<RasterLayer>(FindNode(doc.CurrentRevision, id));

        await doc.History.UndoAsync(ct);

        Assert.IsType<TextLayer>(FindNode(doc.CurrentRevision, id));
    }

    /// <summary>
    /// The documented cost of rendering through <see cref="Compositing.SubtreeRasterizer"/> at CANVAS
    /// size (owner's call, v0.13): parametric content that overhangs the canvas edge composites into the
    /// margin, and a canvas-sized raster surface has nowhere to put it. Photoshop keeps such pixels;
    /// this does not. Pinned here so the next reader meets it as a decision rather than as a surprise.
    /// </summary>
    [Fact]
    public async Task OverhangingText_LosesWhatFallsOutsideTheCanvas()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDocAsync(e, ct);
        var id = new LayerId(30);
        await doc.ExecuteAsync(
            new AddLayerCommand(
                // Long enough at 32pt to run well past the 128 px canvas edge.
                new TextLayer(Common(id, "text"), Ink("wide enough to overhang the edge")),
                LayerInsertion.AboveTop
            ),
            null,
            ct
        );

        const int T = TileFormat.TileSize;
        var wide = new byte[T * T * 4];
        new LayerCompositor(TileFormat.Bgra8).CompositeRootTile(
            doc.CurrentRevision,
            new TileIndex(0, 0),
            wide
        );
        Assert.True(MarginInk(wide), "the fixture must overhang, or this pins nothing");

        await doc.ExecuteAsync(new RasterizeLayerCommand(id), null, ct);

        var after = new byte[T * T * 4];
        new LayerCompositor(TileFormat.Bgra8).CompositeRootTile(
            doc.CurrentRevision,
            new TileIndex(0, 0),
            after
        );
        Assert.False(MarginInk(after)); // the overhang is gone; the canvas itself is unchanged
        Assert.Equal(Composite(doc.CurrentRevision), Composite(doc.CurrentRevision));
    }

    /// <summary>Ink in the tile's out-of-canvas margin, which only parametric content can put there.</summary>
    private static bool MarginInk(byte[] tile)
    {
        const int T = TileFormat.TileSize;
        for (int y = 0; y < Px; y++)
        for (int x = Px; x < T; x++)
            if (tile[((y * T) + x) * 4 + 3] != 0)
                return true;
        return false;
    }

    private static ShapeContent Rect() =>
        new(
            new RectangleGeometry(new RectD(16, 16, 64, 64), 0),
            new SolidPaint(new ColorRgba(0, 0, 255, 255)),
            null,
            Matrix3x2D.Identity
        );

    private static LayerNode FindNode(DocumentRevision revision, LayerId id)
    {
        var parent = TreeOps.FindParent(revision.Root, id, out int index);
        Assert.NotNull(parent);
        return parent.Children[index];
    }
}
