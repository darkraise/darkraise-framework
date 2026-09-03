namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCenterConnectTests
{
    public NodeGraphCenterConnectTests() => ThemeManager.Initialize();

    /// <summary>Two 100x50 cards, "a" at (100,100) and "b" at (400,100), under the centre-disc mode.</summary>
    internal static NodeGraph TwoCards(GraphConnectMode mode = GraphConnectMode.Center)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(2, 2);
        graph.Options.Interaction.ConnectMode = mode;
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
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 400f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        return graph;
    }

    /// <summary>The host of a node, so a press can be routed the way the input router routes it.</summary>
    internal static GraphNodeHost HostOf(NodeGraph graph, string id) => graph.HostFor(graph.Nodes[id]!)!;

    /// <summary>Press a graph-space point on a node, converting to the host-local coordinates the router uses.</summary>
    internal static void PressAt(NodeGraph graph, string id, float graphX, float graphY, bool control = false)
    {
        var host = HostOf(graph, id);
        graph.OnHostPressedForTests(host, MouseButton.Left, (int)graphX - host.X, (int)graphY - host.Y, control);
    }

    [Fact]
    public void ACentrePressSelectsImmediatelyAndArmsRatherThanConnecting()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 150f, 125f);

        Assert.True(graph.Nodes["a"]!.Selected);
        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }

    [Fact]
    public void AClickInTheCentreConnectsNothing()
    {
        var graph = TwoCards();
        int edgesBefore = graph.Edges.Count;

        PressAt(graph, "a", 150f, 125f);
        graph.OnMouseUp(MouseButton.Left, 150, 125);

        Assert.Equal(edgesBefore, graph.Edges.Count);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }

    [Fact]
    public void LeavingTheToleranceRectanglePromotesTheArmToAConnection()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 150f, 125f);
        graph.OnMouseMove(260, 125);

        Assert.True(graph.IsConnectingForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void APressOffTheDiscStillDragsTheNode()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 108f, 105f);
        graph.OnMouseMove(160, 160);

        Assert.False(graph.IsConnectingForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.NotEqual(100f, graph.Nodes["a"]!.X);
    }

    [Fact]
    public void APressWhereTheOutPortSitsDragsTheNodeInsteadOfConnecting()
    {
        // GraphNodeHost paints no ports on a Centre-mode node, so the strip HandleAt used to still
        // recognise around the "out" port at (200,125) must no longer be a press target either.
        var graph = TwoCards();

        PressAt(graph, "a", 198f, 125f);
        graph.OnMouseMove(260, 170);

        Assert.False(graph.IsConnectingForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.NotEqual(100f, graph.Nodes["a"]!.X);
    }

    [Fact]
    public void APressWhereTheInPortSitsAlsoDragsTheNodeInsteadOfConnecting()
    {
        // Same as the "out" port above, but on the "in" side — the old bug started an incoming
        // connection from here instead of dragging the node.
        var graph = TwoCards();

        PressAt(graph, "a", 102f, 125f);
        graph.OnMouseMove(40, 170);

        Assert.False(graph.IsConnectingForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.NotEqual(100f, graph.Nodes["a"]!.X);
    }

    [Fact]
    public void CtrlClickInTheCentreStillTogglesMembership()
    {
        var graph = TwoCards();
        graph.SelectNode(graph.Nodes["a"]!);

        PressAt(graph, "a", 150f, 125f, control: true);

        Assert.False(graph.Nodes["a"]!.Selected);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void ARemovedNodeCancelsTheArmRatherThanConnectingFromNothing()
    {
        var graph = TwoCards();
        PressAt(graph, "a", 150f, 125f);

        graph.Nodes.Remove(graph.Nodes["a"]!);
        graph.OnMouseMove(260, 125);

        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }

    [Fact]
    public void EscapeCancelsAnArmedConnection()
    {
        var graph = TwoCards();
        PressAt(graph, "a", 150f, 125f);

        // The path a user actually takes: the real key handler, not the CancelActiveGesture seam.
        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);

        PressAt(graph, "a", 150f, 125f);

        graph.CancelActiveGestureForTests();

        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }

    private static GraphEdge? ConnectCentreToCentre(NodeGraph graph)
    {
        PressAt(graph, "a", 150f, 125f);
        graph.OnMouseMove(450, 125);
        graph.OnMouseUp(MouseButton.Left, 450, 125);
        return graph.Edges.Count == 0 ? null : graph.Edges[graph.Edges.Count - 1];
    }

    [Fact]
    public void ACentreDragBetweenTwoFixedNodesCommitsAnEdgeWithRealHandlesAtBothEnds()
    {
        var graph = TwoCards();

        var edge = ConnectCentreToCentre(graph);

        Assert.NotNull(edge);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("b", edge.TargetId);
        Assert.NotNull(edge.SourceHandleId);
        Assert.NotNull(edge.TargetHandleId);
        Assert.DoesNotContain("perimeter", edge.SourceHandleId);
        Assert.DoesNotContain("perimeter", edge.TargetHandleId);
    }

    [Fact]
    public void ThatEdgeHasALiveGeometryAtBothEndsRatherThanRenderingAsNothing()
    {
        var graph = TwoCards();
        var edge = ConnectCentreToCentre(graph);

        Assert.NotNull(edge);
        Assert.NotNull(graph.EndpointForTests(edge, atEnd: false));
        Assert.NotNull(graph.EndpointForTests(edge, atEnd: true));
    }

    [Fact]
    public void APerimeterNodeStillRecordsNoHandleAtAll()
    {
        var graph = TwoCards();
        graph.Nodes["b"]!.EdgeAttachment = EdgeAttachment.Perimeter;

        var edge = ConnectCentreToCentre(graph);

        Assert.NotNull(edge);
        Assert.Null(edge.TargetHandleId);
    }

    [Fact]
    public void ADropOnTheBodyOfAFixedNodeIsATargetUnderCentreMode()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 150f, 125f);
        graph.OnMouseMove(450, 125);

        Assert.Equal("b", graph.ConnectionSnapTargetForTests?.Node.Id);
    }

    /// <summary>
    /// Ports mode used to take a drop only within reach of a port. A body drop now resolves to the
    /// port facing the pinned end, so the contrast with Center mode is WHICH handle the drop names,
    /// not whether the body is a target.
    /// </summary>
    [Fact]
    public void ADropOnTheBodyUnderPortsModeSnapsToThePortFacingTheSource()
    {
        var graph = TwoCards(GraphConnectMode.Ports);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);

        // The middle of "b", 50 units from either of its ports — past the snap radius.
        graph.OnMouseMove(450, 125);

        var snap = graph.ConnectionSnapTargetForTests;
        Assert.NotNull(snap);
        Assert.Equal("b", snap.Value.Node.Id);
        Assert.Equal("in", snap.Value.Handle.Id);
    }

    [Fact]
    public void AFixedNodeWithNoMatchingHandleCommitsNothingRatherThanADeadEdge()
    {
        var graph = TwoCards();
        // The centre grip is synthetic and unconditional — CenterGripAt hands it out without ever
        // checking the node's real handles — so pressing "a" still arms a drag even though "a" has
        // no Source handle left to resolve that grip to at commit.
        var source = graph.Nodes["a"]!;
        foreach (var handle in source.Handles.Where(h => h.Kind == HandleKind.Source).ToList())
            source.Handles.Remove(handle);

        var edge = ConnectCentreToCentre(graph);

        Assert.Null(edge);
    }

    [Fact]
    public void TheValidationHookSeesTheSameHandleDuringTheDragAsAtCommit()
    {
        var graph = TwoCards();
        var seen = new List<GraphConnection>();
        graph.Options.Interaction.IsValidConnection = connection =>
        {
            seen.Add(connection);
            return true;
        };

        var edge = ConnectCentreToCentre(graph);

        Assert.NotNull(edge);
        Assert.NotEmpty(seen);
        Assert.DoesNotContain(seen, c => c.SourceHandleId == "perimeter-out");
        Assert.Equal(edge.SourceHandleId, seen[^1].SourceHandleId);
    }
}
