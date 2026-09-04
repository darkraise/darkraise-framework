namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using static NodeGraphCorridorRoutingTests;

[Collection("ThemeManager")]
public class NodeGraphCorridorInvalidationTests
{
    public NodeGraphCorridorInvalidationTests() => ThemeManager.Initialize();

    /// <summary>Force the lazy build and return how many builds have run.</summary>
    private static int Builds(NodeGraph graph)
    {
        foreach (var edge in graph.Edges)
            graph.PolylineFor(edge);
        return graph.CorridorBuildCountForTests;
    }

    [Fact]
    public void DuringADragTheMovedNodesEdgesTakeThePlainPathAndTheDropRebuilds()
    {
        var graph = Row();
        Assert.Equal(1, Builds(graph));
        Assert.False(RunsUnder(graph, "e", "b"));

        // Drag a down by 40: the node host sits at (0, 0) in screen space at zoom 1, and 40 is
        // well past the drag threshold.
        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 50, 20);
        graph.OnMouseMove(50, 60);
        Assert.Equal(40f, graph.Nodes["a"]!.Y);
        Assert.Equal(1, graph.CorridorBuildCountForTests);
        Assert.True(RunsUnder(graph, "e", "b"), "mid-drag the moved edge should take the plain path");
        Assert.Equal(1, graph.CorridorBuildCountForTests);

        graph.OnMouseUp(MouseButton.Left, 50, 60);
        Assert.Null(graph.LastRoutingMetrics);
        Assert.Equal(2, Builds(graph));
        Assert.False(RunsUnder(graph, "e", "b"));
    }

    [Fact]
    public void AnUnmovedEdgeChangesLaneAfterTheDrop()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 0f, 100f));
        graph.Nodes.Add(Node("c", 0f, 200f));
        graph.Nodes.Add(Node("t", 200f, 50f));
        graph.Edges.Add(Edge("e1", "a", "t"));
        graph.Edges.Add(Edge("e2", "b", "t"));
        graph.Edges.Add(Edge("e3", "c", "t"));
        float before = VerticalRunX(graph, "e3");

        // Moving c above a makes its edge the first lane; e1 and e2 shift over.
        graph.BeginNodeDragForTests(graph.Nodes["c"]!, 50, 220);
        graph.OnMouseMove(50, -80);
        graph.OnMouseUp(MouseButton.Left, 50, -80);
        Assert.Equal(-100f, graph.Nodes["c"]!.Y);

        Assert.True(VerticalRunX(graph, "e3") < before);
        Assert.True(VerticalRunX(graph, "e3") < VerticalRunX(graph, "e1"));
        Assert.True(VerticalRunX(graph, "e1") < VerticalRunX(graph, "e2"));
    }

    [Fact]
    public void ACancelledDragRestoresTheRoutedPaths()
    {
        var graph = Row();
        Builds(graph);
        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 50, 20);
        graph.OnMouseMove(50, 60);
        Assert.True(RunsUnder(graph, "e", "b"));
        graph.CancelDragForTests();
        Assert.Equal(2, Builds(graph));
        Assert.False(RunsUnder(graph, "e", "b"));
    }

    [Fact]
    public void AMoveOutsideAGestureRebuildsEverything()
    {
        var graph = Row();
        Builds(graph);
        graph.Nodes["b"]!.SetPosition(200f, 200f);
        Assert.Null(graph.LastRoutingMetrics);
        Assert.Equal(2, Builds(graph));
        Assert.Equal(0, graph.LastRoutingMetrics!.Searched);
    }

    [Fact]
    public void AResizeOutsideAGestureRebuilds()
    {
        var graph = Row();
        Builds(graph);
        graph.Nodes["b"]!.Width = 60f;
        Assert.Equal(2, Builds(graph));
    }

    [Fact]
    public void AddingRemovingOrHidingANodeRebuilds()
    {
        var graph = Row();
        Builds(graph);
        graph.Nodes.Add(Node("d", 200f, 100f));
        Assert.Equal(2, Builds(graph));
        graph.Nodes["d"]!.Visible = false;
        Assert.Equal(3, Builds(graph));
        graph.Nodes.Remove(graph.Nodes["d"]!);
        Assert.Equal(4, Builds(graph));
    }

    [Fact]
    public void AddingRemovingOrReroutingAnEdgeRebuilds()
    {
        var graph = Row();
        Builds(graph);
        graph.Edges.Add(Edge("f", "b", "c"));
        Assert.Equal(2, Builds(graph));
        graph.Edges["f"]!.Routing = GraphEdgeRouting.Bezier;
        Assert.Equal(3, Builds(graph));
        graph.Edges.Remove(graph.Edges["f"]!);
        Assert.Equal(4, Builds(graph));
    }

    [Fact]
    public void ReplacingANodeRebuilds()
    {
        var graph = Row();
        Builds(graph);
        // The same id at a different place: b no longer blocks a → c.
        graph.Nodes[1] = Node("b", 200f, 200f);
        Assert.Equal(2, Builds(graph));
        Assert.Equal(0, graph.LastRoutingMetrics!.Searched);
    }

    [Fact]
    public void ADragBackToItsOriginStillRebuildsAMapBuiltMidDrag()
    {
        var graph = Row();
        // An edge that does not touch the dragged node: painting it mid-drag builds the map.
        graph.Edges.Add(Edge("f", "b", "c"));
        Builds(graph);
        graph.InvalidateEdgeGeometryForTests();

        // The first paint after the press builds the map with a at its mid-drag rectangle.
        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 50, 20);
        graph.OnMouseMove(50, 60);
        Assert.Equal(2, Builds(graph));
        graph.OnMouseMove(50, 20);
        graph.OnMouseUp(MouseButton.Left, 50, 20);
        Assert.Equal(0f, graph.Nodes["a"]!.Y);
        Assert.Equal(3, Builds(graph));
        Assert.False(RunsUnder(graph, "e", "b"));
    }

    [Fact]
    public void ADescendantRidingAlongTakesThePlainPathMidDrag()
    {
        var graph = Row();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "x",
                X = 0f,
                Y = 50f,
                Width = 100f,
                Height = 40f,
                ParentId = "a",
            }
        );
        graph.Edges.Add(Edge("f", "x", "c"));
        Builds(graph);
        Assert.False(RunsUnder(graph, "f", "b"));

        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 50, 20);
        graph.OnMouseMove(50, 60);
        Assert.Equal(90f, graph.Nodes["x"]!.Y);
        Assert.True(RunsUnder(graph, "f", "b"), "the child's edge takes the plain path while its parent is dragged");

        graph.OnMouseUp(MouseButton.Left, 50, 60);
        Builds(graph);
        Assert.False(RunsUnder(graph, "f", "b"));
    }

    [Fact]
    public void AMarkerOrLabelChangeKeepsTheRoutes()
    {
        var graph = Row();
        Builds(graph);
        graph.Edges["e"]!.MarkerEnd = GraphMarker.Arrow;
        graph.Edges["e"]!.Label = "renamed";
        Assert.NotNull(graph.LastRoutingMetrics);
        Assert.Equal(1, Builds(graph));
        Assert.False(RunsUnder(graph, "e", "b"));
    }

    [Fact]
    public void TogglingTheRouterOffAndOnRebuildsOnce()
    {
        var graph = Row();
        Builds(graph);
        graph.Options.Edges.RouteAroundObstacles = false;
        Assert.True(RunsUnder(graph, "e", "b"));
        Assert.Equal(1, graph.CorridorBuildCountForTests);
        graph.Options.Edges.RouteAroundObstacles = true;
        Assert.Equal(2, Builds(graph));
    }
}
