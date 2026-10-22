using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopCropTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopState StateOver(SizeI size, DevelopGeometry geometry)
    {
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var surface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0xFF404040ul, store);
        return new DevelopState(
            new EmbeddedSource(surface),
            DevelopParameters.Defaults,
            new LayerId(1),
            DevelopState.CurrentSchemaVersion
        )
        {
            Geometry = geometry,
        };
    }

    [Theory]
    [InlineData(400, 301, 501, 50, 100)]
    [InlineData(512, 384, 640, 64, 128)]
    [InlineData(300, 300, 425, 62, 62)]
    public void TheSquare_IsTheDiagonal_AndTheShiftIsWhole(int w, int h, int side, int sx, int sy)
    {
        Assert.Equal(side, DevelopCrop.SquareSide(new SizeI(w, h)));
        Assert.Equal(new PointI(sx, sy), DevelopCrop.SquareShift(new SizeI(w, h)));
    }

    [Fact]
    public void FromCommitted_AtIdentity_IsTheWholePhotographOnTheSquare()
    {
        var state = StateOver(new SizeI(512, 384), DevelopGeometry.Identity);
        var crop = DevelopCrop.FromCommitted(state, new SizeI(512, 384));
        Assert.Equal(new DevelopCrop(0, new RectD(64, 128, 512, 384)), crop);
        var (g, canvas, frame) = crop.Resolve(state, cropMode: false);
        Assert.True(g.IsIdentity);
        Assert.Equal(new SizeI(512, 384), canvas);
        Assert.Equal(new RectD(0, 0, 512, 384), frame);
    }

    [Fact]
    public void CropMode_PublishesTheSquare_WithTheShiftAsOrigin()
    {
        var state = StateOver(new SizeI(512, 384), DevelopGeometry.Identity);
        var crop = new DevelopCrop(3.5, new RectD(100, 150, 300, 200));
        var (g, canvas, frame) = crop.Resolve(state, cropMode: true);
        Assert.Equal(new DevelopGeometry(DevelopOrientation.Normal, 3.5, new PointD(64, 128)), g);
        Assert.Equal(new SizeI(640, 640), canvas);
        Assert.Equal(crop.Frame, frame);
    }

    [Fact]
    public void AnAngleFreeWholeFrame_LandsOnTheExactPath()
    {
        var state = StateOver(new SizeI(400, 301), DevelopGeometry.Identity);
        var crop = new DevelopCrop(0, new RectD(80, 140, 200, 150));
        var (g, _, _) = crop.Resolve(state, cropMode: false);
        Assert.True(g.IsExactAt(new SizeI(400, 301), 0));
    }

    [Fact]
    public void TheOrientation_IsKept()
    {
        var turned = new DevelopGeometry(DevelopOrientation.Rotate90, 0, new PointD(0, 0));
        var state = StateOver(new SizeI(512, 384), turned);
        var crop = DevelopCrop.FromCommitted(state, new SizeI(384, 512));
        var (g, canvas, _) = crop.Resolve(state, cropMode: false);
        Assert.Equal(turned, g);
        Assert.Equal(new SizeI(384, 512), canvas);
    }

    [Fact]
    public void FromCommittedThenResolve_IsTheSameMap_ForAComposedGeometry()
    {
        var composed = new DevelopGeometry(DevelopOrientation.MirrorHorizontal, -7.25, new PointD(-31.5, 12.25));
        var state = StateOver(new SizeI(512, 384), composed);
        var (g, canvas, _) = DevelopCrop.FromCommitted(state, new SizeI(420, 300)).Resolve(state, false);
        Assert.True(DevelopCrop.SameMap(composed, g, new SizeI(512, 384)));
        Assert.Equal(new SizeI(420, 300), canvas);
    }

    [Theory]
    [InlineData(-45)]
    [InlineData(45.5)]
    [InlineData(double.NaN)]
    public void AnAngleOutsideTheRange_IsRefused(double angle)
    {
        var state = StateOver(new SizeI(512, 384), DevelopGeometry.Identity);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new DevelopCrop(angle, new RectD(64, 128, 100, 100)).Resolve(state, false)
        );
    }

    [Fact]
    public void ASquareBeyondTheDocumentLimits_IsRefused()
    {
        var state = StateOver(new SizeI(30000, 20000), DevelopGeometry.Identity);
        var crop = DevelopCrop.FromCommitted(state, new SizeI(30000, 20000));
        Assert.Throws<DocumentLimitException>(() => crop.Resolve(state, cropMode: true));
    }

    [Fact]
    public void ParametersConvertToASessionValueWithNoCrop()
    {
        DevelopSessionValue value = DevelopParameters.Defaults;
        Assert.Equal(new DevelopSessionValue(DevelopParameters.Defaults, null, false), value);
    }

    [Fact]
    public void SnapInward_RoundsEachEdgeTowardTheCentre_AndKeepsAtLeastOnePixel()
    {
        Assert.Equal(new RectD(11, 21, 99, 49), DevelopCrop.SnapInward(new RectD(10.2, 20.7, 100.5, 50.1)));
        Assert.Equal(new RectD(10, 20, 100, 50), DevelopCrop.SnapInward(new RectD(10, 20, 100, 50)));
        Assert.Equal(new RectD(11, 21, 1, 1), DevelopCrop.SnapInward(new RectD(10.2, 20.2, 0.5, 0.5)));
    }

    [Fact]
    public void SnapInward_TreatsFloatNoiseAroundAWholeEdgeAsThatEdge()
    {
        Assert.Equal(new RectD(10, 20, 100, 50), DevelopCrop.SnapInward(new RectD(10 + 4e-7, 20 - 4e-7, 100, 50)));
    }
}
