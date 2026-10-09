namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCursorTests
{
    public NodeGraphCursorTests() => ThemeManager.Initialize();

    // ── Fixtures ──

    /// <summary>
    /// a (0,0) 100x50 and b (300,200) 100x50 with a straight edge "e" from a's out port (100,25) to
    /// b's in port (300,225). Zoom 1, no pan: screen and graph coordinates coincide.
    /// </summary>
    private static NodeGraph EdgeGraph()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        return graph;
    }

    private static NodeGraph BlankCanvas(CanvasDragMode mode = CanvasDragMode.Marquee)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(4, 4);
        graph.Options.Interaction.CanvasDragMode = mode;
        return graph;
    }

    /// <summary>One node "a" at (100,100) 100x50, selected and resizable, so its six grips are live.</summary>
    private static NodeGraph ResizableNode()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(4, 4);
        var node = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Width = 100f,
            Height = 50f,
            Resizable = true,
        };
        graph.Nodes.Add(node);
        graph.SelectNode(node);
        return graph;
    }

    private static GraphNodeHost HostOf(NodeGraph graph, string id) => graph.HostFor(graph.Nodes[id]!)!;

    private static GraphPoint Port(NodeGraph graph, string id, HandleKind kind)
    {
        var node = graph.Nodes[id]!;
        return graph.HandlePosition(node, node.Handles.First(h => h.Kind == kind));
    }

    private static void Hover(NodeGraph graph, GraphPoint p) => graph.UpdateHover((int)MathF.Round(p.X), (int)MathF.Round(p.Y));

    private static byte[] SolidBgra(int w, int h)
    {
        var buf = new byte[w * h * 4];
        for (int i = 0; i < buf.Length; i += 4)
        {
            buf[i + 2] = 0xFF;
            buf[i + 3] = 0xFF;
        }
        return buf;
    }

    // ── At rest: rows 1-7 and 36 ──

    [Fact]
    public void BlankCanvasReadsIdle()
    {
        var graph = EdgeGraph();

        graph.UpdateHover(600, 500);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Null(graph.CustomCursor);
    }

    [Fact]
    public void ANodeBodyReadsNodeHoverOnTheCanvasAndTheHost()
    {
        var graph = EdgeGraph();
        graph.Options.Cursors.NodeHover = new GraphCursor(CursorType.SizeAll);

        graph.UpdateHover(50, 40);

        Assert.Equal(CursorType.SizeAll, graph.Cursor);
        Assert.Equal(CursorType.SizeAll, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void APortReadsPortOnTheCanvasAndTheHost()
    {
        var graph = EdgeGraph();

        Hover(graph, Port(graph, "a", HandleKind.Target));

        Assert.NotNull(graph.HoveredHandle);
        Assert.Equal(CursorType.Hand, graph.Cursor);
        Assert.Equal(CursorType.Hand, HostOf(graph, "a").Cursor);
    }

    /// <summary>The band is the strip inside the outline; (150,104) is four units under a's top edge and clear of both ports.</summary>
    [Fact]
    public void ThePerimeterBandReadsPort()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);

        graph.UpdateHover(150, 104);

        Assert.Same(graph.Nodes["a"], graph.HoveredConnectNode);
        Assert.Equal(CursorType.Hand, graph.Cursor);
        Assert.Equal(CursorType.Hand, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }

    /// <summary>(150,75) is a quarter of the way along the straight route from (100,25) to (300,225).</summary>
    [Fact]
    public void AnEdgeReadsEdge()
    {
        var graph = EdgeGraph();

        graph.UpdateHover(150, 75);

        Assert.Same(graph.Edges["e"], graph.HoveredEdge);
        Assert.Equal(CursorType.Hand, graph.Cursor);
    }

    [Fact]
    public void AConsumerOverrideOfASlotIsHonoured()
    {
        var graph = EdgeGraph();
        graph.Options.Cursors.Edge = new GraphCursor(CursorType.Cross);

        graph.UpdateHover(150, 75);

        Assert.Equal(CursorType.Cross, graph.Cursor);
    }

    [Fact]
    public void ACustomCursorInASlotReachesTheCanvasAndTheHostAndLeavesWithThePointer()
    {
        var graph = EdgeGraph();
        using var custom = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);
        graph.Options.Cursors.Port = new GraphCursor(CursorType.Hand, custom);

        Hover(graph, Port(graph, "a", HandleKind.Target));

        Assert.Same(custom, graph.CustomCursor);
        Assert.Same(custom, HostOf(graph, "a").CustomCursor);

        graph.UpdateHover(600, 500);

        Assert.Null(graph.CustomCursor);
        Assert.Null(HostOf(graph, "a").CustomCursor);
    }

    /// <summary>A locked graph offers nothing to press but a pan, so at rest it reads Idle even over a port.</summary>
    [Fact]
    public void ALockedGraphReadsIdleOverAPort()
    {
        var graph = EdgeGraph();
        graph.Options.Interaction.Interactive = false;

        Hover(graph, Port(graph, "a", HandleKind.Target));

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
    }

    // ── Leaving and pruning ──

    [Fact]
    public void LeavingTheCanvasRestoresIdleOnTheCanvasAndTheHost()
    {
        var graph = EdgeGraph();
        Hover(graph, Port(graph, "a", HandleKind.Target));

        graph.OnMouseLeave();

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void RemovingTheHoveredNodeRestoresIdle()
    {
        var graph = EdgeGraph();
        Hover(graph, Port(graph, "a", HandleKind.Target));
        Assert.Equal(CursorType.Hand, graph.Cursor);

        graph.Nodes.Remove(graph.Nodes["a"]!);

        Assert.Null(graph.HoveredHandle);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    /// <summary>
    /// The cursor is applied on every move, not only on a hover change: a move from a's port to a's
    /// body changes no hover object of interest to HoverChanged's subscribers when the handle is
    /// the only difference, yet the cursor must still flip.
    /// </summary>
    [Fact]
    public void MovingWithinTheSameNodeStillUpdatesTheCursor()
    {
        var graph = EdgeGraph();
        int hoverChanges = 0;
        graph.HoverChanged += (_, _) => hoverChanges++;

        Hover(graph, Port(graph, "a", HandleKind.Target));
        int afterPort = hoverChanges;
        graph.UpdateHover(50, 40);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
        Assert.Equal(afterPort + 1, hoverChanges);
    }

    // ── Press-only grips at rest: rows 8-15 ──

    /// <summary>The endpoint of a selected edge sits on b's in port; the reconnect grip must win over the port.</summary>
    [Fact]
    public void AReconnectGripOnASelectedEdgeReadsReconnect()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);

        Hover(graph, Port(graph, "b", HandleKind.Target));

        Assert.Equal(CursorType.SizeAll, graph.Cursor);
        Assert.Equal(CursorType.SizeAll, HostOf(graph, "b").Cursor);
    }

    [Fact]
    public void AnUnselectedEdgesEndpointStillReadsPort()
    {
        var graph = EdgeGraph();

        Hover(graph, Port(graph, "b", HandleKind.Target));

        Assert.Equal(CursorType.Hand, graph.Cursor);
    }

    [Fact]
    public void AFilledWaypointGripReadsWaypoint()
    {
        var graph = EdgeGraph();
        var edge = graph.Edges["e"]!;
        edge.Waypoints.Add(new GraphPoint(200f, 60f));
        graph.SelectEdge(edge);

        graph.UpdateHover(200, 60);

        Assert.Equal(CursorType.SizeAll, graph.Cursor);
    }

    /// <summary>(200,125) is the midpoint of the straight route; the hollow grip beats the edge stroke under it.</summary>
    [Fact]
    public void AMidpointGripReadsWaypointInsert()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);

        graph.UpdateHover(200, 125);

        Assert.Equal(CursorType.Cross, graph.Cursor);
    }

    [Theory]
    [InlineData(GraphResizeHandle.Top, CursorType.SizeNS)]
    [InlineData(GraphResizeHandle.Bottom, CursorType.SizeNS)]
    [InlineData(GraphResizeHandle.TopLeft, CursorType.SizeNWSE)]
    [InlineData(GraphResizeHandle.BottomRight, CursorType.SizeNWSE)]
    [InlineData(GraphResizeHandle.TopRight, CursorType.SizeNESW)]
    [InlineData(GraphResizeHandle.BottomLeft, CursorType.SizeNESW)]
    public void AResizeGripReadsItsDirection(GraphResizeHandle handle, CursorType expected)
    {
        var graph = ResizableNode();

        Hover(graph, NodeGraph.ResizeHandlePosition(graph.Nodes["a"]!, handle));

        Assert.Equal(expected, graph.Cursor);
        Assert.Equal(expected, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void AnUnselectedNodesCornerReadsNodeHover()
    {
        var graph = ResizableNode();
        graph.ClearSelection();

        graph.UpdateHover(100, 100);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Theory]
    [InlineData(102, 200)] // left border band
    [InlineData(250, 104)] // caption band along the top
    public void AnAnnotationBorderOrCaptionBandReadsAnnotation(int x, int y)
    {
        var (graph, _) = NodeGraphAnnotationGestureTests.Selected();

        graph.UpdateHover(x, y);

        Assert.Equal(CursorType.SizeAll, graph.Cursor);
    }

    [Theory]
    [InlineData(GraphAnnotationHandle.TopLeft, CursorType.SizeNWSE)]
    [InlineData(GraphAnnotationHandle.BottomRight, CursorType.SizeNWSE)]
    [InlineData(GraphAnnotationHandle.TopRight, CursorType.SizeNESW)]
    [InlineData(GraphAnnotationHandle.BottomLeft, CursorType.SizeNESW)]
    public void AnAnnotationCornerReadsItsDirection(GraphAnnotationHandle handle, CursorType expected)
    {
        var (graph, annotation) = NodeGraphAnnotationGestureTests.Selected();

        Hover(graph, NodeGraph.AnnotationHandlePosition(annotation, handle));

        Assert.Equal(expected, graph.Cursor);
    }

    [Fact]
    public void ALockedGraphReadsIdleOverAResizeGrip()
    {
        var graph = ResizableNode();
        graph.Options.Interaction.Interactive = false;

        Hover(graph, NodeGraph.ResizeHandlePosition(graph.Nodes["a"]!, GraphResizeHandle.Top));

        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    // ── The minimap owns its cursor: row 17 ──

    [Fact]
    public void TheMinimapCarriesTheMinimapSlot()
    {
        var graph = BlankCanvas();
        graph.Options.Chrome.ShowMinimap = true;

        Assert.Equal(CursorType.Hand, graph.MinimapForTests!.Cursor);
    }

    [Fact]
    public void WritingTheMinimapSlotReachesALiveMinimap()
    {
        var graph = BlankCanvas();
        graph.Options.Chrome.ShowMinimap = true;
        using var custom = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);

        graph.Options.Cursors.Minimap = new GraphCursor(CursorType.SizeAll, custom);

        Assert.Equal(CursorType.SizeAll, graph.MinimapForTests!.Cursor);
        Assert.Same(custom, graph.MinimapForTests!.CustomCursor);
    }

    [Fact]
    public void ReplacingOptionsCarriesTheMinimapSlotOntoAnExistingMinimap()
    {
        var graph = BlankCanvas();
        graph.Options.Chrome.ShowMinimap = true;
        var minimap = graph.MinimapForTests!;

        graph.Options = new GraphOptions
        {
            Chrome = { ShowMinimap = true },
            Cursors = { Minimap = new GraphCursor(CursorType.Cross) },
        };

        Assert.Same(minimap, graph.MinimapForTests);
        Assert.Equal(CursorType.Cross, minimap.Cursor);
    }

    // ── Node drag, pan, marquee: rows 18-22 and 36 ──

    [Fact]
    public void APendingPressLeavesTheHoverCursorAlone()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        graph.UpdateHover(108, 105);

        NodeGraphCenterConnectTests.PressAt(graph, "a", 108f, 105f);

        Assert.Equal(NodeGraph.InteractionMode.PressPending, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void PromotingAPressToADragAppliesNodeDragToTheCanvasAndTheHost()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        graph.UpdateHover(108, 105);
        NodeGraphCenterConnectTests.PressAt(graph, "a", 108f, 105f);

        graph.OnMouseMove(128, 125);

        Assert.Equal(NodeGraph.InteractionMode.DraggingNodes, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);
        Assert.Equal(CursorType.SizeAll, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void ReleasingADragRestoresTheHoverCursor()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        graph.UpdateHover(108, 105);
        NodeGraphCenterConnectTests.PressAt(graph, "a", 108f, 105f);
        graph.OnMouseMove(128, 125);

        graph.OnMouseUp(MouseButton.Left, 128, 125);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void EscapeDuringADragRestoresTheHoverCursor()
    {
        var graph = EdgeGraph();
        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 50, 40);
        graph.OnMouseMove(70, 60);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void ACustomNodeDragCursorReachesTheCanvasAndLeavesOnRelease()
    {
        var graph = EdgeGraph();
        using var custom = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);
        graph.Options.Cursors.NodeDrag = new GraphCursor(CursorType.SizeAll, custom);

        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 50, 40);
        Assert.Same(custom, graph.CustomCursor);
        Assert.Same(custom, HostOf(graph, "a").CustomCursor);

        graph.OnMouseUp(MouseButton.Left, 50, 40);
        Assert.Null(graph.CustomCursor);
        Assert.Null(HostOf(graph, "a").CustomCursor);
    }

    [Theory]
    [InlineData(MouseButton.Left)]
    [InlineData(MouseButton.Middle)]
    [InlineData(MouseButton.Right)]
    public void PanningAppliesPanAndReleaseRestoresIdle(MouseButton button)
    {
        var graph = BlankCanvas(CanvasDragMode.Pan);
        graph.UpdateHover(100, 100);

        graph.OnMouseDownForTests(button, 100, 100);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.OnMouseMove(140, 130);
        graph.OnMouseUp(button, 140, 130);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void ASpacePanFromAHostAppliesPanToTheHost()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        graph.UpdateHover(108, 105);
        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");

        graph.OnHostPressedForTests(host, MouseButton.Left, 8, 5, space: true);

        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, host.Cursor);
    }

    [Fact]
    public void AConsumerPanCursorIsHonoured()
    {
        var graph = BlankCanvas(CanvasDragMode.Pan);
        graph.Options.Cursors.Pan = new GraphCursor(CursorType.Hand);

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);

        Assert.Equal(CursorType.Hand, graph.Cursor);
    }

    [Fact]
    public void ALockedGraphPansWithPanAndRestsWithIdle()
    {
        var graph = EdgeGraph();
        graph.Options.Interaction.Interactive = false;
        Hover(graph, Port(graph, "a", HandleKind.Target));
        Assert.Equal(CursorType.Arrow, graph.Cursor);

        graph.OnMouseDownForTests(MouseButton.Left, 0, 25);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.OnMouseUp(MouseButton.Left, 0, 25);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void AMarqueeAppliesMarqueeAndReleaseRestoresIdle()
    {
        var graph = BlankCanvas();
        graph.UpdateHover(100, 100);

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseMove(200, 180);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseUp(MouseButton.Left, 200, 180);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void EscapeDuringAMarqueeRestoresIdle()
    {
        var graph = BlankCanvas();
        graph.UpdateHover(100, 100);
        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        graph.OnMouseMove(200, 180);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    // ── Connecting and reconnecting: rows 23-27 ──

    /// <summary>
    /// TwoCards(Ports): a's out port is (200,125), b's in port is (400,125). The snap radius is 20,
    /// so (300,125) snaps to nothing.
    /// </summary>
    [Fact]
    public void AConnectionStartsFreeThenFollowsTheSnap()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        var source = graph.Nodes["a"]!;

        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);
        Assert.Equal(CursorType.Cross, graph.Cursor);
        Assert.Equal(CursorType.Cross, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);

        graph.UpdateConnectionForTests(300, 125);
        Assert.Null(graph.ConnectionSnapTargetForTests);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.UpdateConnectionForTests(400, 125);
        Assert.NotNull(graph.ConnectionSnapTargetForTests);
        Assert.True(graph.ConnectionSnapIsValidForTests);
        Assert.Equal(CursorType.Hand, graph.Cursor);
        Assert.Equal(CursorType.Hand, NodeGraphCenterConnectTests.HostOf(graph, "b").Cursor);
    }

    [Fact]
    public void ASnapTheHookRejectsReadsConnectInvalid()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        graph.Options.Interaction.IsValidConnection = _ => false;
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);

        graph.UpdateConnectionForTests(400, 125);

        Assert.NotNull(graph.ConnectionSnapTargetForTests);
        Assert.False(graph.ConnectionSnapIsValidForTests);
        Assert.Equal(CursorType.No, graph.Cursor);
    }

    [Fact]
    public void DroppingAConnectionRestoresTheHoverCursor()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);
        graph.UpdateConnectionForTests(400, 125);

        graph.OnMouseUp(MouseButton.Left, 400, 125);

        // The pointer rests on b's in port after the drop, so the hover resolution says Port.
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Hand, graph.Cursor);
        Assert.Equal(CursorType.Hand, NodeGraphCenterConnectTests.HostOf(graph, "b").Cursor);
    }

    [Fact]
    public void CancellingAConnectionOverNothingRestoresIdle()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);
        graph.UpdateConnectionForTests(300, 300);

        graph.CancelConnectionForTests();

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void AConnectPressPendingKeepsTheHandUntilPromotion()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.UpdateHover(150, 125);
        Assert.Equal(CursorType.Hand, graph.Cursor);

        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 125f);
        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Hand, graph.Cursor);

        graph.OnMouseMove(300, 125);
        Assert.True(graph.IsConnectingForTests);
        Assert.Equal(CursorType.Cross, graph.Cursor);
    }

    /// <summary>
    /// EdgeGraph: edge "e" a->b. Selecting it and pressing b's in port grabs the target end;
    /// dragging to blank canvas and back to the same port runs free then valid.
    /// </summary>
    [Fact]
    public void ReconnectingRunsTheConnectCursorsAndRestoresOnRelease()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);
        var target = Port(graph, "b", HandleKind.Target);
        Hover(graph, target);

        graph.OnMouseDownForTests(MouseButton.Left, (int)target.X, (int)target.Y);
        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseMove(600, 500);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseMove((int)target.X, (int)target.Y);
        Assert.Equal(CursorType.Hand, graph.Cursor);

        graph.OnMouseUp(MouseButton.Left, (int)target.X, (int)target.Y);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);

        // Released on the still-selected edge's endpoint: the reconnect grip is what the pointer rests on.
        Assert.Equal(CursorType.SizeAll, graph.Cursor);
    }

    [Fact]
    public void EscapeDuringAReconnectRestoresTheHoverCursor()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);
        var target = Port(graph, "b", HandleKind.Target);
        graph.OnMouseDownForTests(MouseButton.Left, (int)target.X, (int)target.Y);
        graph.OnMouseMove(600, 500);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    // ── Waypoints and resizing: rows 28-29 ──

    [Fact]
    public void DraggingAMidpointAppliesWaypointNotWaypointInsert()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);
        graph.UpdateHover(200, 125);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseDownForTests(MouseButton.Left, 200, 125);
        Assert.Equal(NodeGraph.InteractionMode.DraggingWaypoint, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.OnMouseMove(200, 60);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        // Released on the waypoint the drag inserted: the filled grip is what the pointer rests on.
        graph.OnMouseUp(MouseButton.Left, 200, 60);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Single(graph.Edges["e"]!.Waypoints);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.UpdateHover(600, 500);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void EscapeDuringAWaypointDragRestoresTheHoverCursor()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);
        graph.OnMouseDownForTests(MouseButton.Left, 200, 125);
        graph.OnMouseMove(200, 60);

        graph.HandleKeyForTests(0x1B, shift: false);

        // The insert is undone and the pointer at (200,60) rests on nothing.
        Assert.Empty(graph.Edges["e"]!.Waypoints);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Theory]
    [InlineData(GraphResizeHandle.Top, CursorType.SizeNS)]
    [InlineData(GraphResizeHandle.TopLeft, CursorType.SizeNWSE)]
    [InlineData(GraphResizeHandle.BottomLeft, CursorType.SizeNESW)]
    public void ResizingAppliesTheGripsDirectionOnTheCanvasAndTheHost(GraphResizeHandle handle, CursorType expected)
    {
        var graph = ResizableNode();
        var node = graph.Nodes["a"]!;
        var grip = NodeGraph.ResizeHandlePosition(node, handle);

        graph.OnMouseDownForTests(MouseButton.Left, (int)grip.X, (int)grip.Y);
        Assert.Equal(NodeGraph.InteractionMode.Resizing, graph.CurrentModeForTests);
        Assert.Equal(expected, graph.Cursor);
        Assert.Equal(expected, HostOf(graph, "a").Cursor);

        graph.OnMouseMove((int)grip.X - 20, (int)grip.Y - 20);
        Assert.Equal(expected, graph.Cursor);
    }

    /// <summary>The grip follows the pointer, so after the release the pointer still rests on it and the hover resolution keeps its cursor.</summary>
    [Fact]
    public void ReleasingAResizeRestoresTheHoverCursorAtTheGrip()
    {
        var graph = ResizableNode();
        var node = graph.Nodes["a"]!;

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100); // TopLeft
        graph.OnMouseMove(80, 80);
        graph.OnMouseUp(MouseButton.Left, 80, 80);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(80f, node.X, 3);
        Assert.Equal(CursorType.SizeNWSE, graph.Cursor);

        graph.UpdateHover(600, 500);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    /// <summary>Escape puts the node back, so the pointer at (150,90) is ten units above the restored top edge and rests on nothing.</summary>
    [Fact]
    public void EscapeDuringAResizeRestoresIdle()
    {
        var graph = ResizableNode();
        graph.OnMouseDownForTests(MouseButton.Left, 150, 100); // Top
        graph.OnMouseMove(150, 90);
        Assert.Equal(CursorType.SizeNS, graph.Cursor);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(100f, graph.Nodes["a"]!.Y, 3);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
    }

    // ── Annotations: rows 30-33 ──

    [Fact]
    public void DraggingASelectedAnnotationAppliesAnnotationDragAndRestoresIdleOnRelease()
    {
        var (graph, _) = NodeGraphAnnotationGestureTests.Selected();
        graph.UpdateHover(250, 200); // interior: not a border, so Idle at rest
        Assert.Equal(CursorType.Arrow, graph.Cursor);

        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        Assert.Equal(NodeGraph.InteractionMode.AnnotationPressPending, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Arrow, graph.Cursor);

        graph.OnMouseMoveForTests(270, 230);
        Assert.Equal(NodeGraph.InteractionMode.DraggingAnnotation, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.OnMouseUpForTests(MouseButton.Left, 270, 230);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void EscapeDuringAnAnnotationDragRestoresTheHoverCursor()
    {
        var (graph, annotation) = NodeGraphAnnotationGestureTests.Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(100f, annotation.X, 3);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Theory]
    [InlineData(GraphAnnotationHandle.TopLeft, CursorType.SizeNWSE)]
    [InlineData(GraphAnnotationHandle.TopRight, CursorType.SizeNESW)]
    public void ResizingAnAnnotationAppliesTheCornersDirection(GraphAnnotationHandle handle, CursorType expected)
    {
        var (graph, annotation) = NodeGraphAnnotationGestureTests.Selected();
        var corner = NodeGraph.AnnotationHandlePosition(annotation, handle);

        graph.OnMouseDownForTests(MouseButton.Left, (int)corner.X, (int)corner.Y);
        Assert.Equal(NodeGraph.InteractionMode.ResizingAnnotation, graph.CurrentModeForTests);
        Assert.Equal(expected, graph.Cursor);

        graph.OnMouseMoveForTests((int)corner.X, (int)corner.Y - 20);
        Assert.Equal(expected, graph.Cursor);
    }

    /// <summary>Escape restores the bounds; the pointer at (90,90) is then fourteen units from the corner and two outside the border band, so it rests on nothing.</summary>
    [Fact]
    public void EscapeDuringAnAnnotationResizeRestoresIdle()
    {
        var (graph, annotation) = NodeGraphAnnotationGestureTests.Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        graph.OnMouseMoveForTests(90, 90);
        Assert.Equal(CursorType.SizeNWSE, graph.Cursor);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), annotation.Bounds);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void ArmingADrawAppliesDrawToTheCanvasAndTheHoveredHost()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.UpdateHover(120, 110); // over node "a"

        graph.BeginDrawAnnotation();

        Assert.Equal(CursorType.Cross, graph.Cursor);
        Assert.Equal(CursorType.Cross, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void WhileArmedEveryHostThePointerReachesReadsDraw()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 300f,
                Width = 80f,
                Height = 40f,
            }
        );
        graph.UpdateHover(500, 400);
        graph.BeginDrawAnnotation();

        graph.UpdateHover(120, 110);
        Assert.Equal(CursorType.Cross, HostOf(graph, "a").Cursor);

        graph.UpdateHover(320, 310);
        Assert.Equal(CursorType.Cross, HostOf(graph, "b").Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void DrawingKeepsDrawAndTheReleaseRestoresIdle()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.UpdateHover(500, 400);
        graph.BeginDrawAnnotation();

        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.DrawingAnnotation, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseMoveForTests(300, 250);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseUpForTests(MouseButton.Left, 300, 250);
        Assert.False(graph.IsDrawAnnotationArmed);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void CancellingAnArmedDrawRestoresTheHoverCursor()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.UpdateHover(500, 400);
        graph.BeginDrawAnnotation();
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.CancelDrawAnnotation();

        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void EscapeWhileArmedRestoresTheHoverCursor()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.UpdateHover(500, 400);
        graph.BeginDrawAnnotation();

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.False(graph.IsDrawAnnotationArmed);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void LockingTheGraphWhileArmedRestoresIdle()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.UpdateHover(500, 400);
        graph.BeginDrawAnnotation();

        graph.Options.Interaction.Interactive = false;

        Assert.False(graph.IsDrawAnnotationArmed);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }
}
