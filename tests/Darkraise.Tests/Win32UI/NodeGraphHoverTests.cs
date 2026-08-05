namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphHoverTests
{
    public NodeGraphHoverTests() => ThemeManager.Initialize();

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

    private static NodeGraph TwoConnectedNodes()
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
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 200f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
            }
        );
        return graph;
    }

    [Fact]
    public void MovingOverAHandleSetsTheHoveredHandle()
    {
        var graph = OneNode(); // node "a" at (100,100) 100x50
        graph.UpdateHover(200, 125); // right handle centre

        Assert.NotNull(graph.HoveredHandle);
        Assert.Equal("out", graph.HoveredHandle!.Value.Handle.Id);
    }

    [Fact]
    public void MovingOverAnEdgeSetsTheHoveredEdge()
    {
        var graph = TwoConnectedNodes();
        var mid = graph.PathFor(graph.Edges["e"]!)!.LabelAnchor;
        var screen = graph.GraphToScreen(mid.X, mid.Y);

        graph.UpdateHover((int)screen.X, (int)screen.Y);

        Assert.Same(graph.Edges["e"], graph.HoveredEdge);
    }

    [Fact]
    public void MovingToBlankCanvasClearsHoverAndRaisesOnce()
    {
        var graph = OneNode();
        graph.UpdateHover(200, 125);
        int raised = 0;
        graph.HoverChanged += (_, _) => raised++;

        graph.UpdateHover(700, 500);
        graph.UpdateHover(710, 510); // still blank - must not raise again

        Assert.Null(graph.HoveredHandle);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void MouseLeaveClearsHoverAndRaisesOnce()
    {
        var graph = OneNode();
        graph.UpdateHover(200, 125);
        int raised = 0;
        graph.HoverChanged += (_, _) => raised++;

        graph.OnMouseLeave();

        Assert.Null(graph.HoveredNode);
        Assert.Null(graph.HoveredEdge);
        Assert.Null(graph.HoveredHandle);
        Assert.Equal(1, raised);
    }
}
