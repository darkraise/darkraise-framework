using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopProviderGeometryTests
{
    private const int S = TileFormat.TileSize;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnOffsetGeometry_ShiftsThePreviewByWholeTiles()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 512);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        byte[] sourceTile = DevelopTestHarness.SampleBaseTileOf(h.Document, new TileIndex(0, 0));
        await h.SetDevelopGeometryAsync(
            new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(S, 0))
        );

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        Assert.Equal(sourceTile, DevelopTestHarness.PreviewTileOf(h.Document, new TileIndex(1, 0)));
        Assert.All(
            DevelopTestHarness.PreviewTileOf(h.Document, new TileIndex(0, 0)),
            b => Assert.Equal(0, b)
        );
    }

    [Fact]
    public async Task AStraightenedPreview_IsTheRegionRenderersOutput()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 512);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        var g = new DevelopGeometry(DevelopOrientation.Normal, 6, new PointD(-12, 9));
        await h.SetDevelopGeometryAsync(g);

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        byte[] preview = DevelopTestHarness.PreviewTileOf(h.Document, new TileIndex(1, 1));

        using var pyramid = h.CreateSourcePyramid();
        var expected = new byte[S * S * 4];
        DevelopRegionRenderer.Render(
            CompiledDevelopPlan.Compile(
                DevelopParameters.Defaults,
                PixelDepth.Unorm8,
                Darkraise.Imaging.Color.Matrix3.SRgbToXyz
            ),
            pyramid,
            null,
            g,
            new RectD(0, 0, 512, 512),
            0,
            new RectI(S, S, S, S),
            expected,
            S * 4,
            PlanePool.Shared,
            Ct
        );
        Assert.Equal(expected, preview);
    }
}
