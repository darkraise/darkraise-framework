namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private GraphNode? _hoveredNode;
    private GraphEdge? _hoveredEdge;
    private (GraphNode Node, GraphHandle Handle)? _hoveredHandle;

    /// <summary>Raised when any of the hovered node, edge or handle changes. Never for a no-op move.</summary>
    public event EventHandler<EventArgs>? HoverChanged;

    /// <summary>The node under the pointer, or null. Read it from <see cref="HoverChanged"/>.</summary>
    public GraphNode? HoveredNode => _hoveredNode;

    /// <summary>The edge under the pointer, or null when a node claimed the point or it was blank.</summary>
    public GraphEdge? HoveredEdge => _hoveredEdge;

    internal (GraphNode Node, GraphHandle Handle)? HoveredHandle => _hoveredHandle;

    private GraphNode? _hoveredConnectNode;

    /// <summary>
    /// The node whose connect affordance the pointer is inside, if any. Distinct from the hovered
    /// node: the pointer is over the node either way, and only the affordance changes what a press
    /// there would do.
    /// </summary>
    internal GraphNode? HoveredConnectNode => _hoveredConnectNode;

    /// <summary>
    /// The overlay child under the pointer, if any. Resolved before graph objects because chrome
    /// paints above them: a pointer over a toolbar is over the toolbar, not over the node behind
    /// it. This is what lets a toolbar survive the pointer leaving its node — see SyncNodeToolbars.
    /// </summary>
    internal Control? HoveredOverlayControl { get; private set; }

    /// <summary>
    /// Topmost visible overlay child containing a canvas-local point. Walks in reverse so the
    /// last-added child wins, matching how HitTestEngine picks among siblings.
    /// </summary>
    private Control? OverlayChildAt(int x, int y)
    {
        var children = Overlay.Children;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var child = children[i];
            if (!child.Visible)
                continue;

            // An object toolbar floats ToolbarGap above the thing it belongs to, so a pointer
            // travelling from the object to the toolbar must cross a strip that is over neither.
            // A move sampled there would resolve to nothing and dispose the toolbar mid-reach —
            // and at a normal pointer speed moves land every couple of pixels, so the strip is
            // hit almost every time. Counting it as part of the toolbar is what makes the spec's
            // "over the object or its toolbar" rule survive the reach it exists to protect.
            int reach = child is GraphObjectToolbar ? ToolbarGap : 0;
            if (x >= child.X && x < child.X + child.Width && y >= child.Y && y < child.Y + child.Height + reach)
                return child;
        }

        return null;
    }

    /// <summary>What the pointer is over, in one shot: the fields <see cref="UpdateHover"/> compares and the cursor resolution reads.</summary>
    private readonly record struct HoverTargets(
        Control? OverlayChild,
        (GraphNode Node, GraphHandle Handle)? Handle,
        GraphEdge? Edge,
        GraphNode? Node,
        GraphNode? Connect
    );

    /// <summary>
    /// Resolve what the pointer is over, in the same precedence the press path uses: overlay chrome
    /// beats a handle, which beats an edge, which beats a node.
    /// </summary>
    private HoverTargets ResolveHoverTargets(int x, int y)
    {
        var overlayChild = OverlayChildAt(x, y);
        var handle = overlayChild is null ? HandleAt(x, y) : null;
        var edge = overlayChild is null && handle is null ? EdgeAt(x, y) : null;
        var node = overlayChild is null && handle is null && edge is null ? NodeAt(x, y) : handle?.Node;

        // Resolved from the node the pointer is already over rather than by its own scan, for the
        // same reason the press path scopes it: a large node's disc under a small node stacked on it
        // must not claim the pointer.
        var connect =
            node is not null && overlayChild is null && handle is null && ConnectAffordanceAt(node, x, y) is not null
                ? node
                : null;

        return new HoverTargets(overlayChild, handle, edge, node, connect);
    }

    /// <summary>
    /// Track the idle pointer. Raises at most once per real change, because it drives both repaints
    /// and toolbar lifetime and a per-move event would thrash both. The cursor, by contrast, is
    /// written on every move: the grips that decide it sit inside the hovered objects, so the
    /// pointer crosses one without any of them changing.
    /// </summary>
    internal void UpdateHover(int x, int y)
    {
        // Recorded here as well as by the auto-pan tracker, so a gesture that ends without a further
        // move (a click) restores the cursor for where the pointer actually is.
        _lastPointerX = x;
        _lastPointerY = y;

        var targets = ApplyHoverCursor(x, y);

        bool changed =
            !ReferenceEquals(targets.OverlayChild, HoveredOverlayControl)
            || !ReferenceEquals(targets.Node, _hoveredNode)
            || !ReferenceEquals(targets.Edge, _hoveredEdge)
            || !ReferenceEquals(targets.Handle?.Handle, _hoveredHandle?.Handle)
            || !ReferenceEquals(targets.Connect, _hoveredConnectNode);

        if (!changed)
            return;

        var previousNode = _hoveredNode;
        HoveredOverlayControl = targets.OverlayChild;
        _hoveredNode = targets.Node;
        _hoveredEdge = targets.Edge;
        _hoveredHandle = targets.Handle;
        _hoveredConnectNode = targets.Connect;
        RestyleHoverHosts(previousNode, targets.Node);
        SyncNodeToolbars();
        SyncEdgeToolbars();
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The topmost visible node whose visual bounds contain a screen point, or null. Resolved
    /// through the HOSTS in reverse child order rather than the model list, because that is the
    /// order both the renderer and HitTestEngine use: hosts are appended as they are materialised,
    /// so after an insert into <see cref="Nodes"/> at any position but the end, or a same-id
    /// replace, the model order and the child order disagree, and reading the model here made hover
    /// highlight one node while a click selected the one visibly on top of it. <see cref="EdgeAt"/>
    /// keeps the edge side honest the same way, by testing the pass that paints last first.
    /// </summary>
    internal GraphNode? NodeAtForTests(float screenX, float screenY) => NodeAt(screenX, screenY);

    private GraphNode? NodeAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);
        for (int i = Children.Count - 1; i >= 0; i--)
        {
            if (Children[i] is not GraphNodeHost host)
                continue;

            var node = host.Node;
            if (!node.Visible)
                continue;
            var bounds = VisualBounds(node);
            if (p.X >= bounds.X && p.X <= bounds.Right && p.Y >= bounds.Y && p.Y <= bounds.Bottom)
                return node;
        }

        return null;
    }

    private void ClearHover()
    {
        // Ahead of the early return: a grip or an annotation band sets a cursor without hovering
        // any object, so the pointer can leave with every field null and the cursor still set.
        ApplyCursor(Options.Cursors.Idle, null);

        if (
            _hoveredNode is null
            && _hoveredEdge is null
            && _hoveredHandle is null
            && _hoveredConnectNode is null
            && HoveredOverlayControl is null
        )
            return;

        var previousNode = _hoveredNode;
        HoveredOverlayControl = null;
        _hoveredNode = null;
        _hoveredEdge = null;
        _hoveredHandle = null;
        _hoveredConnectNode = null;
        RestyleHoverHosts(previousNode, null);

        // The same two calls UpdateHover makes on every real change. Without them a toolbar shown
        // for a hovered-but-unselected object outlives the pointer leaving the canvas, and re-entry
        // over blank canvas resolves all-null to all-null — no change, no sync, permanent ghost.
        SyncNodeToolbars();
        SyncEdgeToolbars();
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Drop the hovered node, edge, handle or connect affordance if it no longer exists in the
    /// graph. Removal happens through several paths — direct, cascade, replace — and without this a
    /// hover computed before a delete would keep pointing at a detached object, with no
    /// <see cref="HoverChanged"/> to say so, until the next real mouse move recomputed it. Each
    /// field is checked independently: they are separate fields, so clearing a stale
    /// <see cref="_hoveredNode"/> does not by itself clear a stale <see cref="_hoveredHandle"/> or
    /// <see cref="_hoveredConnectNode"/> that pointed at the same node.
    /// </summary>
    private void PruneHover()
    {
        var previousNode = _hoveredNode;
        bool changed = false;

        if (_hoveredNode is { } node && (Nodes[node.Id] is not { } currentNode || !ReferenceEquals(currentNode, node)))
        {
            _hoveredNode = null;
            changed = true;
        }

        if (_hoveredEdge is { } edge && (Edges[edge.Id] is not { } currentEdge || !ReferenceEquals(currentEdge, edge)))
        {
            _hoveredEdge = null;
            changed = true;
        }

        if (
            _hoveredHandle is { } handle
            && (Nodes[handle.Node.Id] is not { } handleNode || !ReferenceEquals(handleNode, handle.Node))
        )
        {
            _hoveredHandle = null;
            changed = true;
        }

        if (
            _hoveredConnectNode is { } connectNode
            && (Nodes[connectNode.Id] is not { } currentConnectNode || !ReferenceEquals(currentConnectNode, connectNode))
        )
        {
            _hoveredConnectNode = null;
            changed = true;
        }

        if (HoveredOverlayControl is { } overlayControl && IsOrphanedToolbar(overlayControl))
        {
            HoveredOverlayControl = null;
            changed = true;
        }

        if (!changed)
            return;

        RestyleHoverHosts(previousNode, _hoveredNode);

        // The same syncs UpdateHover and ClearHover run. Without them a toolbar shown for a
        // hovered-but-unselected object outlives the object itself: ClearHover early-returns now
        // that hover is already null, a move over blank canvas resolves all-null to all-null and
        // reports no change, and re-anchoring skips ids that no longer resolve — so the ghost
        // never even moves with the viewport.
        SyncNodeToolbars();
        SyncEdgeToolbars();
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);

        // Idle outright, not a re-resolve: a prune runs while the graph is still mid-way through
        // forgetting the object, so NodeAt and HandleAt still answer with the node that just went
        // and RestoreCursor would put its cursor straight back. The next real move re-resolves.
        ApplyCursor(Options.Cursors.Idle, null);
    }

    /// <summary>
    /// True when <paramref name="control"/> is a node or edge toolbar whose object has left the
    /// graph. <see cref="SyncNodeToolbars"/> and <see cref="SyncEdgeToolbars"/> only prune such
    /// orphans when they next run (a selection change or a real mouse move) — this keeps
    /// <see cref="HoveredOverlayControl"/> from pointing at that stale toolbar in the meantime, the
    /// same way the node/edge/handle checks above do for theirs.
    /// </summary>
    private bool IsOrphanedToolbar(Control control)
    {
        foreach (var (nodeId, toolbar) in _nodeToolbars)
            if (ReferenceEquals(toolbar, control))
                return Nodes[nodeId] is null;

        foreach (var (edgeId, toolbar) in _edgeToolbars)
            if (ReferenceEquals(toolbar, control))
                return Edges[edgeId] is null;

        return false;
    }

    /// <summary>
    /// Restyle only the hosts whose hover state actually changed, rather than every host in the
    /// graph. A hovered edge or handle has no host of its own to restyle beyond the owning node's
    /// host, which <see cref="UpdateHover"/> already tracks as <see cref="_hoveredNode"/>.
    /// </summary>
    private void RestyleHoverHosts(GraphNode? previousNode, GraphNode? currentNode)
    {
        if (ReferenceEquals(previousNode, currentNode))
            return;

        if (previousNode is not null)
        {
            previousNode.Hovered = false;
            HostFor(previousNode)?.InvalidateBoxStyleForSelection();
        }

        if (currentNode is not null)
        {
            currentNode.Hovered = true;
            HostFor(currentNode)?.InvalidateBoxStyleForSelection();
        }
    }
}
