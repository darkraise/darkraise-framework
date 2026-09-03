namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Attachment used to be a property of the node, so two edges on one card could not anchor
/// differently. The override lets one edge meet the outline while its neighbour keeps its port.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphEdgeAttachmentTests
{
    public NodeGraphEdgeAttachmentTests() => ThemeManager.Initialize();

    private static GraphNode Card(string id, float x, float y, EdgeAttachment attachment) =>
        new()
        {
            Id = id,
            X = x,
            Y = y,
            Width = 100f,
            Height = 50f,
            EdgeAttachment = attachment,
        };

    /// <summary>
    /// "a" at (100,100): centre (150,125), "in" port (100,125), "out" port (200,125).
    /// "b" at (120,400): centre (170,425), "in" port (120,425), "out" port (220,425).
    /// Stacked almost vertically so an outline point and a port are far apart on both cards.
    /// </summary>
    private static NodeGraph StackedPair(
        EdgeAttachment sourceNode = EdgeAttachment.Fixed,
        EdgeAttachment targetNode = EdgeAttachment.Fixed
    )
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(Card("a", 100f, 100f, sourceNode));
        graph.Nodes.Add(Card("b", 120f, 400f, targetNode));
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
    public void BothEndsDefaultToInherit()
    {
        var edge = StackedPair().Edges["e"]!;

        Assert.Equal(EdgeAttachmentOverride.Inherit, edge.SourceAttachment);
        Assert.Equal(EdgeAttachmentOverride.Inherit, edge.TargetAttachment);
    }

    [Fact]
    public void ATargetOverrideOfPerimeterEndsOnTheOutlineOfAFixedNode()
    {
        var graph = StackedPair();
        var edge = graph.Edges["e"]!;
        Assert.Equal(new GraphPoint(120f, 425f), graph.EndpointForTests(edge, atEnd: true)!.Value.Point);

        edge.TargetAttachment = EdgeAttachmentOverride.Perimeter;

        var end = graph.EndpointForTests(edge, atEnd: true)!.Value;
        // The ray from b's centre (170,425) toward a's "out" port (200,125) leaves b through its top
        // side at x = 170 + 50 * 25/300.
        Assert.Equal(400f, end.Point.Y, 2);
        Assert.Equal(172.5f, end.Point.X, 2);
        Assert.Equal(HandleSide.Top, end.Side);
    }

    [Fact]
    public void ASourceOverrideOfFixedEndsAtTheHandleOfAPerimeterNode()
    {
        var graph = StackedPair(sourceNode: EdgeAttachment.Perimeter);
        var edge = graph.Edges["e"]!;

        edge.SourceAttachment = EdgeAttachmentOverride.Fixed;

        var start = graph.EndpointForTests(edge, atEnd: false)!.Value;
        Assert.Equal(new GraphPoint(200f, 125f), start.Point);
        Assert.Equal(HandleSide.Right, start.Side);
    }

    [Fact]
    public void AnInheritedEndFollowsItsNode()
    {
        var graph = StackedPair(sourceNode: EdgeAttachment.Perimeter);
        var edge = graph.Edges["e"]!;

        var start = graph.EndpointForTests(edge, atEnd: false)!.Value;
        var end = graph.EndpointForTests(edge, atEnd: true)!.Value;

        // a is a perimeter node: its end leaves through the bottom side toward b's "in" port
        // (120,425), at x = 150 - 50 * 25/300. b is fixed: its end is the port itself.
        Assert.Equal(150f, start.Point.Y, 2);
        Assert.Equal(147.5f, start.Point.X, 2);
        Assert.Equal(HandleSide.Bottom, start.Side);
        Assert.Equal(new GraphPoint(120f, 425f), end.Point);
    }

    /// <summary>
    /// The centre-connect clause makes every Inherit end anchor on the outline; an explicit
    /// override is the consumer saying otherwise for this one edge, so it wins.
    /// </summary>
    [Fact]
    public void AnExplicitFixedOverrideBeatsTheCentreModeClause()
    {
        var graph = StackedPair();
        graph.Options.Interaction.ConnectMode = GraphConnectMode.Center;
        var edge = graph.Edges["e"]!;
        Assert.NotEqual(200f, graph.EndpointForTests(edge, atEnd: false)!.Value.Point.X);

        edge.SourceAttachment = EdgeAttachmentOverride.Fixed;

        Assert.Equal(new GraphPoint(200f, 125f), graph.EndpointForTests(edge, atEnd: false)!.Value.Point);
    }

    [Fact]
    public void ChangingAnOverrideRebuildsTheEdgePath()
    {
        var graph = StackedPair();
        var edge = graph.Edges["e"]!;
        graph.PathFor(edge);
        int before = graph.EdgeGeometryRebuildCountForTests;

        edge.TargetAttachment = EdgeAttachmentOverride.Perimeter;
        graph.PathFor(edge);

        Assert.True(graph.EdgeGeometryRebuildCountForTests > before);
    }

    [Fact]
    public void SettingTheSameOverrideRebuildsNothing()
    {
        var graph = StackedPair();
        var edge = graph.Edges["e"]!;
        graph.PathFor(edge);
        int before = graph.EdgeGeometryRebuildCountForTests;

        edge.TargetAttachment = EdgeAttachmentOverride.Inherit;
        graph.PathFor(edge);

        Assert.Equal(before, graph.EdgeGeometryRebuildCountForTests);
    }
}
