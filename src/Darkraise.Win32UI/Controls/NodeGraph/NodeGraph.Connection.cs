namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt(
        "edge-geometry constant, not themed UI chrome — xyflow's default snap distance for finding a counter-handle, in graph units"
    )]
    private const float ConnectionRadius = 20f;

    private GraphNode? _connectionSourceNode;

    private GraphHandle? _connectionSourceHandle;

    private GraphPoint _connectionFreeEnd;

    private (GraphNode Node, GraphHandle Handle)? _connectionSnap;

    public event EventHandler<GraphConnectionEventArgs>? ConnectionCreating;

    public event EventHandler<GraphConnectionEventArgs>? ConnectionCreated;

    internal bool IsConnectingForTests => _mode == InteractionMode.Connecting;

    internal (GraphNode Node, GraphHandle Handle)? ConnectionSnapTargetForTests => _connectionSnap;

    internal void BeginConnectionForTests(GraphNode node, GraphHandle handle, int screenX, int screenY) =>
        BeginConnection(node, handle, screenX, screenY);

    private void BeginConnection(GraphNode node, GraphHandle handle, int screenX, int screenY)
    {
        _connectionSourceNode = node;
        _connectionSourceHandle = handle;
        _connectionSnap = null;
        _connectionFreeEnd = ScreenToGraph(screenX, screenY);
        _mode = InteractionMode.Connecting;

        // Every entry path (canvas press, host press) starts a connection on the left button only,
        // but OnHostPressed reaches here before it assigns _gestureButton itself — so without this,
        // a stale value from an earlier gesture (e.g. Middle from a prior pan) would make the
        // OnMouseUp guard reject the legitimate left release.
        _gestureButton = MouseButton.Left;
        CaptureMouse();
    }

    private void UpdateConnection(int screenX, int screenY)
    {
        _connectionFreeEnd = ScreenToGraph(screenX, screenY);
        _connectionSnap = FindSnapTarget(_connectionFreeEnd);
        if (_connectionSnap is { } snap)
            _connectionFreeEnd = HandlePosition(snap.Node, snap.Handle);

        Invalidate();
    }

    /// <summary>The nearest valid counter-handle within the connection radius.</summary>
    private (GraphNode Node, GraphHandle Handle)? FindSnapTarget(GraphPoint p)
    {
        (GraphNode Node, GraphHandle Handle)? best = null;
        float bestDistanceSquared = ConnectionRadius * ConnectionRadius;

        foreach (var node in Nodes)
        {
            if (!node.Visible || !node.Connectable)
                continue;

            foreach (var handle in node.Handles)
            {
                if (!handle.Connectable || !IsStructurallyValid(node, handle))
                    continue;

                var centre = HandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                float distanceSquared = dx * dx + dy * dy;
                if (distanceSquared <= bestDistanceSquared)
                {
                    bestDistanceSquared = distanceSquared;
                    best = (node, handle);
                }
            }
        }

        return best;
    }

    /// <summary>Strict mode: source connects to target only, and never to the same node.</summary>
    private bool IsStructurallyValid(GraphNode candidateNode, GraphHandle candidateHandle)
    {
        if (_connectionSourceNode is null || _connectionSourceHandle is null)
            return false;
        if (ReferenceEquals(candidateNode, _connectionSourceNode))
            return false;
        return candidateHandle.Kind != _connectionSourceHandle.Kind;
    }

    private void CompleteConnection()
    {
        var source = _connectionSourceNode;
        var sourceHandle = _connectionSourceHandle;
        var snap = _connectionSnap;
        ResetConnectionState();

        if (source is null || sourceHandle is null || snap is null)
            return;

        // Normalise so the edge always runs source -> target regardless of drag direction.
        var (fromNode, fromHandle, toNode, toHandle) =
            sourceHandle.Kind == HandleKind.Source
                ? (source, sourceHandle, snap.Value.Node, snap.Value.Handle)
                : (snap.Value.Node, snap.Value.Handle, source, sourceHandle);

        var connection = new GraphConnection(fromNode.Id, fromHandle.Id, toNode.Id, toHandle.Id);
        if (IsValidConnection is { } predicate && !predicate(connection))
            return;

        var creating = new GraphConnectionEventArgs(connection);
        ConnectionCreating?.Invoke(this, creating);
        if (creating.Cancel)
            return;

        var edge = new GraphEdge
        {
            SourceId = connection.SourceId,
            TargetId = connection.TargetId,
            SourceHandleId = connection.SourceHandleId,
            TargetHandleId = connection.TargetHandleId,
        };
        Edges.Add(edge);
        ConnectionCreated?.Invoke(this, new GraphConnectionEventArgs(connection) { Edge = edge });
    }

    private void CancelConnection() => ResetConnectionState();

    /// <summary>
    /// Every exit path — a valid drop, a rejected drop (no snap, veto, cancel), or Escape — routes
    /// through here, so every one of them also repaints to clear whatever pending line the last
    /// <see cref="UpdateConnection"/> painted. The valid-drop path additionally repaints via
    /// <see cref="GraphEdgeCollection"/>'s own <c>Invalidate</c> once the edge is added, which is
    /// harmless: painting twice on that one path costs nothing a rejected drop doesn't already need.
    /// </summary>
    private void ResetConnectionState()
    {
        _connectionSourceNode = null;
        _connectionSourceHandle = null;
        _connectionSnap = null;
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
        Invalidate();
    }
}
