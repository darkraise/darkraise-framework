using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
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

    [Fact]
    public async Task RevealRectPansJustEnoughAtTheSameScale_AndLeavesAVisibleRectangleAlone()
    {
        using var canvas = new CanvasControl(post: _ => { }) { Width = 800, Height = 600 };
        await using var workspace = new EditorDocument(
            new FakeDocumentSurface { CanvasSize = new SizeI(4000, 3000) },
            "atlas.tex",
            post: action => action()
        );
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(2.0, new PointD(0, 0)));
        var before = workspace.View;

        canvas.RevealRect(new RectI(10, 10, 20, 20));
        Assert.Same(before, workspace.View);

        canvas.RevealRect(new RectI(500, 350, 40, 20));
        Assert.Equal(2.0, workspace.View.Scale);
        Assert.Equal(new RectD(140, 70, 400, 300), canvas.VisibleDocumentRect);

        canvas.RevealRect(new RectI(10, 20, 10, 10));
        Assert.Equal(new RectD(10, 20, 400, 300), canvas.VisibleDocumentRect);

        canvas.RevealRect(new RectI(1000, 1000, 800, 100));
        Assert.Equal(2.0, workspace.View.Scale);
        Assert.Equal(new RectD(1200, 800, 400, 300), canvas.VisibleDocumentRect);
    }
}
