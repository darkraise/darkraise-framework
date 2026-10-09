namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphConnectZOrderTests
{
    public NodeGraphConnectZOrderTests() => ThemeManager.Initialize();

    /// <summary>A big node with a small one stacked over it, both perimeter-attached and overlapping.</summary>
    private static NodeGraph Stacked(int smallZIndex)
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
                Id = "big",
                X = 100f,
                Y = 100f,
                Width = 200f,
                Height = 200f,
                EdgeAttachment = EdgeAttachment.Perimeter,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "small",
                X = 150f,
                Y = 150f,
                Width = 60f,
                Height = 60f,
                EdgeAttachment = EdgeAttachment.Perimeter,
                ZIndex = smallZIndex,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "source",
                X = 500f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        return graph;
    }

    private static string? DropTargetIdAt(NodeGraph graph, float x, float y)
    {
        var source = graph.Nodes["source"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 550, 125);
        graph.OnMouseMove((int)x, (int)y);
        string? id = graph.ConnectionSnapTargetForTests?.Node.Id;
        graph.CancelConnectionForTests();
        return id;
    }

    [Fact]
    public void TheNodeOnTopTakesTheDropWhenTwoOverlap()
    {
        var graph = Stacked(smallZIndex: 1);

        Assert.Equal("small", DropTargetIdAt(graph, 180f, 180f));
    }

    [Fact]
    public void LoweringTheSmallNodeGivesTheDropBackToTheOneBeneathIt()
    {
        var graph = Stacked(smallZIndex: -1);

        Assert.Equal("big", DropTargetIdAt(graph, 180f, 180f));
    }

    [Fact]
    public void TopmostFirstMatchesThePaintOrderReversed()
    {
        var graph = Stacked(smallZIndex: 1);

        Assert.Equal(graph.PaintOrderForTests.Reverse().Select(n => n.Id), graph.TopmostFirstForTests().Select(n => n.Id));
    }
}
