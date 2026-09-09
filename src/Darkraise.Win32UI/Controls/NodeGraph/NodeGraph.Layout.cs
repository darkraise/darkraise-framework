namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;

public partial class NodeGraph
{
    /// <summary>
    /// Lay the graph out with <paramref name="layout"/> and move every anchor to its result; attached
    /// nodes ride along as they do for a drag. Sizes are the effective sizes (explicit, else
    /// measured), attachment comes from <see cref="ParentOf"/> — so a dangling parent id counts as
    /// an anchor, as it does everywhere else — and edge sides come from the resolved handles. A
    /// refusal is returned and changes nothing. No order constraints: a consumer that has them
    /// builds its own <see cref="LayoutGraph"/> and applies the positions itself.
    /// </summary>
    public LayoutResult ApplyLayout(IGraphLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var nodes = new List<LayoutNode>(Nodes.Count);
        foreach (var node in Nodes)
        {
            var parent = ParentOf(node);
            nodes.Add(
                new LayoutNode(
                    node.Id,
                    new GraphSize(node.EffectiveWidth, node.EffectiveHeight),
                    parent?.Id,
                    parent is null ? default : new GraphPoint(node.X - parent.X, node.Y - parent.Y)
                )
            );
        }

        var edges = new List<LayoutEdge>(Edges.Count);
        foreach (var edge in Edges)
        {
            if (Nodes[edge.SourceId] is null || Nodes[edge.TargetId] is null)
                continue;
            edges.Add(
                new LayoutEdge(edge.SourceId, edge.TargetId, ResolveSourceHandle(edge)?.Side, ResolveTargetHandle(edge)?.Side)
                {
                    Id = edge.Id,
                }
            );
        }

        var result = layout.Compute(new LayoutGraph(nodes, edges));
        if (!result.Applied)
            return result;
        foreach (var (id, at) in result.Positions)
        {
            if (!float.IsFinite(at.X) || !float.IsFinite(at.Y))
                throw new InvalidOperationException(
                    $"The layout placed '{id}' at a non-finite position ({at.X}, {at.Y}); nothing was moved."
                );
        }

        // One invalidation for the whole apply. Every position and each of the nine routing
        // fields would otherwise drop the routed geometry on its own, which with the router on
        // is the whole graph's paths, thousands of times over for a script-sized layout.
        BeginBulkGeometryChange();
        try
        {
            ApplyLayoutResult(result);
        }
        finally
        {
            EndBulkGeometryChange();
        }
        return result;
    }

    private void ApplyLayoutResult(LayoutResult result)
    {
        foreach (var node in Nodes)
            if (result.Positions.TryGetValue(node.Id, out var at))
                node.SetPosition(at.X, at.Y);
        foreach (var edge in Edges)
        {
            if (!result.EdgeRouting.TryGetValue(edge.Id, out var metadata))
            {
                edge.IsPlanarAcceptedRoute = false;
                edge.IsResidualRoute = false;
                edge.ParallelRouteIds = [];
                edge.IsSelfLoopRoute = false;
                edge.SemanticRoutingPriority = 0;
                edge.SourceRotationIndex = -1;
                edge.SourceRotationCount = 0;
                edge.TargetRotationIndex = -1;
                edge.TargetRotationCount = 0;
                continue;
            }
            edge.IsPlanarAcceptedRoute = metadata.IsPlanarAccepted;
            edge.IsResidualRoute = metadata.IsResidual;
            edge.ParallelRouteIds = metadata.ParallelEdgeIds;
            edge.IsSelfLoopRoute = metadata.IsSelfLoop;
            edge.SemanticRoutingPriority = metadata.SemanticPriority;
            edge.SourceRotationIndex = metadata.SourceRotationIndex;
            edge.SourceRotationCount = metadata.SourceRotationCount;
            edge.TargetRotationIndex = metadata.TargetRotationIndex;
            edge.TargetRotationCount = metadata.TargetRotationCount;
        }
    }

    private int _bulkGeometryDepth;

    private bool _bulkGeometryDirty;

    /// <summary>True while an <see cref="ApplyLayout"/> is in flight: per-object notifications
    /// only record that something changed, and the one full invalidation runs at the end.</summary>
    private bool InBulkGeometryChange => _bulkGeometryDepth > 0;

    private void BeginBulkGeometryChange() => _bulkGeometryDepth++;

    private void EndBulkGeometryChange()
    {
        if (--_bulkGeometryDepth > 0 || !_bulkGeometryDirty)
            return;
        _bulkGeometryDirty = false;
        InvalidateEdgeGeometry();
        ReanchorToolbars();
        Invalidate();
        PruneGesture();
        PruneSelection();
        PruneHover();
    }

    /// <summary>
    /// Suspend per-object geometry invalidation while a caller populates or replaces many nodes and
    /// edges, then run one full invalidation when the scope closes.
    ///
    /// <para>Adding edges one at a time costs, per edge, a step-channel invalidation and a gesture,
    /// selection and hover prune — work that is proportional to what is already in the graph, so a
    /// populate of N edges pays for it N times over. The end state is identical either way: the
    /// close runs the same full invalidation the per-edge path was approximating.</para>
    ///
    /// <para>Nestable. Only the outermost scope invalidates, and only if something actually changed.</para>
    /// </summary>
    public IDisposable BeginBulkChange()
    {
        BeginBulkGeometryChange();
        return new BulkChangeScope(this);
    }

    private sealed class BulkChangeScope(NodeGraph graph) : IDisposable
    {
        private NodeGraph? _graph = graph;

        public void Dispose() => Interlocked.Exchange(ref _graph, null)?.EndBulkGeometryChange();
    }

    private bool DeferGeometryChange()
    {
        if (!InBulkGeometryChange)
            return false;
        _bulkGeometryDirty = true;
        return true;
    }
}
