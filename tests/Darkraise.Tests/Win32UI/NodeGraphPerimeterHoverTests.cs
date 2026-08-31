namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphPerimeterHoverTests
{
    public NodeGraphPerimeterHoverTests() => ThemeManager.Initialize();

    [Fact]
    public void ABandPressArmsAConnectionAndTheInteriorStillDrags()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);

        // On the top edge, well clear of the corner and top-mid resize grips and of both side
        // ports ("in" at 100,125 and "out" at 200,125) — a clean band press.
        NodeGraphCenterConnectTests.PressAt(graph, "a", 130f, 104f);
        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);

        graph.CancelActiveGestureForTests();

        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 125f);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);

        graph.OnMouseMove(210, 175);
        Assert.NotEqual(100f, graph.Nodes["a"]!.X);
    }

    [Fact]
    public void ABandDragBetweenTwoFixedNodesCommitsAnEdgeWithRealHandlesAtBothEnds()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);

        // (150,104): mid-width on the top edge, 21 graph units from node "a"'s centre against a
        // band of [17,25], and over 50 units from both the "in" (100,125) and "out" (200,125)
        // ports — a band point HandleAt cannot mistake for either port.
        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 104f);
        graph.OnMouseMove(450, 125);
        graph.OnMouseUp(MouseButton.Left, 450, 125);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("b", edge.TargetId);
        Assert.NotNull(edge.SourceHandleId);
        Assert.NotNull(edge.TargetHandleId);
        Assert.DoesNotContain("perimeter", edge.SourceHandleId);
        Assert.DoesNotContain("perimeter", edge.TargetHandleId);
    }

    [Fact]
    public void APressOnAPortStillStartsAConnectionUnderPerimeterHover()
    {
        // Unlike Centre, a PerimeterHover node's ports still paint (GraphNodeHost's centreMode
        // gate does not apply to it), so HandleAt must keep resolving them the way it always has —
        // straight into Connecting, not through the click-tolerance affordance arm.
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);

        // The "out" port sits at (200,125).
        NodeGraphCenterConnectTests.PressAt(graph, "a", 200f, 125f);

        Assert.True(graph.IsConnectingForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void ASelectedNodeStaysResizableBecauseGripsAreTestedFirst()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        graph.SelectNode(node);

        // The bottom-right resize grip sits on the outline, which is inside the hover band.
        NodeGraphCenterConnectTests.PressAt(graph, "a", 200f, 150f);

        Assert.Equal(NodeGraph.InteractionMode.Resizing, graph.CurrentModeForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void AWaypointOverANodeCentreStaysGrabbable()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var source = graph.Nodes["a"]!;
        var target = graph.Nodes["b"]!;
        // Waypoint grips are offered only on a polyline router; a Bezier ignores waypoints
        // entirely (see ControlPoints), so this has to be a router that keeps them.
        var edge = new GraphEdge
        {
            SourceId = source.Id,
            TargetId = target.Id,
            Routing = GraphEdgeRouting.Straight,
        };

        // A waypoint parked on the far node's centre, exactly where its disc is.
        edge.Waypoints.Add(new GraphPoint(450f, 125f));
        graph.Edges.Add(edge);
        graph.SelectEdge(edge);

        NodeGraphCenterConnectTests.PressAt(graph, "b", 450f, 125f);

        Assert.Equal(NodeGraph.InteractionMode.DraggingWaypoint, graph.CurrentModeForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void ModeIsPerNodeSoOneSuppressedNodeDoesNotDisarmTheRest()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var small = graph.Nodes["b"]!;
        small.Width = 16f;
        small.Height = 16f;

        Assert.Equal(GraphConnectMode.Center, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));
        Assert.Equal(GraphConnectMode.Ports, graph.EffectiveConnectModeForTests(small));
    }

    [Fact]
    public void SwitchingModeAtRuntimeChangesWhatAPressDoesWithoutRebuildingTheGraph()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);

        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 125f);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        graph.CancelActiveGestureForTests();

        graph.Options.Interaction.ConnectMode = GraphConnectMode.Center;

        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 125f);
        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void EachPresetPinsTheConnectModeItsTableDocuments()
    {
        Assert.Equal(GraphConnectMode.Ports, GraphOptions.N8n().Interaction.ConnectMode);
        Assert.Equal(GraphConnectMode.PerimeterHover, GraphOptions.DrawIo().Interaction.ConnectMode);
        Assert.Equal(GraphConnectMode.PerimeterHover, GraphOptions.Uml().Interaction.ConnectMode);
        Assert.Equal(GraphConnectMode.Center, GraphOptions.RScript().Interaction.ConnectMode);
    }

    [Fact]
    public void AssigningTheDrawIoPresetSwitchesALiveGraphToTheHoverBand()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);

        graph.Options = GraphOptions.DrawIo();

        Assert.Equal(GraphConnectMode.PerimeterHover, graph.Options.Interaction.ConnectMode);
        Assert.Equal(GraphConnectMode.PerimeterHover, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));
    }
}
