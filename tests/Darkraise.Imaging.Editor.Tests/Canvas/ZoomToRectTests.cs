using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class ZoomToRectTests
{
    [Fact]
    public void TheViewFitsTheRectangleAndCentresItInTheViewport()
    {
        var rect = new RectI(100, 50, 40, 20);
        var viewport = new SizeI(800, 600);

        var view = ZoomLadder.ViewFor(rect, viewport);

        Assert.Equal(ZoomLadder.Fit(new SizeI(40, 20), viewport), view.Scale, 9);
        var centre = view.DocumentToScreen(new PointD(120, 60));
        Assert.Equal(400.0, centre.X, 6);
        Assert.Equal(300.0, centre.Y, 6);
    }

    [Fact]
    public void ATinyRectangleIsLimitedByTheTopOfTheZoomRange()
    {
        var view = ZoomLadder.ViewFor(new RectI(5, 5, 1, 1), new SizeI(800, 600));

        Assert.Equal(ZoomLadder.MaxScale, view.Scale, 9);
        var centre = view.DocumentToScreen(new PointD(5.5, 5.5));
        Assert.Equal(400.0, centre.X, 6);
        Assert.Equal(300.0, centre.Y, 6);
    }
}
