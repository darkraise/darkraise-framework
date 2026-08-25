namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>
    /// Set once any node has ever carried a non-zero ZIndex. Together with <see cref="_hasAttachments"/>
    /// it gates the re-sort on add: a graph that uses neither keeps today's append-order hosts and pays
    /// nothing, which matters on a 1,000-node load where a sort per add would be quadratic.
    /// </summary>
    private bool _hasZOrder;

    internal int ResortCountForTests { get; private set; }

    internal IReadOnlyList<GraphNode> PaintOrderForTests =>
        Children.OfType<GraphNodeHost>().Select(host => host.Node).ToArray();

    internal void OnNodeZIndexChanged(GraphNode node)
    {
        if (node.ZIndex != 0)
            _hasZOrder = true;
        ResortHosts();
    }

    /// <summary>Whether a newly hosted node can land out of order if simply appended.</summary>
    private bool NeedsSortOnAdd => _hasZOrder || _hasAttachments;

    /// <summary>Number of resolvable ancestors. Cycle-safe like <see cref="HasAncestorIn"/>.</summary>
    private int DepthOf(GraphNode node)
    {
        int depth = 0;
        HashSet<string> visited = [];
        for (var current = ParentOf(node); current is not null && visited.Add(current.Id); current = ParentOf(current))
            depth++;
        return depth;
    }

    /// <summary>
    /// Effective order: ZIndex, then parent before child (depth), then model list order. Hosts are
    /// physically reordered because both the renderer and the hit-test read <see cref="Children"/>;
    /// the overlay and any other non-host child keep their place after every host.
    /// </summary>
    private void ResortHosts()
    {
        if (_hosts.Count == 0)
            return;

        ResortCountForTests++;
        var ordered = new List<GraphNodeHost>(_hosts.Count);
        foreach (var node in Nodes)
            if (_hosts.TryGetValue(node.Id, out var host))
                ordered.Add(host);

        // OrderBy is stable, so model order survives as the third key for (ZIndex, depth) ties.
        var children = ordered
            .OrderBy(h => h.Node.ZIndex)
            .ThenBy(h => DepthOf(h.Node))
            .Cast<Control>()
            .ToList();
        foreach (var child in Children)
            if (child is not GraphNodeHost)
                children.Add(child);

        ReorderChildren(children);
        Invalidate();
    }
}
