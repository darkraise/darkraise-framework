namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphResizeTests
{
    public NodeGraphResizeTests() => ThemeManager.Initialize();

    private static NodeGraph OneNode()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        return graph;
    }

    [Fact]
    public void ResizeHandlesAreFoundOnlyOnSelectedResizableNodes()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;

        Assert.Null(graph.ResizeHandleAt(200f, 150f)); // bottom-right corner, not resizable

        node.Resizable = true;
        Assert.Null(graph.ResizeHandleAt(200f, 150f)); // resizable but not selected

        graph.SelectNode(node);
        var hit = graph.ResizeHandleAt(200f, 150f);
        Assert.Equal(GraphResizeHandle.BottomRight, hit!.Value.Handle);
    }

    [Fact]
    public void EachOfTheSixHandlesIsPickable()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        graph.SelectNode(node);

        Assert.Equal(GraphResizeHandle.TopLeft, graph.ResizeHandleAt(100f, 100f)!.Value.Handle);
        Assert.Equal(GraphResizeHandle.Top, graph.ResizeHandleAt(150f, 100f)!.Value.Handle);
        Assert.Equal(GraphResizeHandle.TopRight, graph.ResizeHandleAt(200f, 100f)!.Value.Handle);
        Assert.Equal(GraphResizeHandle.BottomRight, graph.ResizeHandleAt(200f, 150f)!.Value.Handle);
        Assert.Equal(GraphResizeHandle.Bottom, graph.ResizeHandleAt(150f, 150f)!.Value.Handle);
        Assert.Equal(GraphResizeHandle.BottomLeft, graph.ResizeHandleAt(100f, 150f)!.Value.Handle);
    }

    /// <summary>
    /// The mid-edge points are where the default connection handles live. No resize grip may claim
    /// them, or dragging a node's connector would start a resize instead of a connection.
    /// </summary>
    [Fact]
    public void TheConnectionHandlePointsCarryNoResizeGrip()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        graph.SelectNode(node);

        Assert.Null(graph.ResizeHandleAt(200f, 125f)); // "out" handle
        Assert.Null(graph.ResizeHandleAt(100f, 125f)); // "in" handle
        Assert.NotNull(graph.HandleAt(200f, 125f)); // Spec 1 connection handle unchanged
    }

    /// <summary>
    /// The brief's own three tests never exercise "selected but not resizable" against
    /// <see cref="NodeGraph.ResizeHandleAt"/> (only against painting) — without this, dropping the
    /// <c>Resizable</c> check from the hit test would slip through unnoticed.
    /// </summary>
    [Fact]
    public void SelectedNonResizableNodeHasNoResizeHandle()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);

        Assert.Null(graph.ResizeHandleAt(200f, 150f));
    }

    [Fact]
    public void SelectedResizableNodePaintsSixGrips()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        graph.SelectNode(node);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(6, graph.HostFor(node)!.ResizeHandlePaintCountForTests);
    }

    [Fact]
    public void UnselectedResizableNodePaintsNoGrips()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.HostFor(node)!.ResizeHandlePaintCountForTests);
    }

    [Fact]
    public void SelectedNonResizableNodePaintsNoGrips()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.HostFor(node)!.ResizeHandlePaintCountForTests);
    }
}
