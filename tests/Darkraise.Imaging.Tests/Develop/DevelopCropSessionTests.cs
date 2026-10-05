using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopCropSessionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Brighter =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 0.5 },
        };

    [Fact]
    public async Task ACropModeFrame_PublishesTheSquare_TheFrame_AndTheShiftedGeometry()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        var crop = new DevelopCrop(3, new RectD(150, 180, 300, 200));
        await session.UpdateAsync(new DevelopSessionValue(Brighter, crop, true), Ct);

        var revision = h.Document.CurrentRevision;
        Assert.Equal(new SizeI(640, 640), revision.CanvasSize);
        Assert.Equal(crop.Frame, revision.Develop!.PreviewFrame);
        Assert.Equal(
            new DevelopGeometry(DevelopOrientation.Normal, 3, new PointD(64, 128)),
            revision.Develop.Geometry
        );
        Assert.Equal(Brighter, revision.Develop.Parameters);
    }

    [Fact]
    public async Task AnAppliedCrop_PublishesTheFrameAsTheCanvas()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        var crop = new DevelopCrop(0, new RectD(64 + 50, 128 + 40, 300, 200));
        await session.UpdateAsync(new DevelopSessionValue(Brighter, crop, false), Ct);

        var revision = h.Document.CurrentRevision;
        Assert.Equal(new SizeI(300, 200), revision.CanvasSize);
        Assert.Null(revision.Develop!.PreviewFrame);
        Assert.Equal(
            new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(-50, -40)),
            revision.Develop.Geometry
        );
    }

    [Fact]
    public async Task AnUnchangedCrop_KeepsTheCommittedGeometryExactly()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.Document.ExecuteAsync(
            DevelopFollowsGeometryTests.CommandFor("crop-straighten"),
            ct: Ct
        );
        var committed = h.Document.CurrentRevision.Develop!;
        var canvas = h.Document.CurrentRevision.CanvasSize;

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(
            new DevelopSessionValue(Brighter, DevelopCrop.FromCommitted(committed, canvas), false),
            Ct
        );
        Assert.Same(committed.Geometry, h.Document.CurrentRevision.Develop!.Geometry);
        Assert.Equal(canvas, h.Document.CurrentRevision.CanvasSize);
    }

    [Fact]
    public async Task Cancelling_RestoresTheCanvasAndTheGeometry()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(
            new DevelopSessionValue(
                Brighter,
                new DevelopCrop(5, new RectD(150, 180, 300, 200)),
                true
            ),
            Ct
        );
        await session.DisposeAsync();

        Assert.Equal(new SizeI(512, 384), h.Document.CurrentRevision.CanvasSize);
        Assert.True(h.Document.CurrentRevision.Develop!.Geometry.IsIdentity);
    }

    [Fact]
    public async Task ACropModePreview_RendersTheTurnedPhotographOnTheSquare()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(
            new DevelopSessionValue(
                DevelopParameters.Defaults,
                new DevelopCrop(0, new RectD(64, 128, 512, 384)),
                true
            ),
            Ct
        );
        // The square's top-left tile is outside the photograph (which starts at 64, 128), and the
        // tile at (1, 1) is inside it.
        var corner = DevelopTestHarness.PreviewTileOf(h.Document, new TileIndex(0, 0));
        Assert.Equal(0, corner[3]);
        var inside = DevelopTestHarness.PreviewTileOf(h.Document, new TileIndex(1, 1));
        Assert.Equal(255, inside[3]);
    }
}
