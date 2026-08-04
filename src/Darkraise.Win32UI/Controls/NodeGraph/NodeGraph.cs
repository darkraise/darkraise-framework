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

    internal void OnNodeAdded(GraphNode node) => Invalidate();

    internal void OnNodeRemoved(GraphNode node)
    {
        for (int i = Edges.Count - 1; i >= 0; i--)
        {
            var edge = Edges[i];
            if (edge.SourceId == node.Id || edge.TargetId == node.Id)
                Edges.RemoveAt(i);
        }

        Invalidate();
    }

    internal void OnEdgeChanged(GraphEdge edge) => Invalidate();

    /// <summary>A node object was swapped for another carrying the same id. Its edges survive.</summary>
    internal void OnNodeReplaced(GraphNode oldNode, GraphNode newNode) => Invalidate();

    /// <summary>
    /// Node hosts are positioned from the model, not by a layout manager. The inherited
    /// container layout fills every child to the slot origin, which would pin every host to
    /// (0, 0) on each Add or Remove.
    /// </summary>
    public override void PerformLayout() => SyncNodeHostBounds();

    private void SyncNodeHostBounds() { }

    private void SyncNodeHostBounds(GraphNode node) { }

    private void InvalidateEdgeGeometry() { }

    private void InvalidateEdgeGeometryFor(GraphNode node) { }
}
