using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class LassoToolControllerTests
{
    private static (LassoToolController Tool, FakeSelectionPort Port, List<string> Reported) New(
        bool polygonal = false
    )
    {
        var port = new FakeSelectionPort();
        var reported = new List<string>();
        var tool = new LassoToolController(
            polygonal ? ToolId.PolygonLasso : ToolId.Lasso,
            polygonal,
            new SelectionModeState(),
            reported.Add
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                () => port
            )
        );
        return (tool, port, reported);
    }

    private static CanvasPointerEvent At(
        double x,
        double y,
        int clickCount = 1,
        KeyModifiers modifiers = KeyModifiers.None
    ) => new(new PointD(x, y), new PointD(x, y), PointerButton.Left, modifiers, clickCount);

    [Fact]
    public async Task AFreehandDragCommitsAPolygonOfItsPoints()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(10, 0));
        tool.PointerMove(At(10, 10));
        tool.PointerUp(At(0, 10));
        await tool.LastOperation;

        var shape = Assert.Single(port.Shapes).Shape;
        Assert.Equal(4, shape.Points.Length);
        Assert.Equal(new PointD(0, 0), shape.Points[0]);
        Assert.Equal(new PointD(0, 10), shape.Points[3]);
    }

    [Fact]
    public async Task FreehandSamplesCloserThanOneDocumentPixelAreDropped()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(0.1, 0));
        tool.PointerMove(At(0.2, 0));
        tool.PointerMove(At(10, 0));
        tool.PointerUp(At(10, 10));
        await tool.LastOperation;

        // A drag across a 4K canvas emits far more samples than a mask needs; keeping them all would
        // push a polygon of thousands of near-identical vertices through the rasterizer.
        Assert.Equal(3, Assert.Single(port.Shapes).Shape.Points.Length);
    }

    [Fact]
    public void EscapeCancelsAnInProgressLassoAndCommitsNothing()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(10, 0));
        bool handled = tool.HandleKey(new KeyChord(0x1B, false, false, false));
        tool.PointerUp(At(10, 10));

        // FR-SEL-02 names this explicitly. It is reachable at all only because CanvasControl now calls
        // HandleKey — through v0.5 nothing did, so the identical gesture on the brush was dead code.
        Assert.True(handled);
        Assert.Empty(port.Shapes);
    }

    [Fact]
    public void AGestureWithFewerThanThreePointsCommitsNothing()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(5, 5));
        tool.PointerUp(At(5, 5));

        Assert.Empty(port.Shapes);
    }

    [Fact]
    public async Task ThePolygonalVariantAccumulatesOnClickAndClosesOnDoubleClick()
    {
        var (tool, port, _) = New(polygonal: true);

        tool.PointerDown(At(0, 0));
        tool.PointerDown(At(10, 0));
        tool.PointerDown(At(10, 10));
        tool.PointerDown(At(10, 10, clickCount: 2));
        await tool.LastOperation;

        Assert.Equal(3, Assert.Single(port.Shapes).Shape.Points.Length);
    }

    [Fact]
    public async Task ThePolygonalVariantClosesOnAClickNearItsFirstPoint()
    {
        var (tool, port, _) = New(polygonal: true);

        tool.PointerDown(At(0, 0));
        tool.PointerDown(At(40, 0));
        tool.PointerDown(At(40, 40));
        tool.PointerDown(At(2, 2)); // within the close radius of (0,0)
        await tool.LastOperation;

        Assert.Equal(3, Assert.Single(port.Shapes).Shape.Points.Length);
    }

    [Fact]
    public void ThePolygonalVariantDoesNotCloseOnASecondClickNearTheFirstPoint()
    {
        var (tool, port, _) = New(polygonal: true);

        tool.PointerDown(At(0, 0));
        tool.PointerDown(At(2, 2)); // near the start, but only two points exist

        // Closing here would make it impossible to place a second vertex near the first, and would
        // commit a degenerate two-point polygon.
        Assert.Empty(port.Shapes);
    }

    [Fact]
    public async Task EnterClosesAnInProgressPolygon()
    {
        var (tool, port, _) = New(polygonal: true);

        tool.PointerDown(At(0, 0));
        tool.PointerDown(At(10, 0));
        tool.PointerDown(At(10, 10));
        bool handled = tool.HandleKey(new KeyChord(0x0D, false, false, false));
        await tool.LastOperation;

        Assert.True(handled);
        Assert.Equal(3, Assert.Single(port.Shapes).Shape.Points.Length);
    }

    [Fact]
    public async Task ThePolygonLatchesItsModeOnTheFirstClickOnly()
    {
        var (tool, port, _) = New(polygonal: true);

        tool.PointerDown(At(0, 0, modifiers: KeyModifiers.Shift)); // Add, latched here
        tool.PointerDown(At(10, 0));
        tool.PointerDown(At(10, 10));
        tool.PointerDown(At(10, 10, clickCount: 2));
        await tool.LastOperation;

        // Latching per click would let the modifier held on the LAST click decide what the whole
        // gesture does, which is neither Photoshop's behaviour nor predictable.
        Assert.Equal(SelectionCombineMode.Add, Assert.Single(port.Shapes).Mode);
    }

    [Fact]
    public void DeactivatingMidGestureCommitsNothing()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(10, 0));
        tool.Deactivate();

        Assert.Empty(port.Shapes);
    }

    [Fact]
    public void TheOverlayOnlyPaintsWhileAGestureIsLive()
    {
        var (tool, _, _) = New();

        Assert.False(tool.PaintsOverlay);
        tool.PointerDown(At(0, 0));
        Assert.True(tool.PaintsOverlay);
        tool.HandleKey(new KeyChord(0x1B, false, false, false));
        Assert.False(tool.PaintsOverlay);
    }

    [Fact]
    public void ThePathIsProjectedInDipsNotPhysicalPixels()
    {
        var (tool, _, _) = New();
        var view = new CanvasViewState(2.0, new PointD(0, 0));

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(30, 10));

        // Document (10,10) at scale 2 is PHYSICAL (20,20); into a DIP context at 150%, 13.33.
        var path = tool.PathFor(view, dpiScale: 1.5);
        Assert.Equal(20.0 / 1.5, path[0].X, 4);
        Assert.Equal(60.0 / 1.5, path[1].X, 4);
    }

    [Fact]
    public async Task ARefusalIsReported()
    {
        var (tool, port, reported) = New();
        port.NextRefusal = "Open a picture first.";

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(10, 0));
        tool.PointerUp(At(10, 10));
        await tool.LastOperation;

        Assert.Equal("Open a picture first.", Assert.Single(reported));
    }
}
