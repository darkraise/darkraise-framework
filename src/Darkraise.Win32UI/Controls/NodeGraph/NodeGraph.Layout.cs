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
            nodes.Add(new LayoutNode(
                node.Id,
                new GraphSize(node.EffectiveWidth, node.EffectiveHeight),
                parent?.Id,
                parent is null ? default : new GraphPoint(node.X - parent.X, node.Y - parent.Y)));
        }

        var edges = new List<LayoutEdge>(Edges.Count);
        foreach (var edge in Edges)
        {
            if (Nodes[edge.SourceId] is null || Nodes[edge.TargetId] is null)
                continue;
            edges.Add(new LayoutEdge(edge.SourceId, edge.TargetId, ResolveSourceHandle(edge)?.Side, ResolveTargetHandle(edge)?.Side)
            {
                Id = edge.Id,
            });
        }

        var result = layout.Compute(new LayoutGraph(nodes, edges));
        if (!result.Applied)
            return result;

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
        return result;
    }
}
