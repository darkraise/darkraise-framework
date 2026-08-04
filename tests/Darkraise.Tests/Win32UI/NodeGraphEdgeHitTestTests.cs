namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphEdgeHitTestTests
{
    public NodeGraphEdgeHitTestTests() => ThemeManager.Initialize();

    private static NodeGraph StraightAcross()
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
                Height = 100f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 0f,
                Width = 100f,
                Height = 100f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.Straight,
            }
        );
        return graph;
    }

    [Fact]
    public void APointOnTheEdge_PicksIt()
    {
        var graph = StraightAcross();

        // The edge runs from (100, 50) to (300, 50) in graph space, which is the same on screen at identity.
        Assert.Equal("e", graph.EdgeAt(200f, 50f)!.Id);
    }

    [Fact]
    public void AnEdgeWithAHiddenEndpoint_IsNotPickable()
    {
        var graph = StraightAcross();
        Assert.NotNull(graph.EdgeAt(200f, 50f));

        graph.Nodes["b"]!.Visible = false;

        Assert.Null(graph.EdgeAt(200f, 50f));
    }

    [Fact]
    public void APointFarFromTheEdge_PicksNothing()
    {
        var graph = StraightAcross();

        Assert.Null(graph.EdgeAt(200f, 200f));
    }

    [Fact]
    public void ThePickAreaIsForgivingWithinAFewPixels()
    {
        var graph = StraightAcross();

        Assert.NotNull(graph.EdgeAt(200f, 54f));
        Assert.Null(graph.EdgeAt(200f, 90f));
    }

    [Fact]
    public void ThePickAreaStaysConstantOnScreenWhenZoomedOut()
    {
        var graph = StraightAcross();
        graph.SetViewport(new GraphViewport(0f, 0f, 0.5f));

        // Graph point (200, 50) is screen (100, 25); 5 device pixels off must still hit.
        Assert.NotNull(graph.EdgeAt(100f, 30f));
    }

    [Fact]
    public void PickingRespectsThePanOffset()
    {
        var graph = StraightAcross();
        graph.SetViewport(new GraphViewport(40f, 25f, 1f));

        Assert.NotNull(graph.EdgeAt(240f, 75f));
        Assert.Null(graph.EdgeAt(200f, 50f));
    }

    [Fact]
    public void TheTopmostEdgeWinsWhenTwoOverlap()
    {
        var graph = StraightAcross();
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e2",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.Straight,
            }
        );

        Assert.Equal("e2", graph.EdgeAt(200f, 50f)!.Id);
    }

    [Fact]
    public void SelectedEdgeWinsEvenWhenEarlierInTheList()
    {
        var graph = StraightAcross();
        graph.Edges[0].Selected = true;
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e2",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.Straight,
            }
        );

        // OnPaintContent draws all selected edges over all unselected ones regardless of list
        // position, so picking must test the selected pass first to match what is visibly on top.
        Assert.Equal("e", graph.EdgeAt(200f, 50f)!.Id);
    }

    [Fact]
    public void DanglingEdges_AreNotPickable()
    {
        var graph = StraightAcross();
        graph.Edges.Clear();
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "d",
                SourceId = "a",
                TargetId = "gone",
                Routing = GraphEdgeRouting.Straight,
            }
        );

        Assert.Null(graph.EdgeAt(200f, 50f));
    }
}
