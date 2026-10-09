namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphEdgeModelTests
{
    public NodeGraphEdgeModelTests() => ThemeManager.Initialize();

    private static NodeGraph ThreeNodes()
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
                X = 200f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "c",
                X = 400f,
                Y = 0f,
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
                Routing = GraphEdgeRouting.Straight,
            }
        );
        return graph;
    }

    [Fact]
    public void Edge_GetsAUniqueIdAndBezierRoutingByDefault()
    {
        var edge = new GraphEdge { SourceId = "a", TargetId = "b" };

        Assert.False(string.IsNullOrWhiteSpace(edge.Id));
        Assert.Equal(GraphEdgeRouting.Bezier, edge.Routing);
        Assert.Equal(2f, edge.StrokeWidth, 4);
        Assert.True(edge.Deletable);
        Assert.False(edge.Selected);
        Assert.False(edge.Animated);
        Assert.Null(edge.Stroke);
        Assert.Null(edge.SourceHandleId);
        Assert.Null(edge.TargetHandleId);
    }

    [Fact]
    public void Edge_CarriesExplicitEndpointsAndHandles()
    {
        var edge = new GraphEdge
        {
            Id = "e1",
            SourceId = "a",
            SourceHandleId = "out",
            TargetId = "b",
            TargetHandleId = "in",
            Routing = GraphEdgeRouting.SmoothStep,
        };

        Assert.Equal("e1", edge.Id);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("out", edge.SourceHandleId);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("in", edge.TargetHandleId);
        Assert.Equal(GraphEdgeRouting.SmoothStep, edge.Routing);
    }

    [Fact]
    public void Connection_IsAValueTypeWithStructuralEquality()
    {
        var one = new GraphConnection("a", "out", "b", "in");
        var two = new GraphConnection("a", "out", "b", "in");

        Assert.Equal(one, two);
        Assert.NotEqual(one, new GraphConnection("a", "out", "c", "in"));
    }

    [Fact]
    public void RepointingAnEdgeEvictsItsCachedGeometry()
    {
        var graph = ThreeNodes(); // a, b, c with edge "e" a->b
        var edge = graph.Edges["e"]!;
        var before = graph.PathFor(edge)!.Segments[^1].To;

        edge.TargetId = "c";

        Assert.NotEqual(before, graph.PathFor(edge)!.Segments[^1].To);
    }

    /// <summary>
    /// Compile-time guarantee only: this documents that `required` still forces both endpoints at
    /// construction now that the setters are mutable. It cannot fail at runtime — dropping
    /// `required` would fail the BUILD, not this assertion — so it carries no runtime discriminating
    /// power on its own.
    /// </summary>
    [Fact]
    public void EndpointsAreStillRequiredAtConstruction()
    {
        var edge = new GraphEdge { SourceId = "a", TargetId = "b" };

        Assert.Equal("a", edge.SourceId);
    }

    [Fact]
    public void RepointingToADanglingId_DoesNotThrowAndKeepsTheEdge()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;

        edge.TargetId = "nope";

        Assert.Same(edge, graph.Edges["e"]);
        Assert.Equal("nope", edge.TargetId);
        Assert.Null(graph.PathFor(edge));
    }

    [Fact]
    public void SettingTheSameId_RaisesNoRedundantInvalidation()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.PathFor(edge);
        int before = graph.EdgeGeometryRebuildCountForTests;

        edge.TargetId = "b"; // TargetId is already "b" — the equality guard must short-circuit.

        graph.PathFor(edge);
        Assert.Equal(before, graph.EdgeGeometryRebuildCountForTests);
    }

    /// <summary>
    /// Discriminates a stale-cache bug from a correct repoint: point (250, 25) sits past node b's
    /// right edge (x=200), so it is off the ORIGINAL a-&gt;b straight path but squarely on the
    /// repointed a-&gt;c path (c spans x=400-500 at the same y). If <see cref="NodeGraph.OnEdgeChanged"/>
    /// failed to evict the cached path, hit-testing would keep reporting the old, shorter geometry
    /// and this point would never select the edge.
    /// </summary>
    [Fact]
    public void RepointedEdge_HitTestsAndRendersAtItsNewGeometryNotTheOld()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.PathFor(edge);

        graph.OnMouseDownForTests(MouseButton.Left, 250, 25);
        graph.OnMouseUp(MouseButton.Left, 250, 25);
        Assert.Empty(graph.SelectedEdges);

        edge.TargetId = "c";

        graph.OnMouseDownForTests(MouseButton.Left, 250, 25);
        graph.OnMouseUp(MouseButton.Left, 250, 25);
        Assert.Single(graph.SelectedEdges);
        Assert.Equal("e", graph.SelectedEdges[0].Id);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        Assert.True(graph.EdgePaintCountForTests > 0);
    }

    [Fact]
    public void SettingAnEmptyOrNullId_Throws()
    {
        var edge = new GraphEdge { SourceId = "a", TargetId = "b" };

        Assert.Throws<ArgumentException>(() => edge.SourceId = "");
        Assert.Throws<ArgumentException>(() => edge.TargetId = "");
    }

    /// <summary>
    /// Nothing repaints on its own in a retained tree. These three were the only visual edge
    /// properties that never told the graph, so a consumer restyling an edge — a validation pass
    /// marking it red, say — saw nothing until an unrelated interaction happened to invalidate.
    /// </summary>
    [Theory]
    [InlineData("stroke")]
    [InlineData("width")]
    [InlineData("chip")]
    public void ChangingAPaintOnlyEdgeProperty_NotifiesTheGraph(string property)
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        int before = graph.RestyleCountForTests;

        switch (property)
        {
            case "stroke":
                edge.Stroke = new Color(255, 0, 0);
                break;
            case "width":
                edge.StrokeWidth = 6f;
                break;
            default:
                edge.LabelBackground = false;
                break;
        }

        Assert.Equal(before + 1, graph.RestyleCountForTests);
    }

    [Fact]
    public void RestylingAnEdgeKeepsItsCachedGeometry()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.PathFor(edge);
        int before = graph.EdgeGeometryRebuildCountForTests;

        edge.Stroke = new Color(255, 0, 0);
        graph.PathFor(edge);

        Assert.Equal(before, graph.EdgeGeometryRebuildCountForTests);
    }

    [Fact]
    public void SettingTheSameStroke_NotifiesNothing()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        edge.Stroke = new Color(255, 0, 0);
        int before = graph.RestyleCountForTests;

        edge.Stroke = new Color(255, 0, 0);

        Assert.Equal(before, graph.RestyleCountForTests);
    }

    /// <summary>Stroke width also sets the pick tolerance, so a non-positive one would paint an
    /// invisible edge that nothing could select.</summary>
    [Fact]
    public void SettingANonPositiveStrokeWidth_Throws()
    {
        var edge = new GraphEdge { SourceId = "a", TargetId = "b" };

        Assert.Throws<ArgumentOutOfRangeException>(() => edge.StrokeWidth = 0f);
        Assert.Throws<ArgumentOutOfRangeException>(() => edge.StrokeWidth = -1f);
    }

    /// <summary>Null means "the node's first handle of this kind"; empty matches nothing at all,
    /// so the edge vanishes from render and hit-test — the failure the endpoint id guards prevent.</summary>
    [Fact]
    public void SettingAnEmptyHandleId_Throws()
    {
        var edge = new GraphEdge { SourceId = "a", TargetId = "b" };

        Assert.Throws<ArgumentException>(() => edge.SourceHandleId = "");
        Assert.Throws<ArgumentException>(() => edge.TargetHandleId = "");

        edge.SourceHandleId = null;
        Assert.Null(edge.SourceHandleId);
    }
}
