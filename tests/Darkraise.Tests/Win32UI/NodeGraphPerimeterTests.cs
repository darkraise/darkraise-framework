namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphPerimeterTests
{
    public NodeGraphPerimeterTests() => ThemeManager.Initialize();

    private static NodeGraph Graph()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    private static GraphNode Shape(string id, GraphShape shape, float x, float y) =>
        new()
        {
            Id = id,
            Type = "shape",
            Shape = shape,
            EdgeAttachment = EdgeAttachment.Perimeter,
            X = x,
            Y = y,
            Width = 100f,
            Height = 60f,
        };

    [Fact]
    public void APerimeterEdgeStartsOnTheSourceOutlineFacingTheTarget()
    {
        var graph = Graph();
        graph.Nodes.Add(Shape("a", GraphShape.Ellipse, 0f, 0f));
        graph.Nodes.Add(Shape("b", GraphShape.Rectangle, 300f, 0f));
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.Straight,
            }
        );

        var path = graph.PathFor(graph.Edges["e"]!)!;
        var start = path.Segments[0].To;
        var end = path.Segments[1].To;

        // Ellipse a is centred at (50,30); toward b's centre (350,30) the outline is at (100,30).
        Assert.Equal(100f, start.X, 1);
        Assert.Equal(30f, start.Y, 1);
        // Rectangle b faces back with its left side.
        Assert.Equal(300f, end.X, 1);
        Assert.Equal(30f, end.Y, 1);
    }

    [Fact]
    public void APerimeterEndNeedsNoHandles()
    {
        var graph = Graph();
        graph.Nodes.Add(Shape("a", GraphShape.Diamond, 0f, 0f));
        graph.Nodes.Add(Shape("b", GraphShape.Diamond, 0f, 300f));
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b" });

        Assert.Empty(graph.Nodes["a"]!.Handles);
        Assert.NotNull(graph.PathFor(graph.Edges["e"]!));
    }

    [Fact]
    public void ThePerimeterSideFollowsTheOutwardNormal()
    {
        Assert.Equal(HandleSide.Right, NodeGraph.SideFromNormal(1f, 0.2f));
        Assert.Equal(HandleSide.Left, NodeGraph.SideFromNormal(-1f, 0.9f));
        Assert.Equal(HandleSide.Top, NodeGraph.SideFromNormal(0.3f, -1f));
        Assert.Equal(HandleSide.Bottom, NodeGraph.SideFromNormal(-0.5f, 1f));
    }

    [Fact]
    public void AFixedEndAndAPerimeterEndMix()
    {
        var graph = Graph();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "card",
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 60f,
            }
        );
        graph.Nodes.Add(Shape("b", GraphShape.Ellipse, 300f, 0f));
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "card",
                TargetId = "b",
                Routing = GraphEdgeRouting.Straight,
            }
        );

        var path = graph.PathFor(graph.Edges["e"]!)!;
        // The card's default "out" handle is on its right side at mid-height.
        Assert.Equal(new GraphPoint(100f, 30f), path.Segments[0].To);
        Assert.Equal(300f, path.Segments[1].To.X, 1);
    }

    [Fact]
    public void ReconnectGrabsThePerimeterEndpoint()
    {
        var graph = Graph();
        graph.Nodes.Add(Shape("a", GraphShape.Ellipse, 0f, 0f));
        graph.Nodes.Add(Shape("b", GraphShape.Rectangle, 300f, 0f));
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(edge);
        graph.SelectEdge(edge);

        var hit = graph.ReconnectTargetAt(300f, 30f);

        Assert.NotNull(hit);
        Assert.True(hit.Value.AtEnd);
    }

    [Fact]
    public void APerimeterNodeExposesFourGrips()
    {
        var graph = Graph();
        var node = Shape("a", GraphShape.Ellipse, 0f, 0f);
        graph.Nodes.Add(node);

        var grips = graph.PerimeterGrips(node);

        Assert.Equal(4, grips.Count);
        Assert.All(grips, g => Assert.Equal(HandleKind.Source, g.Kind));
        // East grip sits on the ellipse's right extreme.
        var east = grips.Single(g => g.Id == "e");
        Assert.Equal(100f, graph.HandlePosition(node, east).X, 1);
        Assert.Equal(30f, graph.HandlePosition(node, east).Y, 1);
    }

    [Fact]
    public void AGripStartsAConnectionThatSnapsOntoAnotherPerimeterNode()
    {
        var graph = Graph();
        graph.Nodes.Add(Shape("a", GraphShape.Rectangle, 0f, 0f));
        graph.Nodes.Add(Shape("b", GraphShape.Rectangle, 300f, 0f));
        var east = graph.PerimeterGrips(graph.Nodes["a"]!).Single(g => g.Id == "e");

        graph.BeginConnectionForTests(graph.Nodes["a"]!, east, 100, 30);
        graph.OnMouseMoveForTests(340, 30);
        Assert.NotNull(graph.ConnectionSnapTargetForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 340, 30);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("b", edge.TargetId);
        Assert.Null(edge.SourceHandleId);
        Assert.Null(edge.TargetHandleId);
    }

    [Fact]
    public void GripsPaintOnlyWhileHoveredOrSelected()
    {
        var graph = Graph();
        var node = Shape("a", GraphShape.Rectangle, 100f, 100f);
        graph.Nodes.Add(node);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        int idle = ctx.Rects.Count(r => r.Op == "FillEllipse");

        graph.SelectNode(node);
        ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        int selected = ctx.Rects.Count(r => r.Op == "FillEllipse");

        Assert.Equal(idle + 4, selected);
    }

    [Fact]
    public void ATopResizeGripWinsOverTheNorthConnectionGrip()
    {
        var graph = Graph();
        var node = Shape("a", GraphShape.Rectangle, 100f, 100f);
        node.Resizable = true;
        graph.Nodes.Add(node);
        graph.SelectNode(node);

        // Top-centre of the 100x60 box at (100,100) is (150,100): a resize grip and the north grip.
        graph.OnMouseDownForTests(MouseButton.Left, 150, 100);

        Assert.Equal(NodeGraph.InteractionMode.Resizing, graph.CurrentModeForTests);
        Assert.Equal(2, graph.ActiveGrips(node).Count);
    }

    [Fact]
    public void AReverseDragFromATargetHandleLandsOnAPerimeterNode()
    {
        var graph = Graph();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "card",
                X = 300f,
                Y = 0f,
                Width = 100f,
                Height = 60f,
            }
        );
        graph.Nodes.Add(Shape("p", GraphShape.Ellipse, 0f, 0f));
        var card = graph.Nodes["card"]!;
        var inHandle = card.Handles.Single(h => h.Kind == HandleKind.Target);

        graph.BeginConnectionForTests(card, inHandle, 300, 30);
        graph.OnMouseMoveForTests(50, 30);
        graph.OnMouseUpForTests(MouseButton.Left, 50, 30);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("p", edge.SourceId);
        Assert.Equal("card", edge.TargetId);
        Assert.Null(edge.SourceHandleId);
        Assert.Equal(inHandle.Id, edge.TargetHandleId);
    }

    [Fact]
    public void ReconnectingOntoAPerimeterNodeRecordsNoHandleId()
    {
        var graph = Graph();
        graph.Nodes.Add(Shape("a", GraphShape.Rectangle, 0f, 0f));
        graph.Nodes.Add(Shape("b", GraphShape.Rectangle, 300f, 0f));
        graph.Nodes.Add(Shape("c", GraphShape.Rectangle, 300f, 300f));
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(edge);
        graph.SelectEdge(edge);

        // Grab the target end on b's left side and drop it inside c.
        graph.OnMouseDownForTests(MouseButton.Left, 300, 30);
        graph.OnMouseMoveForTests(340, 330);
        graph.OnMouseUpForTests(MouseButton.Left, 340, 330);

        Assert.Equal("c", edge.TargetId);
        Assert.Null(edge.SourceHandleId);
        Assert.Null(edge.TargetHandleId);
    }

    [Fact]
    public void TheValidationHookSeesTheSameConnectionDuringAndAfterTheDrag()
    {
        var graph = Graph();
        graph.Nodes.Add(Shape("a", GraphShape.Rectangle, 0f, 0f));
        graph.Nodes.Add(Shape("b", GraphShape.Rectangle, 300f, 0f));
        var seen = new List<GraphConnection>();
        graph.IsValidConnection = c =>
        {
            seen.Add(c);
            return true;
        };
        var east = graph.PerimeterGrips(graph.Nodes["a"]!).Single(g => g.Id == "e");

        graph.BeginConnectionForTests(graph.Nodes["a"]!, east, 100, 30);
        graph.OnMouseMoveForTests(340, 30);
        graph.OnMouseUpForTests(MouseButton.Left, 340, 30);

        Assert.True(seen.Count >= 2);
        Assert.All(seen, c => Assert.Null(c.SourceHandleId));
        Assert.All(seen, c => Assert.Null(c.TargetHandleId));
    }

    [Fact]
    public void ReplacingANodeDropsItsGripCache()
    {
        var graph = Graph();
        var first = Shape("a", GraphShape.Rectangle, 0f, 0f);
        graph.Nodes.Add(first);
        var before = graph.PerimeterGrips(first)[0];

        var second = Shape("a", GraphShape.Ellipse, 0f, 0f);
        graph.Nodes[0] = second;

        Assert.NotSame(before, graph.PerimeterGrips(second)[0]);
        Assert.Same(second, graph.PerimeterGrips(second)[0].Owner);
    }
}
