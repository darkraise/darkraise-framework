namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The input to every layout: nodes in caller rank order, edges, and order constraints, validated
/// once at construction so an algorithm never has to. Direct graph comparisons use lower list
/// index first. An algorithm may canonicalize collection history for recomputation determinism;
/// consumers that own a physical rank provide <see cref="LayoutNode.PlacementRank"/> explicitly.
/// </summary>
public sealed class LayoutGraph
{
    private static readonly IReadOnlyList<string> NoChildren = [];

    private readonly Dictionary<string, int> _index;

    private readonly Dictionary<string, string[]> _children = [];

    public LayoutGraph(
        IReadOnlyList<LayoutNode> nodes,
        IReadOnlyList<LayoutEdge> edges,
        IReadOnlyList<LayoutOrderConstraint>? orderConstraints = null
    )
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        // Copied: the indexes and the invariants below are computed once, so a caller's list
        // that keeps changing after construction would silently disagree with them.
        Nodes = nodes.ToArray();
        Edges = edges.ToArray();
        OrderConstraints = orderConstraints is null ? [] : orderConstraints.ToArray();
        nodes = Nodes;

        _index = new Dictionary<string, int>(nodes.Count);
        for (int i = 0; i < nodes.Count; i++)
        {
            if (string.IsNullOrEmpty(nodes[i].Id))
                throw new ArgumentException($"Node {i} has an empty id.", nameof(nodes));
            if (!_index.TryAdd(nodes[i].Id, i))
                throw new ArgumentException($"Duplicate node id '{nodes[i].Id}'.", nameof(nodes));
        }

        var anchors = new List<LayoutNode>();
        var children = new Dictionary<string, List<string>>();
        foreach (var node in nodes)
        {
            if (node.ParentId is null)
            {
                anchors.Add(node);
                continue;
            }

            if (!_index.ContainsKey(node.ParentId))
                throw new ArgumentException(
                    $"Node '{node.Id}' is attached to '{node.ParentId}', which is not in the graph.",
                    nameof(nodes)
                );
            if (!children.TryGetValue(node.ParentId, out var list))
                children[node.ParentId] = list = [];
            list.Add(node.Id);
        }

        foreach (var (parentId, list) in children)
            _children[parentId] = list.ToArray();
        Anchors = anchors;

        foreach (var node in nodes)
        {
            var seen = new HashSet<string>();
            var current = node;
            while (current.ParentId is { } parentId)
            {
                if (!seen.Add(current.Id))
                    throw new ArgumentException($"The attachment chain of '{node.Id}' forms a cycle.", nameof(nodes));
                current = nodes[_index[parentId]];
            }
        }

