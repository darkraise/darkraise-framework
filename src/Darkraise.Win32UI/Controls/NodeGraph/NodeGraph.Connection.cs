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

    private bool _connectionSnapIsValid;

    private bool _connectionMoved;

    /// <summary>
    /// Which end of the edge the pinned handle stands for. A Source or Target handle says so itself,
    /// a <see cref="HandleKind.Both"/> handle does not, and a reconnect pins whichever end the drag
    /// did not grab — so the role is fixed when the gesture starts rather than read off the handle,
    /// or reconnecting the source end of a Both-to-Both edge would flip the edge round.
    /// </summary>
    private HandleKind _connectionPinnedRole = HandleKind.Source;

    private HandleKind WantedCounterKind => _connectionPinnedRole == HandleKind.Target ? HandleKind.Source : HandleKind.Target;

    /// <summary>A Both handle stands in for either kind wherever a search wants one.</summary>
    private static bool Serves(GraphHandle handle, HandleKind wanted) => handle.Kind == HandleKind.Both || handle.Kind == wanted;

    public event EventHandler<GraphConnectionEventArgs>? ConnectionCreating;

    public event EventHandler<GraphConnectionEventArgs>? ConnectionCreated;

    /// <summary>
    /// A drag-to-connect from a source end was released, after moving past the drag threshold, over no visible node
    /// and no handle that takes it. Raised after the gesture has ended, so a handler can open a picker at the drop
    /// point and add the node and the edge itself. A click on a handle without dragging, a drag pinned at a target
    /// end, a drop a target refuses, and Escape raise nothing.
    /// </summary>
    public event EventHandler<GraphConnectionDroppedEventArgs>? ConnectionDropped;

    internal bool IsConnecting => _mode == InteractionMode.Connecting;

    internal bool IsConnectingForTests => IsConnecting;

    internal void CancelConnectionForTests() => CancelConnection();

    internal GraphPoint ConnectionFreeEndForTests => _connectionFreeEnd;

    internal (GraphNode Node, GraphHandle Handle)? ConnectionSnapTargetForTests => _connectionSnap;

    /// <summary>The node a drop would land on right now, or null. Distinct from
    /// <see cref="IsConnecting"/>, which is true of the GRAPH for the length of a drag and so cannot
    /// tell one node from another.</summary>
    internal GraphNode? ConnectionSnapNode => _connectionSnap?.Node;

    internal bool ConnectionSnapIsValidForTests => _connectionSnapIsValid;

    internal void BeginConnectionForTests(GraphNode node, GraphHandle handle, int screenX, int screenY) =>
        BeginConnection(node, handle, screenX, screenY);

    /// <summary>Test seam: drag the free end, which is what resolves the drop target.</summary>
    internal void UpdateConnectionForTests(int screenX, int screenY)
    {
        // The router records the pointer before dispatching a move, and the cursor restored on drop
        // is resolved from it; a seam that skipped that would restore for wherever the pointer last
        // really was.
        TrackAutoPan(screenX, screenY);
        UpdateConnection(screenX, screenY);
    }

    private void BeginConnection(GraphNode node, GraphHandle handle, int screenX, int screenY)
    {
        _connectionSourceNode = node;
        _connectionSourceHandle = handle;
        _connectionPinnedRole = handle.Kind == HandleKind.Target ? HandleKind.Target : HandleKind.Source;
        _connectionSnap = null;
        _connectionFreeEnd = ScreenToGraph(screenX, screenY);
        _pressX = screenX;
        _pressY = screenY;
        _connectionMoved = false;
        _mode = InteractionMode.Connecting;

        // Every entry path (canvas press, host press) starts a connection on the left button only,
        // but OnHostPressed reaches here before it assigns _gestureButton itself — so without this,
        // a stale value from an earlier gesture (e.g. Middle from a prior pan) would make the
        // OnMouseUp guard reject the legitimate left release.
        _gestureButton = MouseButton.Left;
        CaptureMouse();

        // Under OnHover visibility every host paints its handles for the length of the drag, so
        // they all need a repaint now, not on the first move.
        Invalidate();
        ApplyCursor(Options.Cursors.ConnectFree, HostFor(node));
    }

    private void UpdateConnection(int screenX, int screenY)
    {
        _connectionMoved |= ExceedsDragThreshold(screenX, screenY);
        _connectionFreeEnd = ScreenToGraph(screenX, screenY);
        _connectionSnap = FindSnapTarget(_connectionFreeEnd);
        _connectionSnapIsValid = _connectionSnap is { } candidate && UserHookAccepts(candidate);
        if (_connectionSnap is { } snap)
            _connectionFreeEnd = HandlePosition(snap.Node, snap.Handle);

        ApplyCursor(ConnectionCursor, _connectionSnap is { } target ? HostFor(target.Node) : null);
        Invalidate();
    }

    /// <summary>What the pending line's free end is over, as a cursor: nothing, a target the drop will take, or one the consumer's hook refuses.</summary>
    private GraphCursor ConnectionCursor =>
        _connectionSnap is null ? Options.Cursors.ConnectFree
        : _connectionSnapIsValid ? Options.Cursors.ConnectValid
        : Options.Cursors.ConnectInvalid;

    /// <summary>
    /// Run the user's <see cref="GraphInteractionOptions.IsValidConnection"/> against a structurally valid snap target,
    /// per move, so the pending line can tint invalid targets before the drop silently fails.
    /// </summary>
    private bool UserHookAccepts((GraphNode Node, GraphHandle Handle) candidate)
    {
        // Resolved before the no-predicate exit below: an unresolvable source means there is no
        // connection to offer regardless of whether a consumer installed a hook, and without this
        // ordering the pending line tinted "valid" for a drop CompleteConnection would then abandon.
        if (_connectionSourceNode is null || _connectionSourceHandle is null)
            return false;
        if (ResolvePinnedHandle(_connectionSourceNode, _connectionSourceHandle, candidate.Node) is not { } sourceHandle)
            return false;
        if (Options.Interaction.IsValidConnection is not { } predicate)
            return true;

        return predicate(Normalise(_connectionSourceNode, sourceHandle, _connectionPinnedRole, candidate.Node, candidate.Handle));
    }

    /// <summary>
    /// The pending line the user sees while dragging and the edge <see cref="CompleteConnection"/>
    /// commits have to agree on what a body-started end resolves to, or a consumer's
    /// <see cref="GraphInteractionOptions.IsValidConnection"/> hook is handed one handle id while tinting the line and a
    /// different one at the drop — accepting or rejecting a shape it never actually saw twice.
    /// </summary>
    private GraphHandle? ResolvePinnedHandle(GraphNode node, GraphHandle handle, GraphNode peer) =>
        IsSyntheticPerimeterHandle(handle) && node.EdgeAttachment == EdgeAttachment.Fixed
            ? NearestHandleToward(node, NodeCentre(peer), _connectionPinnedRole)
            : handle;

    /// <summary>An edge always runs source -> target regardless of which end the drag started from.</summary>
    private static GraphConnection Normalise(
        GraphNode grabbed,
        GraphHandle grabbedHandle,
        HandleKind grabbedRole,
        GraphNode other,
        GraphHandle otherHandle
    )
    {
        var (fromNode, fromHandle, toNode, toHandle) =
            grabbedRole == HandleKind.Source
                ? (grabbed, grabbedHandle, other, otherHandle)
                : (other, otherHandle, grabbed, grabbedHandle);

        // A perimeter end has no handle to record: its grips and synthetic handles are not in the
        // node's collection, and the endpoint is recomputed from the outline on every route. Done
        // here so the validation hook, a new connection and a reconnect all see the same shape.
        return new GraphConnection(
            fromNode.Id,
            fromNode.EdgeAttachment == EdgeAttachment.Perimeter ? null : fromHandle.Id,
            toNode.Id,
            toNode.EdgeAttachment == EdgeAttachment.Perimeter ? null : toHandle.Id
        );
    }

    /// <summary>
    /// The nearest valid counter-handle within the connection radius. Failing that, under
    /// <see cref="GraphConnectMode.Ports"/>, the node under the pointer takes the drop on the handle
    /// facing the pinned end: a user releasing in the middle of a card is pointing at the card, and
    /// the edge should enter it from the side it arrives on rather than the side nearest the pointer.
    /// </summary>
    private (GraphNode Node, GraphHandle Handle)? FindSnapTarget(GraphPoint p)
    {
        if (_connectionSourceNode is null || _connectionSourceHandle is null)
            return null;

        if (_mode == InteractionMode.Reconnecting && ReconnectDropTarget(p) is { } drop)
            return drop;

        var wanted = WantedCounterKind;
        (GraphNode Node, GraphHandle Handle)? best = null;
        float bestDistanceSquared = ConnectionRadius * ConnectionRadius;

        // Topmost-first. A whole-body drop target makes stacking visible in a way four small handles
        // never did: two overlapping nodes both contain the point, and the one the user sees on top
        // has to be the one that takes the drop.
        foreach (var node in TopmostFirst())
        {
            if (!node.Visible || !node.Connectable)
                continue;

            // A perimeter node is a drop target across its whole box: the edge will meet its outline
            // wherever the source lies, so there is no single handle to aim for. Under a body-connect
            // mode a fixed node is one too — the user aimed at the node, not at a port — but it does
            // have handles, so it resolves to the nearest one rather than to a synthetic grip.
            if (WholeBodyTarget(node))
            {
                if (!InsideNode(node, p) || ReferenceEquals(node, _connectionSourceNode))
                    continue;

                // Either kind of start can land here: the counter-handle takes the opposite kind so
                // Normalise orients the edge, exactly as a fixed counter-handle would.
                if (node.EdgeAttachment == EdgeAttachment.Perimeter)
                    return (node, PerimeterGripFor(node, wanted));

                // A fixed node records a real handle id, so resolution at render time finds one.
                // Aim at the drag point rather than the node centre: the user is pointing somewhere.
                if (NearestHandleToward(node, p, wanted) is { } nearest)
                    return (node, nearest);

                continue;
            }

            foreach (var handle in node.Handles)
            {
                if (!handle.Connectable || !IsStructurallyValid(node, handle))
                    continue;

                var centre = HandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                float distanceSquared = dx * dx + dy * dy;
                // Strictly nearer, not merely as near: iteration is topmost-first, so keeping the
                // first of two equidistant handles keeps the one painted on top.
                if (distanceSquared < bestDistanceSquared)
                {
                    bestDistanceSquared = distanceSquared;
                    best = (node, handle);
                }
            }
        }

        if (best is not null)
            return best;

        // No port in reach. A Ports-mode body still takes the drop, on the handle nearest the PINNED
        // end rather than the pointer, so the edge enters the side facing where it came from.
        // Topmost-first again, for the reason above; a node with no handle of the wanted kind lets
        // the drop fall through to whatever lies under it, as the whole-body branch does.
        var origin = HandlePosition(_connectionSourceNode, _connectionSourceHandle);
        foreach (var node in TopmostFirst())
        {
            if (!node.Visible || !node.Connectable || WholeBodyTarget(node))
                continue;
            if (ReferenceEquals(node, _connectionSourceNode) || !InsideNode(node, p))
                continue;
            if (NearestHandleToward(node, origin, wanted) is { } facing)
                return (node, facing);
        }

        return null;
    }

    /// <summary>
    /// The opt-in drop for a reconnect. With no <see cref="GraphInteractionOptions.ReconnectDropRadius"/>, the topmost
    /// <see cref="GraphNode.AcceptsReconnect"/> node under the pointer. With one, the opted-in node with the nearest
    /// centre among those under the pointer or within reach: dots are small enough to overlap at their edges, and the
    /// one the pointer is nearest is the one the user is aiming at. A node that has not opted in is never considered here
    /// and falls through to the ordinary snap, so a graph that opts nothing in behaves as before.
    /// </summary>
    private (GraphNode Node, GraphHandle Handle)? ReconnectDropTarget(GraphPoint p)
    {
        bool hasReach = Options.Interaction.ReconnectDropRadius > 0f;
        float reach = Options.Interaction.ReconnectDropRadius / Viewport.Zoom;
        var wanted = WantedCounterKind;
        (GraphNode Node, GraphHandle Handle)? best = null;
        float bestDistanceSquared = float.PositiveInfinity;

        foreach (var node in TopmostFirst())
        {
            if (!node.Visible || !node.AcceptsReconnect)
                continue;
            if (ReferenceEquals(node, _connectionSourceNode) && !Options.Interaction.AllowSelfReconnect)
                continue;

            bool inside = InsideNode(node, p);
            if (!inside && !hasReach)
                continue;

            var centre = NodeCentre(node);
            float dx = p.X - centre.X;
            float dy = p.Y - centre.Y;
            float distanceSquared = dx * dx + dy * dy;
            if (!inside)
            {
                float limit = MathF.Max(MathF.Min(node.EffectiveWidth, node.EffectiveHeight) / 2f, reach);
                if (distanceSquared > limit * limit)
                    continue;
            }

            var handle =
                node.EdgeAttachment == EdgeAttachment.Perimeter
                    ? PerimeterGripFor(node, wanted)
                    : NearestHandleToward(node, p, wanted);
            if (handle is null)
                continue;
            if (!hasReach)
                return (node, handle);

            // Strictly nearer, so of two equidistant centres the topmost keeps the drop.
            if (distanceSquared < bestDistanceSquared)
            {
                bestDistanceSquared = distanceSquared;
                best = (node, handle);
            }
        }

        return best;
    }

    private bool WholeBodyTarget(GraphNode node) =>
        node.EdgeAttachment == EdgeAttachment.Perimeter || EffectiveConnectMode(node) != GraphConnectMode.Ports;

    /// <summary>
    /// The node's connectable handle of the wanted kind closest to a point. A body-connect drop has
    /// no port to aim for, and a synthetic perimeter grip recorded against a fixed node resolves to
    /// nothing at render time — so both ends of such a connection resolve through here instead.
    /// </summary>
    private GraphHandle? NearestHandleToward(GraphNode node, GraphPoint aim, HandleKind kind)
    {
        GraphHandle? best = null;
        float bestDistanceSquared = float.PositiveInfinity;

        foreach (var handle in node.Handles)
        {
            if (!handle.Connectable || !Serves(handle, kind))
                continue;

            var centre = HandlePosition(node, handle);
            float dx = aim.X - centre.X;
            float dy = aim.Y - centre.Y;
            float distanceSquared = dx * dx + dy * dy;
            if (distanceSquared < bestDistanceSquared)
            {
                bestDistanceSquared = distanceSquared;
                best = handle;
            }
        }

        return best;
    }

    /// <summary>Strict mode: an end must serve the kind opposite the pinned end's role, and never sit on the same node.</summary>
    private bool IsStructurallyValid(GraphNode candidateNode, GraphHandle candidateHandle)
    {
        if (_connectionSourceNode is null || _connectionSourceHandle is null)
            return false;
        if (ReferenceEquals(candidateNode, _connectionSourceNode))
            return false;
        return Serves(candidateHandle, WantedCounterKind);
    }

    private void CompleteConnection()
    {
        var source = _connectionSourceNode;
        var sourceHandle = _connectionSourceHandle;
        var snap = _connectionSnap;
        var role = _connectionPinnedRole;
        var freeEnd = _connectionFreeEnd;
        var moved = _connectionMoved;
        ResetConnectionState();

        if (source is null || sourceHandle is null)
            return;

        if (snap is null)
        {
            // A source end dragged onto bare canvas reads as "wire this to something new"; a target end has no node
            // to wire from, and a click or a release over a node is not a request for a new one.
            if (
                role == HandleKind.Source
                && moved
                && !AnyVisibleNodeAt(freeEnd)
                && TryResolveDroppedHandle(source, sourceHandle, freeEnd, out var handleId)
            )
                ConnectionDropped?.Invoke(this, new GraphConnectionDroppedEventArgs(source, handleId, freeEnd));
            return;
        }

        // Abandon outright when the pinned end has no real handle to resolve to — a dead edge is
        // worse than no edge.
        if (ResolvePinnedHandle(source, sourceHandle, snap.Value.Node) is not { } resolvedSource)
            return;

        var connection = Normalise(source, resolvedSource, role, snap.Value.Node, snap.Value.Handle);
        if (Options.Interaction.IsValidConnection is { } predicate && !predicate(connection))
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

    /// <summary>
    /// The handle id an edge from this source end would record, resolved the way a real drop resolves it. False when a
    /// body-started end of a fixed node has no source handle to resolve to, the case a real drop abandons.
    /// </summary>
    private bool TryResolveDroppedHandle(GraphNode node, GraphHandle handle, GraphPoint dropPoint, out string? handleId)
    {
        handleId = null;
        if (node.EdgeAttachment == EdgeAttachment.Perimeter)
            return true;
        if (!IsSyntheticPerimeterHandle(handle))
        {
            handleId = handle.Id;
            return true;
        }
        handleId = NearestHandleToward(node, dropPoint, HandleKind.Source)?.Id;
        return handleId is not null;
    }

    private bool AnyVisibleNodeAt(GraphPoint point)
    {
        foreach (var node in Nodes)
        {
            if (!node.Visible)
                continue;
            var bounds = VisualBounds(node);
            if (point.X >= bounds.X && point.X <= bounds.Right && point.Y >= bounds.Y && point.Y <= bounds.Bottom)
                return true;
        }
        return false;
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
        _connectionPinnedRole = HandleKind.Source;
        _connectionSnap = null;
        _connectionSnapIsValid = false;
        _connectionMoved = false;
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
        Invalidate();
    }
}
