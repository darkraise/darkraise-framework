namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private GraphEdge? _reconnectingEdge;

    private GraphConnection _reconnectOriginal;

    public event EventHandler<GraphEdgeReconnectEventArgs>? EdgeReconnecting;

    public event EventHandler<GraphEdgeReconnectEventArgs>? EdgeReconnected;

    /// <summary>
    /// The reconnectable, SELECTED edge whose source or target endpoint sits under a screen point,
    /// or null. Must be tested before <see cref="HandleAt"/> in <see cref="PressCanvas"/>: an edge
    /// endpoint sits at the same point as its node's connection handle, so this has to win the race
    /// or a grab on an edge end silently starts a fresh connection instead.
    /// <para/>
    /// Restricted to selected edges deliberately: an already-connected handle sits at the exact
    /// same point as that edge's endpoint, and <see cref="IsStructurallyValid"/> places no cap on
    /// fan-out, so without this restriction it would become impossible to start a SECOND connection
    /// from a handle that already has one. Selecting the edge first is the signal that the user
    /// means to grab it rather than start something new; an unselected edge's endpoint behaves
    /// exactly like any other point on the handle.
    /// </summary>
    internal (GraphEdge Edge, bool AtEnd)? ReconnectTargetAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);

        // Selected edges paint on top regardless of list position (see OnPaintContent), and only
        // a selected edge is eligible at all, so this single pass covers both "topmost" and
        // "eligible" in one sweep.
        for (int i = Edges.Count - 1; i >= 0; i--)
            if (Edges[i].Selected && ReconnectHit(Edges[i], p) is { } hit)
                return hit;

        return null;
    }

    private (GraphEdge Edge, bool AtEnd)? ReconnectHit(GraphEdge edge, GraphPoint p)
    {
        if (!edge.Reconnectable || PathFor(edge) is null)
            return null;

        if (
            Nodes[edge.TargetId] is { } targetNode
            && EndpointFor(edge, atEnd: true) is { } target
            && WithinHandleRadius(targetNode, p, target.Point)
        )
            return (edge, true);

        if (
            Nodes[edge.SourceId] is { } sourceNode
            && EndpointFor(edge, atEnd: false) is { } source
            && WithinHandleRadius(sourceNode, p, source.Point)
        )
            return (edge, false);

        return null;
    }

    /// <summary>
    /// Same radius the connection handles use, so grabbing an edge end feels identical — including
    /// the zoom floor. Without it the grip stayed six graph units while the port disc under it grew,
    /// and since reconnect is tested BEFORE the ports, pressing a selected edge's end started a new
    /// edge instead of detaching the existing one.
    /// </summary>
    private bool WithinHandleRadius(GraphNode node, GraphPoint p, GraphPoint centre)
    {
        float hit = HandleHitRadiusFor(node);
        float dx = p.X - centre.X;
        float dy = p.Y - centre.Y;
        return dx * dx + dy * dy <= hit * hit;
    }

    /// <summary>
    /// Pins the end the drag did NOT grab as the connection source, so Spec 1's entire connection
    /// machinery — <see cref="UpdateConnection"/>, <see cref="FindSnapTarget"/>, the pending-line
    /// paint in <see cref="OnPaintForeground"/> — runs for the rest of the gesture exactly as it
    /// does for a brand-new connection.
    /// </summary>
    private void BeginReconnect(GraphEdge edge, bool atEnd, int screenX, int screenY)
    {
        _reconnectingEdge = edge;
        _reconnectOriginal = new GraphConnection(edge.SourceId, edge.SourceHandleId, edge.TargetId, edge.TargetHandleId);

        // ReconnectTargetAt only returns a hit once PathFor(edge) has proved both endpoints
        // resolve, so the pinned end is guaranteed to resolve here too.
        _connectionSourceNode = Nodes[atEnd ? edge.SourceId : edge.TargetId]!;
        _connectionSourceHandle =
            (atEnd ? ResolveSourceHandle(edge) : ResolveTargetHandle(edge))
            ?? PerimeterGripFor(_connectionSourceNode, atEnd ? HandleKind.Source : HandleKind.Target);
        _connectionPinnedRole = atEnd ? HandleKind.Source : HandleKind.Target;
        _connectionSnap = null;
        _connectionFreeEnd = ScreenToGraph(screenX, screenY);
        _mode = InteractionMode.Reconnecting;

        // Mirrors BeginConnection: OnMouseUp's button guard must see the button that actually
        // armed this gesture, not whatever a previous gesture left behind.
        _gestureButton = MouseButton.Left;
        CaptureMouse();
        ApplyCursor(Options.Cursors.ConnectFree, HoveredHost);
    }

    private void CompleteReconnect()
    {
        var edge = _reconnectingEdge;
        var original = _reconnectOriginal;
        var pinnedNode = _connectionSourceNode;
        var pinnedHandle = _connectionSourceHandle;
        var snap = _connectionSnap;
        var role = _connectionPinnedRole;
        _reconnectingEdge = null;
        ResetConnectionState();

        if (edge is null || pinnedNode is null || pinnedHandle is null)
            return;

        if (snap is null)
        {
            ApplyConnection(edge, original);
            return;
        }

        // Same shape as CompleteConnection: normalise so source/target and their handle ids stay
        // consistent regardless of which end this drag actually grabbed, then gate the mutation on
        // the same validation hook a brand-new connection is subject to — it is honoured for
        // line-tinting during the drag, but the commit must not silently skip it.
        var proposed = Normalise(pinnedNode, pinnedHandle, role, snap.Value.Node, snap.Value.Handle);
        if (Options.Interaction.IsValidConnection is { } predicate && !predicate(proposed))
        {
            ApplyConnection(edge, original);
            return;
        }

        // Raised BEFORE the mutation, mirroring ConnectionCreating: a handler reading
        // args.Edge.TargetId to decide its veto must see the value the edge still has, and a veto
        // must prevent the repoint outright rather than mutate and revert — which would fire
        // OnEdgeChanged twice (cache eviction, PruneSelection, PruneHover) for a gesture that
        // officially never happened. Nothing mutates the edge during the gesture, so there is
        // nothing to revert here.
        var args = new GraphEdgeReconnectEventArgs(edge, original, proposed);
        EdgeReconnecting?.Invoke(this, args);
        if (args.Cancel)
            return;

        ApplyConnection(edge, proposed);

        // A fresh instance for the post-phase, as Deleted gets: handing back the args the veto ran
        // on lets a Reconnected handler set Cancel on a mutation that has already happened, where it
        // means nothing and reads as though it might.
        EdgeReconnected?.Invoke(this, new GraphEdgeReconnectEventArgs(edge, original, proposed));
    }

    private void CancelReconnect()
    {
        if (_reconnectingEdge is { } edge)
            ApplyConnection(edge, _reconnectOriginal);

        _reconnectingEdge = null;
        ResetConnectionState();
    }

    /// <summary>
    /// Writes all four fields from a resolved connection, not just the loose end — the pinned end's
    /// values already match what the edge carries, so re-writing them is a no-op under each
    /// setter's own equality guard. Handle ids come from the actual resolved <see cref="GraphHandle"/>
    /// objects via <see cref="Normalise"/>, never from a possibly-stale id string, so a repoint
    /// never leaves a handle id pointing at a handle the new node doesn't have.
    /// </summary>
    private static void ApplyConnection(GraphEdge edge, GraphConnection connection)
    {
        edge.SourceId = connection.SourceId;
        edge.SourceHandleId = connection.SourceHandleId;
        edge.TargetId = connection.TargetId;
        edge.TargetHandleId = connection.TargetHandleId;
    }
}
