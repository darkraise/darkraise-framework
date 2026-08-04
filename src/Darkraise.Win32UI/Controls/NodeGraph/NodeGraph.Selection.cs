namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private readonly List<GraphNode> _selectedNodes = [];

    private readonly List<GraphEdge> _selectedEdges = [];

    public IReadOnlyList<GraphNode> SelectedNodes => _selectedNodes;

    public IReadOnlyList<GraphEdge> SelectedEdges => _selectedEdges;

    public event EventHandler<EventArgs>? SelectionChanged;

    public void SelectNode(GraphNode node, bool additive = false)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!node.Selectable)
        {
            if (!additive)
                ClearSelection();
            return;
        }

        bool changed;
        if (additive)
        {
            changed = true;
            if (_selectedNodes.Remove(node))
                node.Selected = false;
            else
            {
                _selectedNodes.Add(node);
                node.Selected = true;
            }
        }
        else
        {
            changed = _selectedNodes.Count != 1 || _selectedNodes[0] != node || _selectedEdges.Count > 0;
            DeselectAllCore();
            _selectedNodes.Add(node);
            node.Selected = true;
        }

        if (changed)
            RaiseSelectionChanged();
    }

    public void SelectEdge(GraphEdge edge, bool additive = false)
    {
        ArgumentNullException.ThrowIfNull(edge);

        bool changed;
        if (additive)
        {
            changed = true;
            if (_selectedEdges.Remove(edge))
                edge.Selected = false;
            else
            {
                _selectedEdges.Add(edge);
                edge.Selected = true;
            }
        }
        else
        {
            changed = _selectedEdges.Count != 1 || _selectedEdges[0] != edge || _selectedNodes.Count > 0;
            DeselectAllCore();
            _selectedEdges.Add(edge);
            edge.Selected = true;
        }

        if (changed)
            RaiseSelectionChanged();
    }

    public void ClearSelection()
    {
        if (_selectedNodes.Count == 0 && _selectedEdges.Count == 0)
            return;

        DeselectAllCore();
        RaiseSelectionChanged();
    }

    public void SelectAll()
    {
        // Counts alone are enough to detect "no change": neither list can hold a duplicate or an
        // ineligible entry (SelectNode/SelectEdge and this method both guard that), so matching the
        // target count means the sets already match member-for-member.
        bool changed = _selectedNodes.Count != Nodes.Count(static n => n.Selectable) || _selectedEdges.Count != Edges.Count;

        DeselectAllCore();
        foreach (var node in Nodes)
            if (node.Selectable)
            {
                node.Selected = true;
                _selectedNodes.Add(node);
            }

        foreach (var edge in Edges)
        {
            edge.Selected = true;
            _selectedEdges.Add(edge);
        }

        if (changed)
            RaiseSelectionChanged();
    }

    private void DeselectAllCore()
    {
        foreach (var node in _selectedNodes)
            node.Selected = false;
        foreach (var edge in _selectedEdges)
            edge.Selected = false;
        _selectedNodes.Clear();
        _selectedEdges.Clear();
    }

    private void RaiseSelectionChanged()
    {
        SyncNodeHostStyles();
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncNodeHostStyles()
    {
        foreach (var host in _hosts.Values)
            host.InvalidateBoxStyleForSelection();
    }

    /// <summary>
    /// Drop anything no longer in the graph from the selection. Removal happens through several
    /// paths — direct, cascade, replace — and a stale entry would keep a detached object alive
    /// and let Delete act on something already gone.
    /// </summary>
    private void PruneSelection()
    {
        // Deletion keeps the removed object alive for a future undo stack, so it can come back
        // through Nodes.Add/Edges.Add as the SAME instance. Clearing the flag here — not just
        // dropping it from the list — is what keeps that re-added instance from painting as
        // selected when nothing has re-selected it.
        int removed = _selectedNodes.RemoveAll(n =>
        {
            if (Nodes[n.Id] is { } current && ReferenceEquals(current, n))
                return false;
            n.Selected = false;
            return true;
        });
        removed += _selectedEdges.RemoveAll(e =>
        {
            if (Edges[e.Id] is { } current && ReferenceEquals(current, e))
                return false;
            e.Selected = false;
            return true;
        });
        if (removed > 0)
            RaiseSelectionChanged();
    }
}
