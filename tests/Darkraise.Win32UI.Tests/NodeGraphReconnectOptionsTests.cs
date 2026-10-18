namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>The opt-in reconnect switches the quest canvas uses: ten-unit perimeter dots that take a re-pointed end
/// without ever starting a connection, self-edges by reconnect, a drop reach, and grips set back along the path.</summary>
[Collection("ThemeManager")]
public class NodeGraphReconnectOptionsTests
{
    public NodeGraphReconnectOptionsTests() => ThemeManager.Initialize();

    /// <summary>Ten-unit perimeter dots at y 0..10, as the quest canvas draws locations: a at x 0, b at <paramref name="bX"/>,
    /// c at 400, d at 440; edge e runs a to b, straight, selected.</summary>
    private static NodeGraph Dots(bool acceptsReconnect = true, float bX = 200f)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        foreach (var (id, x) in new[] { ("a", 0f), ("b", bX), ("c", 400f), ("d", 440f) })
            graph.Nodes.Add(Dot(id, x, acceptsReconnect));
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(edge);
        graph.SelectEdge(edge);
        return graph;
    }

    private static GraphNode Dot(string id, float x, bool acceptsReconnect) =>
        new()
        {
            Id = id,
            Type = "shape",
            Shape = GraphShape.Ellipse,
            X = x,
            Y = 0f,
            Width = 10f,
            Height = 10f,
            EdgeAttachment = EdgeAttachment.Perimeter,
            Connectable = false,
            AcceptsReconnect = acceptsReconnect,
        };

    private static GraphEdge Edge(NodeGraph graph) => graph.Edges["e"]!;

    /// <summary>Grabs e's target end where it meets b's outline (200, 5) and releases at a point.</summary>
    private static void DragTargetEndTo(NodeGraph graph, int x, int y)
    {
        graph.OnMouseDownForTests(MouseButton.Left, 200, 5);
        graph.OnMouseMove(x, y);
        graph.OnMouseUp(MouseButton.Left, x, y);
    }

    [Fact]
    public void AnOptedInDotThatIsNotConnectableTakesTheDrop()
    {
        var graph = Dots();
        GraphEdgeReconnectEventArgs? reconnecting = null;
        bool reconnected = false;
        graph.EdgeReconnecting += (_, e) => reconnecting = e;
        graph.EdgeReconnected += (_, _) => reconnected = true;

        DragTargetEndTo(graph, 405, 5);

        Assert.NotNull(reconnecting);
        Assert.Equal("c", reconnecting!.To.TargetId);
        Assert.True(reconnected);
        Assert.Equal("a", Edge(graph).SourceId);
        Assert.Equal("c", Edge(graph).TargetId);
    }

    [Fact]
    public void WithoutTheOptInANonConnectableDotRefusesTheDrop()
    {
        var graph = Dots(acceptsReconnect: false);
        bool raised = false;
        graph.EdgeReconnecting += (_, _) => raised = true;

        DragTargetEndTo(graph, 405, 5);

        Assert.False(raised);
        Assert.Equal("b", Edge(graph).TargetId);
    }

    [Fact]
    public void AnOptedInDotStartsNoConnection()
    {
        var graph = Dots();
        graph.ClearSelection();

        graph.OnMouseDownForTests(MouseButton.Left, 410, 5);
        graph.OnMouseMove(500, 100);

        Assert.False(graph.IsConnectingForTests);
        graph.OnMouseUp(MouseButton.Left, 500, 100);
        Assert.Single(graph.Edges);
    }

    [Fact]
    public void AnOptedInDotPaintsNoConnectGrip()
    {
        var graph = Dots();
        graph.UpdateHover(405, 5);

        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(0, NodeGraphCenterConnectTests.HostOf(graph, "c").HandlePaintCountForTests);
    }

    [Fact]
    public void ASelfReconnectNeedsTheOption()
    {
        var graph = Dots();
        DragTargetEndTo(graph, 5, 5);
        Assert.Equal("b", Edge(graph).TargetId);

        graph.Options.Interaction.AllowSelfReconnect = true;
        graph.SelectEdge(Edge(graph));
        DragTargetEndTo(graph, 5, 5);

        Assert.Equal("a", Edge(graph).SourceId);
        Assert.Equal("a", Edge(graph).TargetId);
    }

    [Fact]
    public void TheDropRadiusReachesPastTheDot()
    {
        var graph = Dots();
        DragTargetEndTo(graph, 415, 5);
        Assert.Equal("b", Edge(graph).TargetId);

        graph.Options.Interaction.ReconnectDropRadius = 12f;
        graph.SelectEdge(Edge(graph));
        DragTargetEndTo(graph, 418, 5);
        Assert.Equal("b", Edge(graph).TargetId);

        graph.SelectEdge(Edge(graph));
        DragTargetEndTo(graph, 415, 5);
        Assert.Equal("c", Edge(graph).TargetId);
    }

    [Fact]
    public void TheNearerDotWinsWithinTheDropRadius()
    {
        var graph = Dots();
        graph.Options.Interaction.ReconnectDropRadius = 30f;

        DragTargetEndTo(graph, 428, 5);

        Assert.Equal("d", Edge(graph).TargetId);
    }

    /// <summary>f overlaps c and is added last, so it is topmost; both contain the release point, and c's centre is
    /// nearer.</summary>
    [Fact]
    public void WithADropRadiusTheNearestCentreWinsOverTheTopmostContainingDot()
    {
        var graph = Dots();
        graph.Nodes.Add(Dot("f", 403f, acceptsReconnect: true));
        graph.Options.Interaction.ReconnectDropRadius = 12f;

        DragTargetEndTo(graph, 404, 5);

        Assert.Equal("c", Edge(graph).TargetId);
    }

    [Fact]
    public void WithADropRadiusTheReleasePointDecidesTheDrop()
    {
        var graph = Dots();
        graph.Options.Interaction.ReconnectDropRadius = 12f;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 5);
        graph.OnMouseMove(405, 5);
        graph.OnMouseUp(MouseButton.Left, 600, 300);

        Assert.Equal("a", Edge(graph).SourceId);
        Assert.Equal("b", Edge(graph).TargetId);
    }

    [Fact]
    public void TheDropRadiusRejectsANegativeOrNonFiniteValue()
    {
        var options = new NodeGraph().Options.Interaction;
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ReconnectDropRadius = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ReconnectDropRadius = float.NaN);
    }
}
