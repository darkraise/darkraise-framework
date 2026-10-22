using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms.Commands;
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
}
