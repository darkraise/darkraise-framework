using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CommitDevelopGeometryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters ParametersFor(string key) =>
        key == "sharpened"
            ? DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 0.4 },
                Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 60 } },
            }
            : DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 0.4 },
            };

    private static async Task<(byte[][] Preview, CommandResult Result)> PreviewThenBakeAsync(
        DevelopTestHarness h,
        DevelopParameters parameters
    )
    {
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(parameters, Ct);
        var preview = DevelopFollowsGeometryTests.CanvasTiles(h.Document);
        var result = await session.CommitAsync(Ct);
        return (preview, result);
    }

    [Theory]
    [InlineData("crop", "plain")]
    [InlineData("crop-straighten", "sharpened")]
    [InlineData("canvas-size", "plain")]
    public async Task OnAFirstEntryAfterAnEditorCommand_EditInEditorBakesWhatThePreviewShowed(string command, string parameters)
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.Document.ExecuteAsync(DevelopFollowsGeometryTests.CommandFor(command), ct: Ct);
        var offset = ((RasterLayer)h.Document.CurrentRevision.Root.Children[0]).Offset;

        var (preview, result) = await PreviewThenBakeAsync(h, ParametersFor(parameters));

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.False(h.Document.LastDevelopEntryRecaptured);
        Assert.Equal(offset, ((RasterLayer)h.Document.CurrentRevision.Root.Children[0]).Offset);
        DevelopFollowsGeometryTests.AssertOpaquePixelsAgree(preview, DevelopFollowsGeometryTests.CanvasTiles(h.Document));
    }

    [Fact]
    public async Task ACanvasSizeFill_IsDiscardedByTheBakeUnderTheSameWarning()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        var resized = await h.Document.ExecuteAsync(
            new ResizeCanvasCommand(new SizeI(640, 512), CanvasAnchor.Center, new ColorRgba(255, 255, 255, 255)),
            ct: Ct
        );
        Assert.True(resized.Succeeded, resized.Failure?.Message ?? "the canvas was not resized");

        var (_, result) = await PreviewThenBakeAsync(h, ParametersFor("plain"));

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.Contains(result.Warnings, w => w.Code == DevelopWarning.BaseLayerEditsDiscarded);
    }

    [Theory]
    [InlineData("crop", "plain")]
    [InlineData("crop-delete", "plain")]
    [InlineData("crop-straighten", "plain")]
    [InlineData("crop-straighten", "sharpened")]
    [InlineData("rotate-90", "plain")]
    [InlineData("rotate-180", "plain")]
    [InlineData("rotate-arbitrary", "sharpened")]
    [InlineData("flip", "plain")]
    [InlineData("canvas-size", "plain")]
    [InlineData("layer-flip", "plain")]
    [InlineData("layer-half", "sharpened")]
    public async Task AfterAnEditorCommand_EditInEditorBakesWhatThePreviewShowed(string command, string parameters)
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.Document.ExecuteAsync(DevelopFollowsGeometryTests.CommandFor(command), ct: Ct);

        var (preview, result) = await PreviewThenBakeAsync(h, ParametersFor(parameters));
        // A command that forgot to compose still passes the comparisons below whenever entry re-captures
        // the reshaped base (D114) and lines it up by accident; only this flag tells the two apart.
        Assert.False(h.Document.LastDevelopEntryRecaptured, $"{command} was re-captured, not followed");

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.DoesNotContain(result.Warnings, w => w.Code == DevelopWarning.BaseLayerEditsDiscarded);
        DevelopFollowsGeometryTests.AssertOpaquePixelsAgree(preview, DevelopFollowsGeometryTests.CanvasTiles(h.Document));
        var state = h.Document.CurrentRevision.Develop!;
        var baseLayer = (RasterLayer)h.Document.CurrentRevision.Root.Children[0];
        var bounds = state.Geometry.BaseBounds(state.Source.Pixels.Size);
        Assert.Equal(new PointI(bounds.X, bounds.Y), baseLayer.Offset);
        Assert.Equal(new SizeI(bounds.Width, bounds.Height), baseLayer.Surface.Size);
        Assert.Equal(DevelopBaseShape.Of(baseLayer), state.BaseShape);
    }

    [Fact]
    public async Task ADeletingCropThenAGrownCanvas_BakesThePhotographThePreviewShowed()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.Document.ExecuteAsync(DevelopFollowsGeometryTests.CommandFor("crop-delete"), ct: Ct);
        await h.Document.ExecuteAsync(new ResizeCanvasCommand(new SizeI(500, 380), CanvasAnchor.Center, null), ct: Ct);

        var (preview, result) = await PreviewThenBakeAsync(h, ParametersFor("plain"));

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        DevelopFollowsGeometryTests.AssertOpaquePixelsAgree(preview, DevelopFollowsGeometryTests.CanvasTiles(h.Document));
        var baseLayer = (RasterLayer)h.Document.CurrentRevision.Root.Children[0];
        Assert.Equal(new SizeI(512, 384), baseLayer.Surface.Size);
    }

    [Fact]
    public async Task APassthroughBakeAfterACropKeepingPixels_ChangesNoTile()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.Document.ExecuteAsync(DevelopFollowsGeometryTests.CommandFor("crop"), ct: Ct);

        var before = ((RasterLayer)h.Document.CurrentRevision.Root.Children[0]).Surface;
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(DevelopParameters.Defaults, Ct);
        var result = await session.CommitAsync(Ct);

        Assert.True(result.Succeeded);
        var after = ((RasterLayer)h.Document.CurrentRevision.Root.Children[0]).Surface;
        Assert.Equal(before.Size, after.Size);
        for (int ty = 0; ty < before.TilesY; ty++)
        for (int tx = 0; tx < before.TilesX; tx++)
            Assert.Equal(before.GetRef(new TileIndex(tx, ty)), after.GetRef(new TileIndex(tx, ty)));
    }

    [Fact]
    public async Task UndoingABakeThatRebuiltTheBase_RestoresTheEditorsPixels()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.Document.ExecuteAsync(DevelopFollowsGeometryTests.CommandFor("crop-delete"), ct: Ct);
        var before = DevelopFollowsGeometryTests.CanvasTiles(h.Document);
        await PreviewThenBakeAsync(h, ParametersFor("plain"));

        await h.UndoAsync();

        Assert.Equal(before, DevelopFollowsGeometryTests.CanvasTiles(h.Document));
    }

    [Fact]
    public async Task ABaseReshapedBehindDevelopsBack_IsRefusedOnlyOutsideASession()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.MoveBaseLayerToAsync(new PointI(9, 9));

        var refused = await h.Document.ExecuteAsync(new CommitDevelopCommand(ParametersFor("plain")), ct: Ct);
        Assert.False(refused.Succeeded);
        Assert.Contains("enter it again", refused.Failure!.Message, StringComparison.Ordinal);

        var (_, result) = await PreviewThenBakeAsync(h, ParametersFor("plain"));
        Assert.True(result.Succeeded, result.Failure?.Message ?? "re-entry did not repair it");
    }

    [Fact]
    public async Task ACanvasSizeShrinkWithAFillColour_KeepsDevelopsPixels_SoTheBakeDoesNotWarn()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        var developed = ((RasterLayer)h.Document.CurrentRevision.Root.Children[0]).Surface;
        var resized = await h.Document.ExecuteAsync(
            new ResizeCanvasCommand(new SizeI(400, 300), CanvasAnchor.Center, new ColorRgba(255, 255, 255, 255)),
            ct: Ct
        );
        Assert.True(resized.Succeeded, resized.Failure?.Message ?? "the canvas was not resized");
        Assert.Same(developed, ((RasterLayer)h.Document.CurrentRevision.Root.Children[0]).Surface);

        var (_, result) = await PreviewThenBakeAsync(h, ParametersFor("plain"));

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.DoesNotContain(result.Warnings, w => w.Code == DevelopWarning.BaseLayerEditsDiscarded);
    }

    [Theory]
    [InlineData("crop")]
    [InlineData("rotate-90")]
    [InlineData("crop-straighten")]
    public async Task PaintedPixels_MovedByAnEditorCommand_StayUnclaimed(string command)
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.PaintOnTheBaseLayerAsync();
        await h.Document.ExecuteAsync(DevelopFollowsGeometryTests.CommandFor(command), ct: Ct);

        var (_, result) = await PreviewThenBakeAsync(h, ParametersFor("plain"));

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        Assert.Contains(result.Warnings, w => w.Code == DevelopWarning.BaseLayerEditsDiscarded);
    }
}
