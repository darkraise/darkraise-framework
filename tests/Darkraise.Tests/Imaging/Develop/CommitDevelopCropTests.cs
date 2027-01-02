using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Vector;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CommitDevelopCropTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Brighter => DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 0.4 } };

    private static DevelopCrop Straightened => new(4, new RectD(64 + 90, 128 + 70, 300, 200));

    private static DevelopCrop Whole => new(0, new RectD(64 + 50, 128 + 40, 300, 200));

    [Fact]
    public async Task ACropAndStraighten_BakesWhatThePreviewShowed()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter, Straightened, false), Ct);
        var preview = DevelopFollowsGeometryTests.CanvasTiles(h.Document);

        var result = await session.CommitAsync(Ct);

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.Equal(new SizeI(300, 200), h.Document.CurrentRevision.CanvasSize);
        DevelopFollowsGeometryTests.AssertOpaquePixelsAgree(preview, DevelopFollowsGeometryTests.CanvasTiles(h.Document));
        Assert.Equal(4, h.Document.CurrentRevision.Develop!.Geometry.AngleDegrees, 9);
    }

    [Fact]
    public async Task CommittingInCropMode_AppliesTheFrame()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter, Straightened, true), Ct);
        var result = await session.CommitAsync(Ct);
        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.Equal(new SizeI(300, 200), h.Document.CurrentRevision.CanvasSize);
    }

    [Fact]
    public async Task ALayerAbove_MovesByTheChangeInGeometry()
    {
        using var h = DevelopTestHarness.DocumentWithLayerAbove(512, 384);
        var top = (RasterLayer)h.Document.CurrentRevision.FindLayer(h.TopLayerId)!;
        var source = h.Document.CurrentRevision.CanvasSize;

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter, Straightened, false), Ct);
        await session.CommitAsync(Ct);

        var after = h.Document.CurrentRevision.Develop!.Geometry;
        var d = after.ToDocument(source) * DevelopGeometry.Identity.ToDocument(source).Invert();
        var expected = SurfaceResample.RotatedBounds(d * Matrix3x2D.Translation(top.Offset.X, top.Offset.Y), top.Surface.Size);
        var moved = (RasterLayer)h.Document.CurrentRevision.FindLayer(h.TopLayerId)!;
        Assert.Equal(new PointI(expected.X, expected.Y), moved.Offset);
        Assert.Equal(new SizeI(expected.Width, expected.Height), moved.Surface.Size);
    }

    [Fact]
    public async Task AWholePixelCrop_ShiftsTheLayersAboveWithoutResampling()
    {
        using var h = DevelopTestHarness.DocumentWithLayerAbove(512, 384);
        var top = (RasterLayer)h.Document.CurrentRevision.FindLayer(h.TopLayerId)!;

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter, Whole, false), Ct);
        await session.CommitAsync(Ct);

        var moved = (RasterLayer)h.Document.CurrentRevision.FindLayer(h.TopLayerId)!;
        Assert.Same(top.Surface, moved.Surface);
        Assert.Equal(new PointI(top.Offset.X - 50, top.Offset.Y - 40), moved.Offset);
    }

    [Fact]
    public async Task GuidesShiftWithAWholeCrop_AndAreDroppedByAStraighten()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.Document.ExecuteAsync(new AddGuideCommand(new Guide(new GuideId(1), GuideOrientation.Vertical, 100)), ct: Ct);
        await using (var session = await h.Document.BeginDevelopAsync(Ct))
        {
            await session.UpdateAsync(new DevelopSessionValue(Brighter, Whole, false), Ct);
            await session.CommitAsync(Ct);
        }
        Assert.Equal(50, h.Document.CurrentRevision.Guides.Single().Position);

        await using var again = await h.Document.BeginDevelopAsync(Ct);
        var crop = DevelopCrop.FromCommitted(h.Document.CurrentRevision.Develop!, h.Document.CurrentRevision.CanvasSize) with
        {
            AngleDegrees = 3,
        };
        await again.UpdateAsync(new DevelopSessionValue(Brighter, crop, false), Ct);
        var result = await again.CommitAsync(Ct);
        Assert.Empty(h.Document.CurrentRevision.Guides);
        Assert.Contains(result.Warnings, w => w.Code == "GuidesDroppedOnRotate");
    }

    [Fact]
    public async Task Undo_RestoresTheCanvasTheLayersAndTheGeometry()
    {
        using var h = DevelopTestHarness.DocumentWithLayerAbove(512, 384);
        var top = (RasterLayer)h.Document.CurrentRevision.FindLayer(h.TopLayerId)!;
        await using (var session = await h.Document.BeginDevelopAsync(Ct))
        {
            await session.UpdateAsync(new DevelopSessionValue(Brighter, Straightened, false), Ct);
            await session.CommitAsync(Ct);
        }
        Assert.Equal(new SizeI(300, 200), h.Document.CurrentRevision.CanvasSize);
        Assert.Equal(4, h.Document.CurrentRevision.Develop!.Geometry.AngleDegrees, 9);

        await h.UndoAsync();

        Assert.Equal(new SizeI(512, 384), h.Document.CurrentRevision.CanvasSize);
        Assert.Same(top, h.Document.CurrentRevision.FindLayer(h.TopLayerId));
        Assert.True(h.Document.CurrentRevision.Develop?.Geometry.IsIdentity ?? true);
    }

    [Fact]
    public async Task APositionLockedBase_RefusesACrop()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.SetBaseLayerLocksAsync(LayerLocks.Position);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter, Whole, false), Ct);
        var result = await session.CommitAsync(Ct);
        Assert.False(result.Succeeded);
        Assert.Contains("Position", result.Failure!.Message, StringComparison.Ordinal);
    }

    private static DevelopCrop Fractional => new(0, new RectD(64 + 50.4, 128 + 40.6, 299.3, 199.2));

    [Fact]
    public async Task CommittingFromCropMode_SnapsAMovedFrameLikeEnter()
    {
        using var h = DevelopTestHarness.DocumentWithLayerAbove(512, 384);
        var top = (RasterLayer)h.Document.CurrentRevision.FindLayer(h.TopLayerId)!;

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter, Fractional, true), Ct);
        var result = await session.CommitAsync(Ct);

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.Equal(new SizeI(298, 198), h.Document.CurrentRevision.CanvasSize);
        var moved = (RasterLayer)h.Document.CurrentRevision.FindLayer(h.TopLayerId)!;
        Assert.Same(top.Surface, moved.Surface);
        Assert.Equal(new PointI(top.Offset.X - 51, top.Offset.Y - 41), moved.Offset);
    }

    [Fact]
    public async Task AFrameNudgedUnderAPixel_CommittedFromCropMode_SnapsBackAndMovesNothing()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using (var first = await h.Document.BeginDevelopAsync(Ct))
        {
            await first.UpdateAsync(new DevelopSessionValue(Brighter, Whole, false), Ct);
            await first.CommitAsync(Ct);
        }
        await h.SetBaseLayerLocksAsync(LayerLocks.Position);
        var committed = DevelopCrop.FromCommitted(h.Document.CurrentRevision.Develop!, h.Document.CurrentRevision.CanvasSize);
        var nudged = committed with
        {
            Frame = new RectD(
                committed.Frame.X - 0.3,
                committed.Frame.Y - 0.3,
                committed.Frame.Width + 0.6,
                committed.Frame.Height + 0.6
            ),
        };

        await using var again = await h.Document.BeginDevelopAsync(Ct);
        await again.UpdateAsync(new DevelopSessionValue(Brighter, nudged, true), Ct);
        var result = await again.CommitAsync(Ct);

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.Equal(new SizeI(300, 200), h.Document.CurrentRevision.CanvasSize);
    }

    [Fact]
    public async Task AnUntouchedFrame_CommittedFromCropMode_KeepsItsEdges()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using (var first = await h.Document.BeginDevelopAsync(Ct))
        {
            await first.UpdateAsync(new DevelopSessionValue(Brighter, Fractional, false), Ct);
            await first.CommitAsync(Ct);
        }
        var committed = h.Document.CurrentRevision.Develop!.Geometry;
        Assert.Equal(new SizeI(299, 199), h.Document.CurrentRevision.CanvasSize);

        await using var again = await h.Document.BeginDevelopAsync(Ct);
        var untouched = DevelopCrop.FromCommitted(h.Document.CurrentRevision.Develop!, h.Document.CurrentRevision.CanvasSize);
        await again.UpdateAsync(new DevelopSessionValue(Brighter, untouched, true), Ct);
        var result = await again.CommitAsync(Ct);

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.Equal(new SizeI(299, 199), h.Document.CurrentRevision.CanvasSize);
        Assert.Equal(committed.Origin, h.Document.CurrentRevision.Develop!.Geometry.Origin);
    }

    [Fact]
    public async Task ALayerAbove_MovesByTheChange_FromANonIdentityGeometry()
    {
        using var h = DevelopTestHarness.DocumentWithLayerAbove(512, 384);
        var top = (RasterLayer)h.Document.CurrentRevision.FindLayer(h.TopLayerId)!;
        await using (var first = await h.Document.BeginDevelopAsync(Ct))
        {
            await first.UpdateAsync(new DevelopSessionValue(Brighter, Whole, false), Ct);
            await first.CommitAsync(Ct);
        }
        var committed = DevelopCrop.FromCommitted(h.Document.CurrentRevision.Develop!, h.Document.CurrentRevision.CanvasSize);
        var next = committed with { Frame = new RectD(committed.Frame.X + 10, committed.Frame.Y + 20, 250, 150) };

        await using var second = await h.Document.BeginDevelopAsync(Ct);
        await second.UpdateAsync(new DevelopSessionValue(Brighter, next, false), Ct);
        var result = await second.CommitAsync(Ct);

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.Equal(new SizeI(250, 150), h.Document.CurrentRevision.CanvasSize);
        var moved = (RasterLayer)h.Document.CurrentRevision.FindLayer(h.TopLayerId)!;
        Assert.Same(top.Surface, moved.Surface);
        Assert.Equal(new PointI(top.Offset.X - 60, top.Offset.Y - 60), moved.Offset);
    }

    [Fact]
    public async Task AFractionalCrop_ResamplesTheSelectionAndAlphaChannels_AndShiftsGuides()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.Document.ExecuteAsync(new AddGuideCommand(new Guide(new GuideId(1), GuideOrientation.Vertical, 100)), ct: Ct);
        await h.Document.ExecuteAsync(
            new SetSelectionShapeCommand(new RectangleShape(new RectD(150, 100, 64, 64)), SelectionCombineMode.Replace),
            ct: Ct
        );
        await h.Document.ExecuteAsync(new KeepSelectionAsChannelCommand(), ct: Ct);
        var crop = new DevelopCrop(0, new RectD(64 + 50.5, 128 + 40, 300, 200));

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter, crop, false), Ct);
        var result = await session.CommitAsync(Ct);

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        var revision = h.Document.CurrentRevision;
        Assert.Equal(49.5, revision.Guides.Single().Position, 9);
        foreach (var mask in new[] { revision.Selection.Active.Mask, revision.AlphaChannels.Single().Surface })
        {
            using var reader = new MaskPixelReader(mask);
            Assert.Equal(255, reader.At(131, 92));
            Assert.Equal(0, reader.At(182, 132));
            // The left edge lands at x = 99.5, so column 99 is half covered; a whole-pixel shift leaves it 0 or 255.
            Assert.InRange(reader.At(99, 92), 96, 160);
            Assert.InRange(reader.At(163, 92), 96, 160);
        }
    }

    private sealed class KeepSelectionAsChannelCommand : DocumentCommand
    {
        public override string DisplayName => "Keep Selection";

        protected internal override DocumentRevision Apply(CommandContext ctx) =>
            ctx.With(channels: [new AlphaChannel(new ChannelId(1), "Spot", ctx.Revision.Selection.Active.Mask)]);
    }

    [Fact]
    public async Task SlicesFollowAWholeCrop_AndAreDroppedByAStraighten()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        var inside = new Slice(new SliceId(1), "inside.tex", new RectI(100, 90, 40, 30));
        var edge = new Slice(new SliceId(2), "edge.tex", new RectI(330, 60, 50, 50));
        var outside = new Slice(new SliceId(3), "outside.tex", new RectI(0, 0, 20, 20));
        Assert.True((await h.Document.ExecuteAsync(new SetSlicesCommand([inside, edge, outside]), null, Ct)).Succeeded);
        await using (var session = await h.Document.BeginDevelopAsync(Ct))
        {
            await session.UpdateAsync(new DevelopSessionValue(Brighter, Whole, false), Ct);
            await session.CommitAsync(Ct);
        }
        Assert.Equal(
            [inside with { Bounds = new RectI(50, 50, 40, 30) }, edge with { Bounds = new RectI(280, 20, 20, 50) }],
            h.Document.CurrentRevision.Slices
        );

        await using var again = await h.Document.BeginDevelopAsync(Ct);
        var crop = DevelopCrop.FromCommitted(h.Document.CurrentRevision.Develop!, h.Document.CurrentRevision.CanvasSize) with
        {
            AngleDegrees = 3,
        };
        await again.UpdateAsync(new DevelopSessionValue(Brighter, crop, false), Ct);
        var result = await again.CommitAsync(Ct);
        Assert.Empty(h.Document.CurrentRevision.Slices);
        Assert.Contains(result.Warnings, w => w.Code == "SlicesDroppedOnRotate");
        await h.Document.History.UndoAsync(Ct);
        Assert.Equal(2, h.Document.CurrentRevision.Slices.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AShapeAbove_MovesByTheChangeInGeometry(bool straighten)
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        var source = h.Document.CurrentRevision.CanvasSize;
        var shape = new ShapeContent(
            new RectangleGeometry(new RectD(200, 150, 40, 30), 0),
            new SolidPaint(new ColorRgba(255, 0, 0, 255)),
            null,
            Matrix3x2D.Identity
        );
        var common = h.Document.CurrentRevision.Root.Children[0].Common with { Id = new LayerId(77), Mask = null };
        var above = new AddLayerCommand(new ShapeLayer(common, shape), LayerInsertion.AboveTop);
        Assert.True((await h.Document.ExecuteAsync(above, null, Ct)).Succeeded);

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter, straighten ? Straightened : Whole, false), Ct);
        await session.CommitAsync(Ct);

        var d =
            h.Document.CurrentRevision.Develop!.Geometry.ToDocument(source)
            * DevelopGeometry.Identity.ToDocument(source).Invert();
        var moved = (ShapeLayer)h.Document.CurrentRevision.Root.Children[^1];
        var expected = d.Transform(new PointD(220, 165));
        var bounds = new ShapeParametricContent(moved.Content).ContentBoundsDoc;
        Assert.Equal(expected.X, bounds.X + (bounds.Width / 2), 6);
        Assert.Equal(expected.Y, bounds.Y + (bounds.Height / 2), 6);
        Assert.NotEqual(220, expected.X, 0);
    }
}
