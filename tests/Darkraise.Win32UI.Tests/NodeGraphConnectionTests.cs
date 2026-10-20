namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphConnectionTests
{
    public NodeGraphConnectionTests() => ThemeManager.Initialize();

    private static NodeGraph TwoNodes()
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

    private static (GraphNode Node, GraphHandle Handle) SourceOf(NodeGraph graph, string id)
    {
        var node = graph.Nodes[id]!;
        return (node, node.Handles.First(h => h.Kind == HandleKind.Source));
    }

    private static void Connect(NodeGraph graph, int toX, int toY)
    {
        var (node, handle) = SourceOf(graph, "a");
        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(toX, toY);
        graph.OnMouseUp(MouseButton.Left, toX, toY);
    }

    [Fact]
    public void DraggingFromASourceToATargetCreatesAnEdge()
    {
        var graph = TwoNodes();

        // Node b's target handle sits at graph (400, 125).
        Connect(graph, 400, 125);

        Assert.Single(graph.Edges);
        Assert.Equal("a", graph.Edges[0].SourceId);
        Assert.Equal("b", graph.Edges[0].TargetId);
    }

    [Fact]
    public void TheNewEdgeRecordsBothHandleIds()
    {
        var graph = TwoNodes();

        Connect(graph, 400, 125);

        Assert.Equal("out", graph.Edges[0].SourceHandleId);
        Assert.Equal("in", graph.Edges[0].TargetHandleId);
    }

    [Fact]
    public void TheConnectionSnapsWithinTheConnectionRadius()
    {
        var graph = TwoNodes();

        // 15 graph units short of the handle, inside the 20-unit radius.
        Connect(graph, 385, 125);

        Assert.Single(graph.Edges);
    }

    [Fact]
    public void ReleasingBeyondTheRadiusCreatesNothing()
    {
        var graph = TwoNodes();

        Connect(graph, 300, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ReleasingOnEmptyCanvasReportsTheDrop()
    {
        var graph = TwoNodes();
        GraphConnectionDroppedEventArgs? dropped = null;
        graph.ConnectionDropped += (_, e) => dropped = e;

        Connect(graph, 300, 125);

        Assert.NotNull(dropped);
        Assert.Same(graph.Nodes["a"], dropped.Source);
        Assert.Equal("out", dropped.SourceHandleId);
        Assert.Equal(new GraphPoint(300f, 125f), dropped.CanvasPoint);
    }

    [Fact]
    public void TheDropPointIsInGraphSpace()
    {
        var graph = TwoNodes();
        graph.SetViewport(new GraphViewport(-100f, -50f, 2f));
        GraphConnectionDroppedEventArgs? dropped = null;
        graph.ConnectionDropped += (_, e) => dropped = e;
        var (node, handle) = SourceOf(graph, "a");

        // Node a's "out" handle, graph (200, 125), is at screen (300, 200) under this viewport; screen (400, 350) is
        // graph (250, 200), empty canvas below the nodes.
        graph.BeginConnectionForTests(node, handle, 300, 200);
        graph.OnMouseMove(400, 350);
        graph.OnMouseUp(MouseButton.Left, 400, 350);

        Assert.NotNull(dropped);
        Assert.Equal(new GraphPoint(250f, 200f), dropped.CanvasPoint);
        Assert.Empty(graph.Edges);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADropOnATargetIsNotReportedAsDropped(bool hookAccepts)
    {
        var graph = TwoNodes();
        graph.Options.Interaction.IsValidConnection = _ => hookAccepts;
        var raised = false;
        graph.ConnectionDropped += (_, _) => raised = true;

        Connect(graph, 400, 125);

        Assert.False(raised);
        Assert.Equal(hookAccepts ? 1 : 0, graph.Edges.Count);
    }

    [Fact]
    public void EscapeRaisesNoDrop()
    {
        var graph = TwoNodes();
        var raised = false;
        graph.ConnectionDropped += (_, _) => raised = true;
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(300, 125);
        graph.CancelConnectionForTests();

        Assert.False(raised);
    }

    [Fact]
    public void ADragFromATargetEndRaisesNoDrop()
    {
        var graph = TwoNodes();
        var raised = false;
        graph.ConnectionDropped += (_, _) => raised = true;
        var node = graph.Nodes["b"]!;
        var input = node.Handles.First(h => h.Kind == HandleKind.Target);

        graph.BeginConnectionForTests(node, input, 400, 125);
        graph.OnMouseMove(300, 300);
        graph.OnMouseUp(MouseButton.Left, 300, 300);

        Assert.False(raised);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void APerimeterAttachedSourceReportsNoHandle()
    {
        var graph = TwoNodes();
        graph.Nodes["a"]!.EdgeAttachment = EdgeAttachment.Perimeter;
        GraphConnectionDroppedEventArgs? dropped = null;
        graph.ConnectionDropped += (_, e) => dropped = e;

        Connect(graph, 300, 125);

        Assert.NotNull(dropped);
        Assert.Null(dropped.SourceHandleId);
    }

    [Fact]
    public void ADragFromTheSyntheticGripReportsTheRealSourceHandle()
    {
        var graph = TwoNodes();
        graph.Options.Interaction.ConnectMode = GraphConnectMode.Center;
        var node = graph.Nodes["a"]!;
        var grip = graph.CenterGripAtForTests(node, 150f, 125f);
        Assert.NotNull(grip);
        Assert.Equal("perimeter-out", grip.Id);
        GraphConnectionDroppedEventArgs? dropped = null;
        graph.ConnectionDropped += (_, e) => dropped = e;

        graph.BeginConnectionForTests(node, grip, 150, 125);
        graph.OnMouseMove(300, 300);
        graph.OnMouseUp(MouseButton.Left, 300, 300);

        Assert.NotNull(dropped);
        Assert.Equal("out", dropped.SourceHandleId);
    }

    [Fact]
    public void ADragFromTheSyntheticGripOfANodeWithNoSourceHandleRaisesNoDrop()
    {
        var graph = TwoNodes();
        graph.Options.Interaction.ConnectMode = GraphConnectMode.Center;
        var node = graph.Nodes["a"]!;
        var grip = graph.CenterGripAtForTests(node, 150f, 125f);
        Assert.NotNull(grip);
        node.Handles.Remove(node.Handles.First(h => h.Kind == HandleKind.Source));
        var raised = false;
        graph.ConnectionDropped += (_, _) => raised = true;

        graph.BeginConnectionForTests(node, grip, 150, 125);
        graph.OnMouseMove(300, 300);
        graph.OnMouseUp(MouseButton.Left, 300, 300);

        Assert.False(raised);
    }

    [Fact]
    public void SelfLoopsAreRejected()
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(100, 125); // node a's own target handle
        graph.OnMouseUp(MouseButton.Left, 100, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void SourceToSourceIsRejected()
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        // Node b's source handle is at graph (500, 125), on its right edge. Released just OUTSIDE
        // the body: still inside the connection radius of that handle, so the refusal is what is
        // under test, but clear of the body drop, which would legitimately land on b's "in".
        graph.OnMouseMove(510, 125);
        graph.OnMouseUp(MouseButton.Left, 510, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void IsValidConnectionCanVeto()
    {
        var graph = TwoNodes();
        graph.Options.Interaction.IsValidConnection = _ => false;

        Connect(graph, 400, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void IsValidConnectionSeesTheProposedLink()
    {
        var graph = TwoNodes();
        GraphConnection? seen = null;
        graph.Options.Interaction.IsValidConnection = c =>
        {
            seen = c;
            return true;
        };

        Connect(graph, 400, 125);

        Assert.Equal(new GraphConnection("a", "out", "b", "in"), seen);
    }

    [Fact]
    public void ConnectionCreatingCanCancel()
    {
        var graph = TwoNodes();
        graph.ConnectionCreating += (_, e) => e.Cancel = true;

        Connect(graph, 400, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ConnectionCreatedCarriesTheNewEdge()
    {
        var graph = TwoNodes();
        GraphConnectionEventArgs? captured = null;
        graph.ConnectionCreated += (_, e) => captured = e;

        Connect(graph, 400, 125);

        Assert.NotNull(captured);
        Assert.NotNull(captured!.Edge);
        Assert.Same(graph.Edges[0], captured.Edge);
    }

    [Fact]
    public void AnUnconnectableTargetIsRejected()
    {
        var graph = TwoNodes();
        graph.Nodes["b"]!.Connectable = false;

        Connect(graph, 400, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void TheSnapTargetIsTrackedDuringTheDrag()
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(395, 125);

        Assert.True(graph.IsConnectingForTests);
        Assert.Equal("b", graph.ConnectionSnapTargetForTests!.Value.Node.Id);
    }

    [Fact]
    public void TheValidationHookRunsPerMove_NotOnlyAtCompletion()
    {
        var graph = TwoNodes();
        GraphConnection? seen = null;
        graph.Options.Interaction.IsValidConnection = c =>
        {
            seen = c;
            return false;
        };
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(395, 125);

        Assert.Equal(new GraphConnection("a", "out", "b", "in"), seen);
        Assert.NotNull(graph.ConnectionSnapTargetForTests);
        Assert.False(graph.ConnectionSnapIsValidForTests);
    }

    [Fact]
    public void AnAcceptedSnapTarget_IsMarkedValidDuringTheDrag()
    {
        var graph = TwoNodes();
        graph.Options.Interaction.IsValidConnection = _ => true;
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(395, 125);

        Assert.True(graph.ConnectionSnapIsValidForTests);
    }

    [Fact]
    public void WithoutAHook_ASnappedTargetCountsAsValid()
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(395, 125);

        Assert.True(graph.ConnectionSnapIsValidForTests);
    }

    [Fact]
    public void AnUnresolvableSourceIsInvalidWithNoPredicateConfigured()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(2, 2);
        graph.Options.Interaction.ConnectMode = GraphConnectMode.Center;
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Type = "output",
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

        // "output" declares only a Target "in" handle, but CenterGripAt hands out a synthetic
        // Source grip for the centre press unconditionally — so this drag's source end has
        // nothing real to resolve to at commit. With no IsValidConnection hook installed, the
        // old no-predicate early exit reported this as valid anyway.
        var host = graph.HostFor(graph.Nodes["a"]!)!;
        graph.OnHostPressedForTests(host, MouseButton.Left, 50, 25);
        graph.OnMouseMove(450, 125);

        Assert.False(graph.ConnectionSnapIsValidForTests);
    }

    [Fact]
    public void AHookRejectedTarget_TintsTheConnectionLineDestructive()
    {
        var graph = TwoNodes();
        graph.Options.Interaction.IsValidConnection = _ => false;
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(400, 125);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.Destructive.Base);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void AnAcceptedTarget_TintsTheConnectionLinePrimary()
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(400, 125);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void EscapeCancelsAConnectionInProgress()
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(395, 125);
        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.False(graph.IsConnectingForTests);
        Assert.Empty(graph.Edges);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACancelFromOutsideEndsAConnectionWithNoEdge(bool captureLost)
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(395, 125);
        if (captureLost)
            graph.OnMouseCaptureLost();
        else
            graph.CancelGesture();
        graph.OnMouseUp(MouseButton.Left, 395, 125);

        Assert.False(graph.IsConnectingForTests);
        Assert.Empty(graph.Edges);
        Assert.False(graph.HasMouseCapture);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void PressingAHandleOnTheCanvasStartsAConnectionRatherThanAPan()
    {
        var graph = TwoNodes();

        graph.OnMouseDownForTests(MouseButton.Left, 200, 125);
        graph.OnMouseMove(220, 125);

        Assert.True(graph.IsConnectingForTests);
        Assert.Equal(0f, graph.Viewport.X, 3);
    }

    [Fact]
    public void AWrongButtonReleaseDoesNotEndAConnectionStartedOnTheCanvas()
    {
        var graph = TwoNodes();

        graph.OnMouseDownForTests(MouseButton.Left, 200, 125);
        graph.OnMouseMove(400, 125);
        graph.OnMouseUp(MouseButton.Right, 400, 125);

        Assert.Empty(graph.Edges);
        Assert.True(graph.IsConnectingForTests);

        graph.OnMouseUp(MouseButton.Left, 400, 125);

        Assert.Single(graph.Edges);
    }

    [Fact]
    public void OnHostPressedStartsALeftButtonConnectionDespiteAStaleGestureButton()
    {
        var graph = TwoNodes();

        // Leaves _gestureButton set to Middle from an earlier pan; nothing resets it until the
        // next gesture assigns it again.
        graph.OnMouseDownForTests(MouseButton.Middle, 10, 10);
        graph.OnMouseUp(MouseButton.Middle, 10, 10);

        var node = graph.Nodes["a"]!;
        var host = graph.HostFor(node)!;

        // Node a's "out" handle sits at screen (200, 125); host.X/Y is (100, 100), so its
        // host-local coordinates are (100, 25).
        graph.OnHostPressed(host, MouseButton.Left, 100, 25);
        graph.OnMouseMove(400, 125);
        graph.OnMouseUp(MouseButton.Right, 400, 125);

        Assert.Empty(graph.Edges);
        Assert.True(graph.IsConnectingForTests);

        graph.OnMouseUp(MouseButton.Left, 400, 125);

        Assert.Single(graph.Edges);
    }

    [Fact]
    public void AnUnconnectableHandleIsRejected()
    {
        var graph = TwoNodes();
        graph.Nodes["b"]!.Handles.First(h => h.Id == "in").Connectable = false;

        Connect(graph, 400, 125);

        Assert.Empty(graph.Edges);
    }

    /// <summary>
    /// Edge ids are not checked for presence, so a release over a live counter-handle happily added
    /// an edge naming the node the application had just deleted — a dangling edge manufactured by a
    /// live gesture, announced through ConnectionCreated as a success.
    /// </summary>
    [Fact]
    public void RemovingTheConnectionSourceMidGesture_CreatesNoDanglingEdge()
    {
        var graph = TwoNodes();
        var source = graph.Nodes["a"]!;
        int created = 0;
        graph.ConnectionCreated += (_, _) => created++;
        var from = graph.HandlePosition(source, source.Handles.First(h => h.Kind == HandleKind.Source));
        var to = graph.HandlePosition(graph.Nodes["b"]!, graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target));

        graph.OnMouseDownForTests(MouseButton.Left, (int)from.X, (int)from.Y);
        graph.OnMouseMove((int)to.X, (int)to.Y);
        graph.Nodes.Remove(source);
        graph.OnMouseUp(MouseButton.Left, (int)to.X, (int)to.Y);

        Assert.Empty(graph.Edges);
        Assert.Equal(0, created);
    }

    [Fact]
    public void AClickOnASourceHandleRaisesNoDrop()
    {
        var graph = TwoNodes();
        var raised = false;
        graph.ConnectionDropped += (_, _) => raised = true;
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseUp(MouseButton.Left, 200, 125);

        Assert.False(raised);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ASubThresholdWiggleRaisesNoDrop()
    {
        var graph = TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        var raised = false;
        graph.ConnectionDropped += (_, _) => raised = true;
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(202, 125);
        graph.OnMouseUp(MouseButton.Left, 202, 125);

        Assert.False(raised);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ReleasingOverTheSourceNodeRaisesNoDrop()
    {
        var graph = TwoNodes();
        var raised = false;
        graph.ConnectionDropped += (_, _) => raised = true;
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(150, 125);
        graph.OnMouseUp(MouseButton.Left, 150, 125);

        Assert.False(raised);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ReleasingOverANodeWithNoTargetHandleRaisesNoDrop()
    {
        var graph = TwoNodes();
        var target = graph.Nodes["b"]!;
        target.Handles.Remove(target.Handles.First(h => h.Kind == HandleKind.Target));
        var raised = false;
        graph.ConnectionDropped += (_, _) => raised = true;

        Connect(graph, 450, 125);

        Assert.False(raised);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ReleasingOverANonConnectableNodeRaisesNoDrop()
    {
        var graph = TwoNodes();
        graph.Nodes["b"]!.Connectable = false;
        var raised = false;
        graph.ConnectionDropped += (_, _) => raised = true;

        Connect(graph, 450, 125);

        Assert.False(raised);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ReleasingOverAHiddenNodeReportsTheDrop()
    {
        var graph = TwoNodes();
        graph.Nodes["b"]!.Visible = false;
        var raised = false;
        graph.ConnectionDropped += (_, _) => raised = true;

        Connect(graph, 450, 125);

        Assert.True(raised);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ADragFromABothHandleReportsTheDrop()
    {
        var graph = TwoFourWayCards();
        var node = graph.Nodes["a"]!;
        var handle = node.Handles.First(h => h.Id == "e");
        GraphConnectionDroppedEventArgs? dropped = null;
        graph.ConnectionDropped += (_, e) => dropped = e;

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(300, 300);
        graph.OnMouseUp(MouseButton.Left, 300, 300);

        Assert.NotNull(dropped);
        Assert.Same(node, dropped.Source);
        Assert.Equal("e", dropped.SourceHandleId);
    }

    [Fact]
    public void TheGestureHasEndedWhenTheDropIsReported()
    {
        var graph = TwoNodes();
        bool? connectingInHandler = null;
        graph.ConnectionDropped += (_, _) => connectingInHandler = graph.IsConnectingForTests;

        Connect(graph, 300, 300);

        Assert.False(connectingInHandler);
    }

    [Fact]
    public void AViewportChangeBeforeReleaseMovesTheReportedDropPoint()
    {
        var graph = TwoNodes();
        GraphConnectionDroppedEventArgs? dropped = null;
        graph.ConnectionDropped += (_, e) => dropped = e;
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(300, 300);
        graph.SetViewport(new GraphViewport(100f, 0f, 1f));
        graph.OnMouseUp(MouseButton.Left, 300, 300);

        Assert.NotNull(dropped);
        Assert.Equal(new GraphPoint(200f, 300f), dropped.CanvasPoint);
    }

    // ── HandleKind.Both ──

    /// <summary>A 100x50 card with one Both handle per side: n (top), e (right), s (bottom), w (left).</summary>
    private static GraphNode FourWayCard(string id, float x, float y)
    {
        var node = new GraphNode
        {
            Id = id,
            X = x,
            Y = y,
            Width = 100f,
            Height = 50f,
        };
        foreach (
            var (handleId, side) in new[]
            {
                ("n", HandleSide.Top),
                ("e", HandleSide.Right),
                ("s", HandleSide.Bottom),
                ("w", HandleSide.Left),
            }
        )
            node.Handles.Add(
                new GraphHandle
                {
                    Id = handleId,
                    Kind = HandleKind.Both,
                    Side = side,
                }
            );
        return node;
    }

    /// <summary>
    /// "a" at (100,100) and "b" at (400,100), each with four Both handles. a's are n (150,100),
    /// e (200,125), s (150,150), w (100,125); b's are n (450,100), e (500,125), s (450,150), w (400,125).
    /// </summary>
    private static NodeGraph TwoFourWayCards()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(FourWayCard("a", 100f, 100f));
        graph.Nodes.Add(FourWayCard("b", 400f, 100f));
        return graph;
    }

    private static GraphHandle HandleOf(NodeGraph graph, string nodeId, string handleId) =>
        graph.Nodes[nodeId]!.Handles.First(h => h.Id == handleId);

    [Fact]
    public void ADragFromABothHandleCanEndOnABothHandleOfAnotherNode()
    {
        var graph = TwoFourWayCards();

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        graph.OnMouseMove(400, 125);
        graph.OnMouseUp(MouseButton.Left, 400, 125);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("e", edge.SourceHandleId);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("w", edge.TargetHandleId);
    }

    /// <summary>Neither handle says which end it is, so the handle the drag began on is the source.</summary>
    [Fact]
    public void AnEdgeBetweenBothHandlesRunsInDragOrder()
    {
        var graph = TwoFourWayCards();

        graph.BeginConnectionForTests(graph.Nodes["b"]!, HandleOf(graph, "b", "w"), 400, 125);
        graph.OnMouseMove(200, 125);
        graph.OnMouseUp(MouseButton.Left, 200, 125);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("b", edge.SourceId);
        Assert.Equal("w", edge.SourceHandleId);
        Assert.Equal("a", edge.TargetId);
        Assert.Equal("e", edge.TargetHandleId);
    }

    [Fact]
    public void ABothHandleAcceptsADragStartedFromAPlainSourceHandle()
    {
        var graph = TwoNodes();
        graph.Nodes.Remove(graph.Nodes["b"]!);
        graph.Nodes.Add(FourWayCard("b", 400f, 100f));

        Connect(graph, 400, 125);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("out", edge.SourceHandleId);
        Assert.Equal("w", edge.TargetHandleId);
    }

    [Fact]
    public void ADragFromABothHandleStillRefusesAPlainSourceHandle()
    {
        var graph = TwoNodes();
        graph.Nodes.Remove(graph.Nodes["a"]!);
        graph.Nodes.Add(FourWayCard("a", 100f, 100f));

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        // b's "out" (Source) handle at (500,125): a Both start is a source, and a source cannot end
        // on a source. Just outside b's body, so the body drop does not rescue the refusal.
        graph.OnMouseMove(510, 125);

        Assert.Null(graph.ConnectionSnapTargetForTests);
    }

    [Fact]
    public void AnEdgeWithNoHandleIdsResolvesToABothHandle()
    {
        var graph = TwoFourWayCards();
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.Straight,
            }
        );
        var edge = graph.Edges["e"]!;

        Assert.NotNull(graph.PathFor(edge));
        Assert.Equal("n", graph.ResolveSourceHandle(edge)!.Id);
        Assert.Equal("n", graph.ResolveTargetHandle(edge)!.Id);
    }

    // ── Body drop in Ports mode ──

    [Fact]
    public void ADropOnANodeBodyUnderPortsModeSnapsToTheHandleFacingTheSource()
    {
        var graph = TwoFourWayCards();

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        // Inside b, nearer its "e" (500,125) and "s" (450,150) than its "w" (400,125), and outside the
        // 20-unit snap radius of all three — so only the body can take this.
        graph.OnMouseMove(480, 140);

        var snap = graph.ConnectionSnapTargetForTests;
        Assert.NotNull(snap);
        Assert.Equal("b", snap.Value.Node.Id);
        Assert.Equal("w", snap.Value.Handle.Id);
        Assert.Equal(new GraphPoint(400f, 125f), graph.ConnectionFreeEndForTests);

        graph.OnMouseUp(MouseButton.Left, 480, 140);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("e", edge.SourceHandleId);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("w", edge.TargetHandleId);
    }

    [Fact]
    public void APortInReachStillWinsOverTheBodyUnderIt()
    {
        var graph = TwoFourWayCards();

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        // Ten units from b's "e" (500,125), inside b: the port wins even though "w" faces the source.
        graph.OnMouseMove(490, 125);

        Assert.Equal("e", graph.ConnectionSnapTargetForTests!.Value.Handle.Id);
    }

    [Fact]
    public void ADropOnTheSourceNodesOwnBodyIsRefused()
    {
        var graph = TwoFourWayCards();

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        // a's centre: 25 units from its "n" and "s", 50 from "e" and "w" — inside a, near no port.
        graph.OnMouseMove(150, 125);

        Assert.Null(graph.ConnectionSnapTargetForTests);

        graph.OnMouseUp(MouseButton.Left, 150, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ABodyDropHonoursIsValidConnection()
    {
        var graph = TwoFourWayCards();
        GraphConnection? seen = null;
        graph.Options.Interaction.IsValidConnection = c =>
        {
            seen = c;
            return false;
        };

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        graph.OnMouseMove(480, 140);

        Assert.Equal(new GraphConnection("a", "e", "b", "w"), seen);
        Assert.NotNull(graph.ConnectionSnapTargetForTests);
        Assert.False(graph.ConnectionSnapIsValidForTests);

        graph.OnMouseUp(MouseButton.Left, 480, 140);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ABodyDropOnADefaultCardLandsOnItsInPort()
    {
        var graph = TwoNodes();

        // The middle of b, 50 units from either of its ports.
        Connect(graph, 450, 125);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("in", edge.TargetHandleId);
    }
}
