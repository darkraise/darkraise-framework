using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class CanvasHoverTests
{
    private static CanvasControl NewCanvas() => new(post: _ => { }) { Width = 800, Height = 600 };

    private static EditorDocument NewWorkspace(SizeI size) =>
        new(new FakeDocumentSurface { CanvasSize = size }, "photo.jpg", post: action => action());

    [Fact]
    public async Task MovingThePointer_ReportsTheDocumentPointUnderIt()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(new SizeI(4000, 3000));
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(2.0, new PointD(10, 20)));
        int raised = 0;
        canvas.HoverChanged += (_, _) => raised++;

        canvas.HandleMouseMove(100, 50);

        // No window, so one DIP is one physical pixel: (100, 50) / 2 + (10, 20).
        Assert.Equal(new PointD(60, 45), canvas.HoverDocumentPoint);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task TheSamePointTwice_RaisesOnce()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(new SizeI(4000, 3000));
        canvas.Workspace = workspace;
        int raised = 0;
        canvas.HoverChanged += (_, _) => raised++;

        canvas.HandleMouseMove(100, 50);
        canvas.HandleMouseMove(100, 50);

        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task LeavingTheCanvas_ClearsTheHoverPoint()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(new SizeI(4000, 3000));
        canvas.Workspace = workspace;
        canvas.HandleMouseMove(100, 50);
        int raised = 0;
        canvas.HoverChanged += (_, _) => raised++;

        canvas.HandleMouseLeave();

        Assert.Null(canvas.HoverDocumentPoint);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task AChangedView_UnderAStillPointer_MovesTheHoverPoint()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(new SizeI(4000, 3000));
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        canvas.HandleMouseMove(100, 50);
        int raised = 0;
        canvas.HoverChanged += (_, _) => raised++;

        canvas.ApplyView(new CanvasViewState(2.0, new PointD(10, 20)));

        Assert.Equal(new PointD(60, 45), canvas.HoverDocumentPoint);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task AChangedView_AfterTheLeave_KeepsNoHoverPoint()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(new SizeI(4000, 3000));
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        canvas.HandleMouseMove(100, 50);
        canvas.HandleMouseLeave();
        int raised = 0;
        canvas.HoverChanged += (_, _) => raised++;

        canvas.ApplyView(new CanvasViewState(2.0, new PointD(10, 20)));

        Assert.Null(canvas.HoverDocumentPoint);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void WithoutADocument_ThereIsNoHoverPoint()
    {
        using var canvas = NewCanvas();
        int raised = 0;
        canvas.HoverChanged += (_, _) => raised++;

        canvas.HandleMouseMove(100, 50);

        Assert.Null(canvas.HoverDocumentPoint);
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task DetachingTheDocument_ClearsTheHoverPoint()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(new SizeI(4000, 3000));
        canvas.Workspace = workspace;
        canvas.HandleMouseMove(100, 50);

        canvas.Workspace = null;

        Assert.Null(canvas.HoverDocumentPoint);
    }

    [Fact]
    public async Task OverTheSurroundOfASmallPicture_TheHoverPointLiesOutsideThePicture()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(new SizeI(400, 300));
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(-200, -150)));
        int raised = 0;
        canvas.HoverChanged += (_, _) => raised++;
        Assert.True(canvas.IsOnSurround(10, 10));
        Assert.True(canvas.IsOnSurround(790, 590));

        canvas.HandleMouseMove(10, 10);
        Assert.Equal(new PointD(-190, -140), canvas.HoverDocumentPoint);

        canvas.HandleMouseMove(790, 590);
        Assert.Equal(new PointD(590, 440), canvas.HoverDocumentPoint);
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task ACanvasPlacedAwayFromItsHostsOrigin_MapsItsOwnLocalPoints()
    {
        using var canvas = NewCanvas();
        canvas.ArrangeOverride(new Rectangle(50, 30, 800, 600));
        Assert.Equal((50, 30), (canvas.X, canvas.Y));
        await using var workspace = NewWorkspace(new SizeI(4000, 3000));
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(2.0, new PointD(10, 20)));

        canvas.HandleMouseMove(100, 50);

        // The same point as MovingThePointer_ReportsTheDocumentPointUnderIt: the canvas's place in its host plays no part.
        Assert.Equal(new PointD(60, 45), canvas.HoverDocumentPoint);
    }

    [Fact]
    public async Task TheVisibleRect_IsTheViewportInDocumentPixels()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(new SizeI(4000, 3000));
        canvas.Workspace = workspace;

        canvas.ApplyView(new CanvasViewState(2.0, new PointD(10, 20)));

        Assert.Equal(new RectD(10, 20, 400, 300), canvas.VisibleDocumentRect);
    }

    [Fact]
    public void WithoutADocument_ThereIsNoVisibleRect()
    {
        using var canvas = NewCanvas();

        Assert.Null(canvas.VisibleDocumentRect);
    }

    [Fact]
    public async Task CenterOn_PutsThePointAtTheCentre_AtTheSameZoom()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(new SizeI(4000, 3000));
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(2.0, new PointD(0, 0)));

        canvas.CenterOn(new PointD(500, 400));

        Assert.Equal(2.0, workspace.View.Scale);
        Assert.Equal(new RectD(300, 250, 400, 300), canvas.VisibleDocumentRect);
    }
}
