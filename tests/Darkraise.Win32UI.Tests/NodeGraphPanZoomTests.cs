namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphPanZoomTests
{
    public NodeGraphPanZoomTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph
        {
            Width = w,
            Height = h,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));

        // These tests drive the pan with the left button, the pre-Spec 3 default.
        graph.Options.Interaction.CanvasDragMode = CanvasDragMode.Pan;
        return graph;
    }

    [Fact]
    public void LeftDragOnBlankCanvas_PansTheViewport()
    {
        var graph = Canvas();

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        graph.OnMouseMove(140, 130);
        graph.OnMouseUp(MouseButton.Left, 140, 130);

        Assert.Equal(40f, graph.Viewport.X, 3);
        Assert.Equal(30f, graph.Viewport.Y, 3);
    }

    [Fact]
    public void MiddleDrag_AlsoPans()
    {
        var graph = Canvas();

        graph.OnMouseDownForTests(MouseButton.Middle, 10, 10);
        graph.OnMouseMove(0, 25);
        graph.OnMouseUp(MouseButton.Middle, 0, 25);

        Assert.Equal(-10f, graph.Viewport.X, 3);
        Assert.Equal(15f, graph.Viewport.Y, 3);
    }

    [Fact]
    public void PanningPreservesZoom()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));

        graph.OnMouseDownForTests(MouseButton.Left, 50, 50);
        graph.OnMouseMove(60, 50);
        graph.OnMouseUp(MouseButton.Left, 60, 50);

        Assert.Equal(2f, graph.Viewport.Zoom, 3);
        Assert.Equal(10f, graph.Viewport.X, 3);
    }

    [Fact]
    public void MouseUp_EndsThePanGesture()
    {
        var graph = Canvas();

        graph.OnMouseDownForTests(MouseButton.Left, 50, 50);
        graph.OnMouseUp(MouseButton.Left, 50, 50);
        graph.OnMouseMove(200, 200);

        Assert.Equal(0f, graph.Viewport.X, 3);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void Wheel_ZoomsAboutTheCursor()
    {
        var graph = Canvas();
        var before = graph.ScreenToGraph(300f, 200f);

        bool handled = graph.OnMouseWheelForTests(delta: 120, x: 300, y: 200);
        var after = graph.ScreenToGraph(300f, 200f);

        Assert.True(handled);
        Assert.True(graph.Viewport.Zoom > 1f);
        Assert.Equal(before.X, after.X, 2);
        Assert.Equal(before.Y, after.Y, 2);
    }

    [Fact]
    public void WheelDown_ZoomsOut()
    {
        var graph = Canvas();

        graph.OnMouseWheelForTests(delta: -120, x: 400, y: 300);

        Assert.True(graph.Viewport.Zoom < 1f);
    }

    [Fact]
    public void Wheel_RespectsTheZoomLimits()
    {
        var graph = Canvas();

        for (int i = 0; i < 40; i++)
            graph.OnMouseWheelForTests(delta: 120, x: 400, y: 300);
        Assert.Equal(graph.Options.Viewport.MaxZoom, graph.Viewport.Zoom, 3);

        for (int i = 0; i < 80; i++)
            graph.OnMouseWheelForTests(delta: -120, x: 400, y: 300);
        Assert.Equal(graph.Options.Viewport.MinZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void PanMovesHostedNodesWithTheViewport()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Width = 50f,
            Height = 50f,
        };
        graph.Nodes.Add(node);

        graph.OnMouseDownForTests(MouseButton.Left, 0, 0);
        graph.OnMouseMove(25, 35);
        graph.OnMouseUp(MouseButton.Left, 25, 35);

        Assert.Equal(125, graph.HostFor(node)!.X);
        Assert.Equal(135, graph.HostFor(node)!.Y);
    }

    [Fact]
    public void WheelDuringPan_RebaselinesTheGesture()
    {
        var graph = Canvas();

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        graph.OnMouseWheelForTests(delta: 120, x: 100, y: 100);
        var afterWheel = graph.Viewport;

        graph.OnMouseMove(110, 130);
        graph.OnMouseUp(MouseButton.Left, 110, 130);

        // The zoom from the mid-pan wheel notch must survive the following move, and the pan
        // delta must be measured from the post-wheel viewport, not from the press-time one.
        Assert.Equal(afterWheel.Zoom, graph.Viewport.Zoom, 3);
        Assert.Equal(afterWheel.X + 10f, graph.Viewport.X, 3);
        Assert.Equal(afterWheel.Y + 30f, graph.Viewport.Y, 3);
    }

    [Fact]
    public void ReleasingADifferentButton_DoesNotEndThePan()
    {
        var graph = Canvas();

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        graph.OnMouseMove(120, 100);
        graph.OnMouseUp(MouseButton.Middle, 120, 100);

        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);

        graph.OnMouseMove(140, 100);
        graph.OnMouseUp(MouseButton.Left, 140, 100);

        Assert.Equal(40f, graph.Viewport.X, 3);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    /// <summary>Alt+Tab mid-pan takes the capture, so the release that ends the pan never comes; plain movement must
    /// not keep panning. The view stays where the pan left it, and a loss is never the right-click menu.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LosingCaptureMidPan_EndsThePanWhereItStands(bool moved)
    {
        var graph = Canvas();
        int menus = 0;
        graph.ContextRequested += (_, _) => menus++;

        graph.OnMouseDownForTests(MouseButton.Right, 100, 100);
        if (moved)
            graph.OnMouseMove(140, 130);
        graph.OnMouseCaptureLost();
        var afterLoss = graph.Viewport;

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.False(graph.HasMouseCapture);
        Assert.Equal(moved ? 40f : 0f, afterLoss.X, 3);

        graph.OnMouseMove(300, 300);
        graph.OnMouseUp(MouseButton.Right, 300, 300);

        Assert.Equal(afterLoss.X, graph.Viewport.X, 3);
        Assert.Equal(afterLoss.Y, graph.Viewport.Y, 3);
        Assert.Equal(0, menus);
    }

    [Fact]
    public void MiddleDragFromNodeChrome_PansTheViewport()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Width = 50f,
            Height = 50f,
        };
        graph.Nodes.Add(node);
        var host = graph.HostFor(node)!;

        graph.OnHostPressed(host, MouseButton.Middle, 10, 10);
        graph.OnMouseMove(140, 130);
        graph.OnMouseUp(MouseButton.Middle, 140, 130);

        // Press lands at screen (110, 110); the move to (140, 130) pans by (+30, +20).
        Assert.Equal(30f, graph.Viewport.X, 3);
        Assert.Equal(20f, graph.Viewport.Y, 3);
        Assert.Equal(100f, node.X, 3);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void FitViewOnLoad_FitsWhenNodesArriveAfterTheFirstArrange()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
            Options = { Viewport = { FitViewOnLoad = true } },
        };

        // Empty graph at first arrange: FitView has nothing to fit, so the latch must stay open
        // for the async-load path that adds nodes afterwards.
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        var node = new GraphNode
        {
            Id = "a",
            X = 0f,
            Y = 0f,
            Width = 10f,
            Height = 10f,
        };
        graph.Nodes.Add(node);

        Assert.Equal(graph.Options.Viewport.MaxZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void SetZoomRange_RejectsATransposedPair()
    {
        var graph = Canvas();

        Assert.Throws<ArgumentOutOfRangeException>(() => graph.SetZoomRange(4f, 0.25f));
    }

    [Fact]
    public void SetZoomRange_RejectsANonPositiveMinimum()
    {
        var graph = Canvas();

        Assert.Throws<ArgumentOutOfRangeException>(() => graph.SetZoomRange(0f, 4f));
    }

    /// <summary>
    /// Every viewport change runs the zoom through Math.Clamp, which throws outright on an inverted
    /// range. Rejecting the assignment is what keeps that failure at the line that caused it rather
    /// than at the next innocent pan.
    /// </summary>
    [Fact]
    public void MinZoom_SetAboveMaxZoom_ThrowsAndLeavesTheCanvasUsable()
    {
        var graph = Canvas();

        Assert.Throws<ArgumentOutOfRangeException>(() => graph.Options.Viewport.MinZoom = 8f);

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        graph.OnMouseMove(140, 130);
        graph.OnMouseUp(MouseButton.Left, 140, 130);
        Assert.Equal(40f, graph.Viewport.X, 3);
    }

    [Fact]
    public void NarrowingTheZoomRange_ReclampsTheCurrentZoom()
    {
        var graph = Canvas();
        graph.ZoomAt(400f, 300f, 4f);

        graph.SetZoomRange(0.5f, 2f);

        Assert.Equal(2f, graph.Viewport.Zoom, 3);
    }

    /// <summary>
    /// Pinned at a zoom limit the notch changes nothing, so it must bubble — a canvas parked in a
    /// scrolling page would otherwise swallow the wheel for good once the user reached the limit.
    /// </summary>
    [Fact]
    public void WheelAtTheZoomLimit_IsNotConsumed()
    {
        var graph = Canvas();
        graph.ZoomAt(400f, 300f, graph.Options.Viewport.MaxZoom);

        Assert.False(graph.OnMouseWheelForTests(120, 400, 300));
        Assert.True(graph.OnMouseWheelForTests(-120, 400, 300));
    }
}
