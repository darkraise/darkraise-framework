namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphLeftPressInterceptTests
{
    public NodeGraphLeftPressInterceptTests() => ThemeManager.Initialize();

    [Fact]
    public void AHostPressAsksWithItsNodeAndStopsThere()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        var node = graph.Nodes["a"]!;
        GraphNode? asked = null;
        int calls = 0;
        graph.LeftPressIntercept = n =>
        {
            calls++;
            asked = n;
            return true;
        };

        graph.OnHostPressedForTests(graph.HostFor(node)!, MouseButton.Left, 10, 10);
        graph.OnMouseUpForTests(MouseButton.Left, 110, 110);

        Assert.Equal(1, calls);
        Assert.Same(node, asked);
        Assert.Empty(graph.SelectedNodes);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void ACanvasPressAsksWithNoNodeAndStopsThere()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        int calls = 0;
        GraphNode? asked = graph.Nodes["a"];
        graph.LeftPressIntercept = n =>
        {
            calls++;
            asked = n;
            return true;
        };

        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);

        Assert.Equal(1, calls);
        Assert.Null(asked);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void ADeclinedPressSelectsAsBefore()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        var node = graph.Nodes["a"]!;
        graph.LeftPressIntercept = _ => false;

        graph.OnHostPressedForTests(graph.HostFor(node)!, MouseButton.Left, 10, 10);
        graph.OnMouseUpForTests(MouseButton.Left, 110, 110);

        Assert.Contains(node, graph.SelectedNodes);
    }

    [Fact]
    public void RightAndMiddlePressesNeverAsk()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        int calls = 0;
        graph.LeftPressIntercept = _ =>
        {
            calls++;
            return true;
        };

        graph.OnHostPressedForTests(graph.HostFor(graph.Nodes["a"]!)!, MouseButton.Right, 10, 10);
        graph.OnMouseUpForTests(MouseButton.Right, 110, 110);
        graph.OnMouseDownForTests(MouseButton.Middle, 500, 400);
        graph.OnMouseUpForTests(MouseButton.Middle, 500, 400);

        Assert.Equal(0, calls);
    }

    [Fact]
    public void ALockedGraphNeverAsks()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.Options.Interaction.Interactive = false;
        int calls = 0;
        graph.LeftPressIntercept = _ =>
        {
            calls++;
            return true;
        };

        graph.OnHostPressedForTests(graph.HostFor(graph.Nodes["a"]!)!, MouseButton.Left, 10, 10);
        graph.OnMouseUpForTests(MouseButton.Left, 110, 110);
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 500, 400);

        Assert.Equal(0, calls);
    }
}
