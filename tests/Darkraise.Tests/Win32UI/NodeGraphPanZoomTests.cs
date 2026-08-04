namespace Darkraise.Tests.Win32UI;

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
        return graph;
    }

    [Fact]
    public void LeftDragOnBlankCanvas_PansTheViewport()
    {
        var graph = Canvas();

        graph.OnMouseDown(MouseButton.Left, 100, 100);
        graph.OnMouseMove(140, 130);
        graph.OnMouseUp(MouseButton.Left, 140, 130);

        Assert.Equal(40f, graph.Viewport.X, 3);
        Assert.Equal(30f, graph.Viewport.Y, 3);
    }

    [Fact]
    public void MiddleDrag_AlsoPans()
    {
        var graph = Canvas();

        graph.OnMouseDown(MouseButton.Middle, 10, 10);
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

        graph.OnMouseDown(MouseButton.Left, 50, 50);
        graph.OnMouseMove(60, 50);
        graph.OnMouseUp(MouseButton.Left, 60, 50);

        Assert.Equal(2f, graph.Viewport.Zoom, 3);
        Assert.Equal(10f, graph.Viewport.X, 3);
    }

    [Fact]
    public void MouseUp_EndsThePanGesture()
    {
        var graph = Canvas();

        graph.OnMouseDown(MouseButton.Left, 50, 50);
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
        Assert.Equal(graph.MaxZoom, graph.Viewport.Zoom, 3);

        for (int i = 0; i < 80; i++)
            graph.OnMouseWheelForTests(delta: -120, x: 400, y: 300);
        Assert.Equal(graph.MinZoom, graph.Viewport.Zoom, 3);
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

        graph.OnMouseDown(MouseButton.Left, 0, 0);
        graph.OnMouseMove(25, 35);
        graph.OnMouseUp(MouseButton.Left, 25, 35);

        Assert.Equal(125, graph.HostFor(node)!.X);
        Assert.Equal(135, graph.HostFor(node)!.Y);
    }
}