        var edgeIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < edges.Count; i++)
        {
            if (edges[i].Id is { } edgeId)
            {
                if (edgeId.Length == 0)
                    throw new ArgumentException($"Edge {i} has an empty id.", nameof(edges));
                if (!edgeIds.Add(edgeId))
                    throw new ArgumentException($"Duplicate edge id '{edgeId}'.", nameof(edges));
            }
            if (!_index.ContainsKey(edges[i].SourceId))
                throw new ArgumentException(
                    $"Edge {i} starts at '{edges[i].SourceId}', which is not in the graph.",
                    nameof(edges)
                );
            if (!_index.ContainsKey(edges[i].TargetId))
                throw new ArgumentException($"Edge {i} ends at '{edges[i].TargetId}', which is not in the graph.", nameof(edges));
        }

        var successors = new Dictionary<string, List<string>>();
        var inDegree = new Dictionary<string, int>();
        foreach (var constraint in OrderConstraints)
        {
            RequireAnchor(constraint.BeforeId, nameof(orderConstraints));
            RequireAnchor(constraint.AfterId, nameof(orderConstraints));
            if (constraint.BeforeId == constraint.AfterId)
                throw new ArgumentException(
                    $"Order constraint on '{constraint.BeforeId}' names the same node twice.",
                    nameof(orderConstraints)
                );

            if (!successors.TryGetValue(constraint.BeforeId, out var list))
                successors[constraint.BeforeId] = list = [];
            list.Add(constraint.AfterId);
            inDegree.TryAdd(constraint.BeforeId, 0);
            inDegree[constraint.AfterId] = inDegree.GetValueOrDefault(constraint.AfterId) + 1;
        }

        // Kahn over the constraint graph: whatever is left has a cycle. Seeding order does not
        // matter here, only whether everything drains.
        var ready = new Queue<string>();
        foreach (var (id, degree) in inDegree)
            if (degree == 0)
                ready.Enqueue(id);
        int processed = 0;
        while (ready.Count > 0)
        {
            string id = ready.Dequeue();
            processed++;
            if (!successors.TryGetValue(id, out var nexts))
                continue;
            foreach (string next in nexts)
                if (--inDegree[next] == 0)
                    ready.Enqueue(next);
        }

        if (processed < inDegree.Count)
            throw new ArgumentException("The order constraints form a cycle.", nameof(orderConstraints));
    }

    private void RequireAnchor(string id, string parameter)
    {
        if (!_index.TryGetValue(id, out int i))
            throw new ArgumentException($"Order constraint names '{id}', which is not in the graph.", parameter);
        if (Nodes[i].ParentId is { } parentId)
            throw new ArgumentException(
                $"Order constraint names '{id}', which is attached to '{parentId}'; only anchors can be ordered.",
                parameter
            );
    }

    public IReadOnlyList<LayoutNode> Nodes { get; }

    public IReadOnlyList<LayoutEdge> Edges { get; }

    public IReadOnlyList<LayoutOrderConstraint> OrderConstraints { get; }

    /// <summary>The nodes with no parent, in list order. These are what a layout places.</summary>
    public IReadOnlyList<LayoutNode> Anchors { get; }

    public bool Contains(string id) => _index.ContainsKey(id);

    public int IndexOf(string id) => _index[id];

    /// <summary>
    /// Exact reading-order comparison for coordinates produced by a layout. Consumers with an
    /// explicit domain tie use it at equal Y/X; direct generic callers retain their input node rank.
    /// Organic compares a canonical graph, so its generic fallback is canonical semantic order;
    /// <see cref="LayoutNode.PlacementRank"/> carries a consumer-owned rank through that boundary.
    /// </summary>
    internal bool SortsBefore(string beforeId, GraphPoint before, string afterId, GraphPoint after)
    {
        int y = before.Y.CompareTo(after.Y);
        if (y != 0)
            return y < 0;
        int x = before.X.CompareTo(after.X);
        if (x != 0)
            return x < 0;

        LayoutNode beforeNode = this[beforeId];
        LayoutNode afterNode = this[afterId];
        if (beforeNode.OrderTieBreak is int beforeTie && afterNode.OrderTieBreak is int afterTie)
        {
            int tie = beforeTie.CompareTo(afterTie);
            if (tie != 0)
                return tie < 0;
        }

        int rank = IndexOf(beforeId).CompareTo(IndexOf(afterId));
        return rank != 0 ? rank < 0 : StringComparer.Ordinal.Compare(beforeId, afterId) < 0;
    }

    public LayoutNode this[string id] => Nodes[_index[id]];

    /// <summary>The node's presentation clearance relative to its own card top-left.</summary>
    public GraphRect ClearanceOf(string id) => this[id].OwnClearance;

    /// <summary>Nodes attached directly to <paramref name="id"/>, in list order.</summary>
    public IReadOnlyList<string> ChildrenOf(string id) => _children.TryGetValue(id, out var list) ? list : NoChildren;

    /// <summary>The top of <paramref name="id"/>'s attachment chain; the node itself when unattached.</summary>
    public string AnchorOf(string id)
    {
        var node = this[id];
        while (node.ParentId is { } parentId)
            node = this[parentId];
        return node.Id;
    }

    /// <summary>
    /// The node's own box unioned with every attached descendant at its offset, relative to the
    /// node's top-left. This is the box a layout keeps clear of other nodes; it can extend left of
    /// or above (0, 0) when a child hangs that way.
    /// </summary>
    public GraphRect Footprint(string id)
    {
        var node = this[id];
        var rect = node.OwnClearance;
        foreach (string childId in ChildrenOf(id))
        {
            var child = Footprint(childId);
            var offset = this[childId].Offset;
            rect = rect.Union(new GraphRect(child.X + offset.X, child.Y + offset.Y, child.Width, child.Height));
        }

        return rect;
    }
}
