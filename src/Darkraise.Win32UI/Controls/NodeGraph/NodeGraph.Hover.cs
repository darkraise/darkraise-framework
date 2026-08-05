namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private GraphNode? _hoveredNode;
    private GraphEdge? _hoveredEdge;
    private (GraphNode Node, GraphHandle Handle)? _hoveredHandle;

    /// <summary>Raised when any of the hovered node, edge or handle changes. Never for a no-op move.</summary>
    public event EventHandler<EventArgs>? HoverChanged;

    internal GraphNode? HoveredNode => _hoveredNode;

    internal GraphEdge? HoveredEdge => _hoveredEdge;

    internal (GraphNode Node, GraphHandle Handle)? HoveredHandle => _hoveredHandle;

    /// <summary>
    /// Resolve what the pointer is over, in the same precedence the press path uses: a handle
    /// beats an edge, which beats a node. Raises at most once per real change, because it drives
    /// both repaints and toolbar lifetime and a per-move event would thrash both.
    /// </summary>
    internal void UpdateHover(int x, int y)
    {
        var handle = HandleAt(x, y);
        var edge = handle is null ? EdgeAt(x, y) : null;
        var node = handle?.Node ?? (edge is null ? NodeAt(x, y) : null);

        bool changed =
            !ReferenceEquals(node, _hoveredNode)
            || !ReferenceEquals(edge, _hoveredEdge)
            || !ReferenceEquals(handle?.Handle, _hoveredHandle?.Handle);

        if (!changed)
            return;

        var previousNode = _hoveredNode;
        _hoveredNode = node;
        _hoveredEdge = edge;
        _hoveredHandle = handle;
        RestyleHoverHosts(previousNode, node);
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The topmost visible node containing a screen point, or null.</summary>
    private GraphNode? NodeAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);
        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var node = Nodes[i];
            if (!node.Visible)
                continue;
            if (p.X >= node.X && p.X <= node.X + node.EffectiveWidth && p.Y >= node.Y && p.Y <= node.Y + node.EffectiveHeight)
                return node;
        }

        return null;
    }

    private void ClearHover()
    {
        if (_hoveredNode is null && _hoveredEdge is null && _hoveredHandle is null)
            return;

        var previousNode = _hoveredNode;
        _hoveredNode = null;
        _hoveredEdge = null;
        _hoveredHandle = null;
        RestyleHoverHosts(previousNode, null);
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Drop the hovered node, edge or handle if it no longer exists in the graph. Removal happens
    /// through several paths — direct, cascade, replace — and without this a hover computed before
    /// a delete would keep pointing at a detached object, with no <see cref="HoverChanged"/> to say
    /// so, until the next real mouse move recomputed it. The handle is checked independently of the
    /// node: the two are separate fields, so clearing a stale <see cref="_hoveredNode"/> does not by
    /// itself clear a stale <see cref="_hoveredHandle"/> that pointed at the same node.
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

        if (!changed)
            return;

        RestyleHoverHosts(previousNode, _hoveredNode);
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);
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
            HostFor(previousNode)?.InvalidateBoxStyleForSelection();
        if (currentNode is not null)
            HostFor(currentNode)?.InvalidateBoxStyleForSelection();
    }
}
