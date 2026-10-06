using Darkraise.Imaging.Editor.Develop;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Develop;

public sealed class CropFrameMathTests
{
    private static readonly SizeI Photo = new(512, 384);

    private static PointD Centre(RectD r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    [Fact]
    public void Whole_IsThePhotographOnItsSquare()
    {
        Assert.Equal(new RectD(64, 128, 512, 384), CropFrameMath.Whole(Photo));
        Assert.True(CropFrameMath.FrameInside(Photo, 0, CropFrameMath.Whole(Photo)));
        Assert.False(CropFrameMath.Inside(Photo, 0, new PointD(10, 10)));
    }

    [Fact]
    public void ATurnedWholeFrame_ShrinksAboutItsCentre_KeepingItsProportions()
    {
        var whole = CropFrameMath.Whole(Photo);
        var fitted = CropFrameMath.ShrinkToFit(Photo, 10, whole);
        Assert.True(CropFrameMath.FrameInside(Photo, 10, fitted));
        Assert.True(fitted.Width < whole.Width);
        Assert.Equal(whole.Width / whole.Height, fitted.Width / fitted.Height, 9);
        Assert.Equal(Centre(whole).X, Centre(fitted).X, 9);
        Assert.Equal(Centre(whole).Y, Centre(fitted).Y, 9);
    }

    [Fact]
    public void AFrameWhoseCentreIsOutside_IsBroughtToThePhotographsCentre()
    {
        var fitted = CropFrameMath.ShrinkToFit(Photo, 0, new RectD(0, 0, 100, 80));
        Assert.True(CropFrameMath.FrameInside(Photo, 0, fitted));
        Assert.Equal(64 + 256, Centre(fitted).X, 9);
    }

    [Fact]
    public void Move_StopsAtThePhotographsEdge_AndSlidesAlongIt()
    {
        var start = new RectD(200, 250, 100, 80);
        var moved = CropFrameMath.Move(Photo, 0, start, 1000, 20);
        Assert.Equal(64 + 512, moved.X + moved.Width, 3);
        Assert.Equal(270, moved.Y, 3);
    }

    [Fact]
    public void Resize_HoldsALockedRatio_AndAnchorsTheOppositeCorner()
    {
        var start = new RectD(200, 250, 160, 90);
        var resized = CropFrameMath.Resize(
            Photo,
            0,
            start,
            TransformHandleId.BottomRight,
            new PointD(40, 0),
            16.0 / 9
        );
        Assert.Equal(200, resized.X, 9);
        Assert.Equal(250, resized.Y, 9);
        Assert.Equal(16.0 / 9, resized.Width / resized.Height, 9);
        Assert.Equal(200, resized.Width, 9);
    }

    [Fact]
    public void Resize_PastThePhotograph_IsClampedInside()
    {
        var start = new RectD(200, 250, 100, 80);
        var resized = CropFrameMath.Resize(
            Photo,
            5,
            start,
            TransformHandleId.Right,
            new PointD(5000, 0),
            null
        );
        Assert.True(CropFrameMath.FrameInside(Photo, 5, resized));
        Assert.True(resized.Width > 100);
    }

    [Theory]
    [InlineData(5, -5)]
    [InlineData(-3, 3)]
    [InlineData(85, 5)]
    [InlineData(175, 5)]
    public void TheLevelTool_TurnsByTheNegatedFoldedLineAngle(double lineDegrees, double expected)
    {
        double rad = lineDegrees * Math.PI / 180;
        var b = new PointD(100 * Math.Cos(rad), 100 * Math.Sin(rad));
        Assert.Equal(expected, CropFrameMath.LevelAngle(0, new PointD(0, 0), b), 9);
    }

    [Fact]
    public void DraggingAQuarterTurn_IsClampedToTheRange()
    {
        double angle = CropFrameMath.DragAngle(
            0,
            new PointD(0, 0),
            new PointD(10, 0),
            new PointD(0, 10)
        );
        Assert.Equal(45, angle, 9);
        Assert.Equal(-44.99, CropFrameMath.ClampAngle(-45), 9);
    }

    [Fact]
    public void SnapInward_RoundsEachEdgeTowardTheCentre()
    {
        Assert.Equal(
            new RectD(11, 21, 99, 49),
            CropFrameMath.SnapInward(new RectD(10.2, 20.7, 100.5, 50.1))
        );
    }

    [Fact]
    public void WithRatio_FitsInsideTheFrameAboutItsCentre()
    {
        var r = CropFrameMath.WithRatio(new RectD(0, 0, 400, 300), 1);
        Assert.Equal(new RectD(50, 0, 300, 300), r);
    }
}
