namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphReconnectTests
{
    public NodeGraphReconnectTests() => ThemeManager.Initialize();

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

    /// <summary>Bare graph (no default node types) so tests can wire up custom handles precisely,
    /// without the built-in "default" type's auto-injected "in"/"out" handles masking a bug.</summary>
    private static NodeGraph EmptyGraph()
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
    /// A Both handle does not say which end of the edge it is, so a reconnect has to remember which
    /// end it pinned. Read off the handle instead, the pinned target of a Both-to-Both edge counted
    /// as a source, and dragging the SOURCE end elsewhere flipped the edge to run out of its target.
    /// </summary>
    [Fact]
    public void ReconnectingTheSourceEndOfABothToBothEdgeKeepsItsDirection()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(FourWayCard("a", 0f, 0f));
        graph.Nodes.Add(FourWayCard("b", 200f, 0f));
        graph.Nodes.Add(FourWayCard("c", 400f, 0f));
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            SourceHandleId = "e",
            TargetId = "b",
            TargetHandleId = "w",
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(edge);
        graph.SelectEdge(edge);

        // Grab the source end on a's "e" (100,25) and drop it on c's "w" (400,25).
        graph.OnMouseDownForTests(MouseButton.Left, 100, 25);
        graph.OnMouseMove(400, 25);
        graph.OnMouseUp(MouseButton.Left, 400, 25);

        Assert.Equal("c", edge.SourceId);
        Assert.Equal("w", edge.SourceHandleId);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("w", edge.TargetHandleId);
    }

    [Fact]
    public void DraggingAnEdgeEndOntoAnotherHandleRepointsIt()
    {
        var graph = ThreeNodes(); // a(0,0) b(200,0) c(400,0), edge "e" a->b
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Equal("c", edge.TargetId);
        Assert.Equal("a", edge.SourceId);
    }

    [Fact]
    public void DroppingOnNothingRevertsTheEdge()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove(700, 500);
        graph.OnMouseUp(MouseButton.Left, 700, 500);

        Assert.Equal("b", edge.TargetId);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void CancellingTheReconnectingEventRevertsTheEdge()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        graph.EdgeReconnecting += (_, e) => e.Cancel = true;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Equal("b", edge.TargetId);
    }

    /// <summary>
    /// Spec 8.1: the reconnect events mirror the connection events, where the cancelable phase is
    /// raised BEFORE the mutation. A handler reading the edge to decide its veto must see the
    /// endpoint the edge still has ("b"), not the one it is about to get ("c"), and the veto must
    /// prevent the repoint rather than mutate and revert.
    /// </summary>
    [Fact]
    public void EdgeReconnectingSeesTheOriginalEndpointBeforeAnyMutation()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        string? seenDuringVeto = null;
        int reconnected = 0;
        graph.EdgeReconnecting += (_, e) =>
        {
            seenDuringVeto = e.Edge.TargetId;
            e.Cancel = true;
        };
        graph.EdgeReconnected += (_, _) => reconnected++;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Equal("b", seenDuringVeto);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal(0, reconnected);
    }

    /// <summary>The other half of the ordering contract: on a successful repoint the "ed" event
    /// still fires, and by then the edge carries the new endpoint.</summary>
    [Fact]
    public void EdgeReconnectedFiresAfterTheMutationOnSuccess()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        string? seenAfter = null;
        graph.EdgeReconnected += (_, e) => seenAfter = e.Edge.TargetId;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Equal("c", seenAfter);
    }

    [Fact]
    public void ANonReconnectableEdgeIsSelectedInsteadOfDetached()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        edge.Reconnectable = false;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);

        Assert.NotEqual(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
    }

    /// <summary>Same read-only invariant as the mid-drag and mid-resize locks: the release must not
    /// repoint an edge on a graph that was locked while the gesture was in flight.</summary>
    [Fact]
    public void LockingMidReconnectRevertsTheEdge()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.Options.Interaction.Interactive = false;
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Equal("b", edge.TargetId);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void EscapeMidReconnectRevertsTheEdge()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove(600, 400);
        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal("b", edge.TargetId);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    /// <summary>A host ends a drag before an undo from a toolbar or a menu, where Esc cannot reach an unfocused canvas;
    /// a foreign capture loss means the pointer-up is never coming. Both must put the edge back as Esc does.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACancelFromOutsideRevertsAReconnect(bool captureLost)
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove(600, 400);
        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);

        if (captureLost)
            graph.OnMouseCaptureLost();
        else
            graph.CancelGesture();

        Assert.Equal("b", edge.TargetId);
        Assert.Null(graph.ReconnectingEdge);
        Assert.False(graph.HasMouseCapture);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    /// <summary>
    /// Fix round 1, finding 1's regression test. Node b exposes two distinct target handles; the
    /// edge starts pinned to "in1". Dragging that same end onto "in2" — still node b — must repoint
    /// the HANDLE id even though the NODE id never changes. Against the pre-fix code (which wrote
    /// only <c>edge.TargetId</c>) this fails: TargetId's setter no-ops on an unchanged value, so
    /// nothing about the edge would move at all.
    /// </summary>
    [Fact]
    public void ReconnectingOntoADifferentHandleOfTheSameNodeRepointsTheHandleId()
    {
        var graph = EmptyGraph();
        var a = new GraphNode
        {
            Id = "a",
            X = 0f,
            Y = 0f,
            Width = 100f,
            Height = 50f,
        };
        a.Handles.Add(
            new GraphHandle
            {
                Id = "out",
                Kind = HandleKind.Source,
                Side = HandleSide.Right,
            }
        );
        graph.Nodes.Add(a);

        var b = new GraphNode
        {
            Id = "b",
            X = 200f,
            Y = 0f,
            Width = 100f,
            Height = 100f,
        };
        b.Handles.Add(
            new GraphHandle
            {
                Id = "in1",
                Kind = HandleKind.Target,
                Side = HandleSide.Left,
                Alignment = 0.25f,
            }
        );
        b.Handles.Add(
            new GraphHandle
            {
                Id = "in2",
                Kind = HandleKind.Target,
                Side = HandleSide.Left,
                Alignment = 0.75f,
            }
        );
        graph.Nodes.Add(b);

        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            SourceHandleId = "out",
            TargetId = "b",
            TargetHandleId = "in1",
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(edge);
        graph.SelectEdge(edge);

        var in1 = graph.HandlePosition(b, b.Handles.First(h => h.Id == "in1"));
        var in2 = graph.HandlePosition(b, b.Handles.First(h => h.Id == "in2"));

        graph.OnMouseDownForTests(MouseButton.Left, (int)in1.X, (int)in1.Y);
        graph.OnMouseMove((int)in2.X, (int)in2.Y);
        graph.OnMouseUp(MouseButton.Left, (int)in2.X, (int)in2.Y);

        Assert.Equal("b", edge.TargetId);
        Assert.Equal("in2", edge.TargetHandleId);
    }

    /// <summary>
    /// Fix round 1, finding 1's other half: the new node's matching-kind handle uses a DIFFERENT id
    /// than the one the edge was pinned to ("target" vs. the original "in"). If the handle id were
    /// left unwritten (or written null), <see cref="NodeGraph.ResolveTargetHandle"/> would fail to
    /// find "in" on node c and <see cref="NodeGraph.PathFor"/> would return null — the edge would
    /// silently stop rendering despite carrying a valid-looking TargetId.
    /// </summary>
    [Fact]
    public void ReconnectingOntoANodeWithDifferentHandleIdsLeavesTheEdgeRendering()
    {
        var graph = EmptyGraph();
        var a = new GraphNode
        {
            Id = "a",
            X = 0f,
            Y = 0f,
            Width = 100f,
            Height = 50f,
        };
        a.Handles.Add(
            new GraphHandle
            {
                Id = "out",
                Kind = HandleKind.Source,
                Side = HandleSide.Right,
            }
        );
        graph.Nodes.Add(a);

        var b = new GraphNode
        {
            Id = "b",
            X = 200f,
            Y = 0f,
            Width = 100f,
            Height = 50f,
        };
        b.Handles.Add(
            new GraphHandle
            {
                Id = "in",
                Kind = HandleKind.Target,
                Side = HandleSide.Left,
            }
        );
        graph.Nodes.Add(b);

        var c = new GraphNode
        {
            Id = "c",
            X = 400f,
            Y = 0f,
            Width = 100f,
            Height = 50f,
        };
        c.Handles.Add(
            new GraphHandle
            {
                Id = "target",
                Kind = HandleKind.Target,
                Side = HandleSide.Left,
            }
        );
        graph.Nodes.Add(c);

        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            SourceHandleId = "out",
            TargetId = "b",
            TargetHandleId = "in",
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(edge);
        graph.SelectEdge(edge);

        var bHandle = graph.HandlePosition(b, b.Handles[0]);
        var cHandle = graph.HandlePosition(c, c.Handles[0]);

        graph.OnMouseDownForTests(MouseButton.Left, (int)bHandle.X, (int)bHandle.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Equal("c", edge.TargetId);
        Assert.Equal("target", edge.TargetHandleId);
        Assert.NotNull(graph.PathFor(edge));
    }

    /// <summary>Fix round 1, finding 2. IsValidConnection is honoured for line-tinting during the
    /// drag but must also gate the commit, exactly like CompleteConnection gates a brand-new edge.</summary>
    [Fact]
    public void IsValidConnectionRejectingTheTargetRevertsTheEdge()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        graph.Options.Interaction.IsValidConnection = _ => false;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Equal("b", edge.TargetId);
    }

    /// <summary>
    /// Fix round 1, finding 3's regression test (human ruling: only a SELECTED edge may be
    /// reconnected). Edge "e" is left unselected here, so pressing its target endpoint — which
    /// coincides exactly with node b's connection handle — must start a brand-new connection
    /// rather than grabbing the existing edge. Without the Selected gate in ReconnectTargetAt, this
    /// press would always be swallowed as a reconnect, making it impossible to ever fan a second
    /// edge out of an already-connected handle.
    /// </summary>
    [Fact]
    public void PressingAConnectedButUnselectedHandleStartsANewConnection()
    {
        var graph = ThreeNodes(); // edge "e" a->b, not selected
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);

        Assert.True(graph.IsConnectingForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
    }

    /// <summary>
    /// An edge endpoint sits exactly on its node's connection handle, and the inner half of that
    /// hit disc lies inside the node's host — so half of every endpoint press arrives through the
    /// host rather than the canvas. Every other reconnect test presses the canvas directly, so the
    /// suite only ever exercised the outer half; through the host the identical gesture used to
    /// start a brand-new edge instead of repointing this one.
    /// </summary>
    [Fact]
    public void PressingAnEndpointThroughTheHost_ReconnectsRatherThanStartingANewEdge()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        var host = graph.HostFor(graph.Nodes["b"]!)!;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

        // One pixel inside the host's own bounds: the half of the endpoint the canvas never sees.
        graph.OnHostPressedForTests(host, MouseButton.Left, (int)targetHandle.X - host.X + 1, (int)targetHandle.Y - host.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Single(graph.Edges);
        Assert.Equal("c", edge.TargetId);
    }

    /// <summary>
    /// Spec 2 8.1 calls the gesture a detach. The model deliberately stays untouched until the
    /// drop, so the detachment exists only if painting shows it — left drawn, the original stayed
    /// attached to its old endpoint while the pending line followed the cursor, and a reconnect
    /// looked exactly like drawing a new edge right up to release.
    /// </summary>
    [Fact]
    public void AnEdgeBeingReconnected_IsNotPaintedAtItsOldEndpoint()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove(600, 300);

        int duringStart = graph.EdgePaintCountForTests;
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        Assert.Equal(duringStart, graph.EdgePaintCountForTests);

        // And it comes back the moment the gesture ends, so the skip is scoped to the gesture.
        graph.OnMouseUp(MouseButton.Left, 600, 300);
        int afterStart = graph.EdgePaintCountForTests;
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        Assert.True(graph.EdgePaintCountForTests > afterStart);
    }

    /// <summary>
    /// The same staleness on the reconnect path: the gesture repointed an edge that had left the
    /// graph and announced the repoint as done.
    /// </summary>
    [Fact]
    public void RemovingTheEdgeMidReconnect_ReportsNoRepoint()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        int reconnected = 0;
        graph.EdgeReconnected += (_, _) => reconnected++;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

        graph.OnMouseDownForTests(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.Edges.Remove(edge);
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Equal(0, reconnected);
        Assert.Equal("b", edge.TargetId);
    }
}
