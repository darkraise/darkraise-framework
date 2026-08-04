namespace Darkraise.Win32UI.Controls;

/// <summary>
/// An interactive node-graph canvas. Nodes are hosted as real child controls positioned from
/// float graph coordinates; edges are painted by the canvas itself.
/// </summary>
public partial class NodeGraph : ContainerControl
{
    public NodeGraph()
    {
        UsesBoxModel = true;
        Focusable = true;
        Nodes = new GraphNodeCollection(this);
        Edges = new GraphEdgeCollection(this);
    }

    public GraphNodeCollection Nodes { get; }

    public GraphEdgeCollection Edges { get; }

    private readonly Dictionary<string, GraphNodeHost> _hosts = [];

    internal GraphNodeHost? HostFor(GraphNode node) => _hosts.GetValueOrDefault(node.Id);

    internal void OnNodeAdded(GraphNode node)
    {
        var host = new GraphNodeHost(node);
        _hosts[node.Id] = host;
        Add(host);
        host.SyncBounds(this);
        Invalidate();
    }

    internal void OnNodeRemoved(GraphNode node)
    {
        for (int i = Edges.Count - 1; i >= 0; i--)
        {
            var edge = Edges[i];
            if (edge.SourceId == node.Id || edge.TargetId == node.Id)
                Edges.RemoveAt(i);
        }

        if (_hosts.Remove(node.Id, out var host))
        {
            Remove(host);
            host.Dispose();
        }

        Invalidate();
    }

    internal void OnEdgeChanged(GraphEdge edge) => Invalidate();

    /// <summary>A node object was swapped for another carrying the same id. Its edges survive.</summary>
    internal void OnNodeReplaced(GraphNode oldNode, GraphNode newNode)
    {
        if (_hosts.Remove(oldNode.Id, out var oldHost))
        {
            Remove(oldHost);
            oldHost.Dispose();
        }

        var host = new GraphNodeHost(newNode);
        _hosts[newNode.Id] = host;
        Add(host);
        host.SyncBounds(this);
        Invalidate();
    }

    /// <summary>
    /// Node hosts are positioned from the model, not by a layout manager. The inherited
    /// container layout fills every child to the slot origin, which would pin every host to
    /// (0, 0) on each Add or Remove.
    /// </summary>
    public override void PerformLayout() => SyncNodeHostBounds();

    private void SyncNodeHostBounds()
    {
        foreach (var host in _hosts.Values)
            host.SyncBounds(this);
    }

    private void SyncNodeHostBounds(GraphNode node)
    {
        if (_hosts.TryGetValue(node.Id, out var host))
            host.SyncBounds(this);
    }

    private void InvalidateEdgeGeometry() { }

    private void InvalidateEdgeGeometryFor(GraphNode node) { }
}
