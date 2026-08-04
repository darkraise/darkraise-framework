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
        int removed = _selectedNodes.RemoveAll(n => Nodes[n.Id] is null || !ReferenceEquals(Nodes[n.Id], n));
        removed += _selectedEdges.RemoveAll(e => Edges[e.Id] is null || !ReferenceEquals(Edges[e.Id], e));
        if (removed > 0)
            RaiseSelectionChanged();
    }
}
