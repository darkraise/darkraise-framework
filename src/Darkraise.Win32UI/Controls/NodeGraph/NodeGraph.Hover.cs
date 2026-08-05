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

        _hoveredNode = node;
        _hoveredEdge = edge;
        _hoveredHandle = handle;
        SyncNodeHostStyles();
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

        _hoveredNode = null;
        _hoveredEdge = null;
        _hoveredHandle = null;
        SyncNodeHostStyles();
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }
}
