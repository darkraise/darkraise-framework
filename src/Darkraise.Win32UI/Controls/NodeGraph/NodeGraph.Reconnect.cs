namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private GraphEdge? _reconnectingEdge;

    /// <summary>True when the drag detached the edge's target end (the source end is pinned);
    /// false when it detached the source end.</summary>
    private bool _reconnectingDetachesTarget;

    private string _reconnectOriginalId = "";

    public event EventHandler<GraphEdgeReconnectEventArgs>? EdgeReconnecting;

    public event EventHandler<GraphEdgeReconnectEventArgs>? EdgeReconnected;

    /// <summary>
    /// The reconnectable edge whose source or target endpoint sits under a screen point, or null.
    /// Must be tested before <see cref="HandleAt"/> in <see cref="PressCanvas"/>: an edge endpoint
    /// sits at the same point as its node's connection handle, so this has to win the race or a
    /// grab on an edge end silently starts a fresh connection instead.
    /// </summary>
    internal (GraphEdge Edge, bool AtEnd)? ReconnectTargetAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);

        // Same ordering as EdgeAt: the selected pass first, since OnPaintContent draws every
        // selected edge over every unselected one regardless of list position.
        for (int i = Edges.Count - 1; i >= 0; i--)
            if (Edges[i].Selected && ReconnectHit(Edges[i], p) is { } hit)
                return hit;

        for (int i = Edges.Count - 1; i >= 0; i--)
            if (!Edges[i].Selected && ReconnectHit(Edges[i], p) is { } hit)
                return hit;

        return null;
    }

    private (GraphEdge Edge, bool AtEnd)? ReconnectHit(GraphEdge edge, GraphPoint p)
    {
        if (!edge.Reconnectable || PathFor(edge) is null)
            return null;

        var sourceHandle = ResolveSourceHandle(edge);
        var targetHandle = ResolveTargetHandle(edge);
        if (sourceHandle is null || targetHandle is null)
            return null;

        // PathFor already proved both endpoints resolve, so both nodes are guaranteed present.
        if (WithinHandleRadius(p, HandlePosition(Nodes[edge.TargetId]!, targetHandle)))
            return (edge, true);

        if (WithinHandleRadius(p, HandlePosition(Nodes[edge.SourceId]!, sourceHandle)))
            return (edge, false);

        return null;
    }

    /// <summary>Same radius the connection handles use, so grabbing an edge end feels identical.</summary>
    private static bool WithinHandleRadius(GraphPoint p, GraphPoint centre)
    {
        float dx = p.X - centre.X;
        float dy = p.Y - centre.Y;
        return dx * dx + dy * dy <= HandleHitRadius * HandleHitRadius;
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
        _reconnectingDetachesTarget = atEnd;
        _reconnectOriginalId = atEnd ? edge.TargetId : edge.SourceId;

        // ReconnectTargetAt only returns a hit once PathFor(edge) has proved both endpoints
        // resolve, so the pinned end is guaranteed to resolve here too.
        _connectionSourceNode = Nodes[atEnd ? edge.SourceId : edge.TargetId]!;
        _connectionSourceHandle = (atEnd ? ResolveSourceHandle(edge) : ResolveTargetHandle(edge))!;
        _connectionSnap = null;
        _connectionFreeEnd = ScreenToGraph(screenX, screenY);
        _mode = InteractionMode.Reconnecting;

        // Mirrors BeginConnection: OnMouseUp's button guard must see the button that actually
        // armed this gesture, not whatever a previous gesture left behind.
        _gestureButton = MouseButton.Left;
        CaptureMouse();
    }

    private void CompleteReconnect()
    {
        var edge = _reconnectingEdge;
        bool atEnd = _reconnectingDetachesTarget;
        string originalId = _reconnectOriginalId;
        var snap = _connectionSnap;
        _reconnectingEdge = null;
        ResetConnectionState();

        if (edge is null)
            return;

        if (snap is null)
        {
            RevertEndpoint(edge, atEnd, originalId);
            return;
        }

        var from = atEnd
            ? new GraphConnection(edge.SourceId, edge.SourceHandleId, originalId, edge.TargetHandleId)
            : new GraphConnection(originalId, edge.SourceHandleId, edge.TargetId, edge.TargetHandleId);

        if (atEnd)
            edge.TargetId = snap.Value.Node.Id;
        else
            edge.SourceId = snap.Value.Node.Id;

        var to = new GraphConnection(edge.SourceId, edge.SourceHandleId, edge.TargetId, edge.TargetHandleId);

        var args = new GraphEdgeReconnectEventArgs(edge, from, to);
        EdgeReconnecting?.Invoke(this, args);
        if (args.Cancel)
        {
            RevertEndpoint(edge, atEnd, originalId);
            return;
        }

        EdgeReconnected?.Invoke(this, args);
    }

    private void CancelReconnect()
    {
        if (_reconnectingEdge is { } edge)
            RevertEndpoint(edge, _reconnectingDetachesTarget, _reconnectOriginalId);

        _reconnectingEdge = null;
        ResetConnectionState();
    }

    private static void RevertEndpoint(GraphEdge edge, bool atEnd, string originalId)
    {
        if (atEnd)
            edge.TargetId = originalId;
        else
            edge.SourceId = originalId;
    }
}
