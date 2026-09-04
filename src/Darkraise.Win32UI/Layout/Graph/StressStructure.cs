namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The anchors of a graph as the stress layout sees them: rank order, undirected adjacency, a BFS
/// forest with per-node depth, children (rank order), subtree leaf count and height, and the
/// rings closed by an edge the forest did not use. Everything is arrays indexed by anchor index
/// so the relaxation touches no dictionary in its hot loop.
/// </summary>
internal sealed class StressStructure
{
    public int Count { get; private init; }

    public IReadOnlyList<LayoutNode> Anchors { get; private init; } = [];

    public Dictionary<string, int> Index { get; private init; } = [];

    /// <summary>Anchor indices sorted by (PlacementRank ?? index, index).</summary>
    public int[] RankOrder { get; private init; } = [];

    /// <summary>Position of each anchor index in <see cref="RankOrder"/>.</summary>
    public int[] RankOf { get; private init; } = [];

    public int[] Parent { get; private init; } = [];

    public int[] Depth { get; private init; } = [];

    /// <summary>Leaves under the node, counting a leaf as one.</summary>
    public int[] Leaves { get; private init; } = [];

    /// <summary>Longest downward path, zero for a leaf.</summary>
    public int[] Height { get; private init; } = [];

    public int[][] Children { get; private init; } = [];

    /// <summary>Undirected, deduplicated, no self-edges, sorted by index.</summary>
    public int[][] Adjacent { get; private init; } = [];

    public int[] Roots { get; private init; } = [];

    /// <summary>The BFS discovery order, roots in rank order.</summary>
    public int[] BfsOrder { get; private init; } = [];

    /// <summary>Cycle members in cycle order, the lowest common ancestor first; a node that sits
    /// in several rings is laid by the last one found.</summary>
    public List<int[]> Rings { get; private init; } = [];

    public bool AreAdjacent(int a, int b) => a != b && Array.BinarySearch(Adjacent[a], b) >= 0;

    public static StressStructure Build(LayoutGraph graph)
    {
        var anchors = graph.Anchors;
        int n = anchors.Count;
        var index = new Dictionary<string, int>(n, StringComparer.Ordinal);
        for (int i = 0; i < n; i++)
            index[anchors[i].Id] = i;

        var rankOrder = Enumerable.Range(0, n).ToArray();
        Array.Sort(
            rankOrder,
            (a, b) =>
            {
                int ra = anchors[a].PlacementRank ?? a;
                int rb = anchors[b].PlacementRank ?? b;
                return ra != rb ? ra.CompareTo(rb) : a.CompareTo(b);
            }
        );
        var rankOf = new int[n];
        for (int r = 0; r < n; r++)
            rankOf[rankOrder[r]] = r;

        var adjacency = new SortedSet<int>[n];
        for (int i = 0; i < n; i++)
            adjacency[i] = [];
        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u == v)
                continue;
            adjacency[u].Add(v);
            adjacency[v].Add(u);
        }
        var adjacent = new int[n][];
        for (int i = 0; i < n; i++)
            adjacent[i] = adjacency[i].ToArray();

        var parent = new int[n];
        var depth = new int[n];
        Array.Fill(parent, -1);
        Array.Fill(depth, -1);
        var roots = new List<int>();
        var order = new List<int>(n);
        var queue = new Queue<int>();
        foreach (int root in rankOrder)
        {
            if (depth[root] >= 0)
                continue;
            roots.Add(root);
            depth[root] = 0;
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                int node = queue.Dequeue();
                order.Add(node);
                // Neighbours by rank, so the forest a consumer's rank describes is the one built.
                foreach (int next in adjacent[node].OrderBy(v => rankOf[v]))
                {
                    if (depth[next] >= 0)
                        continue;
                    depth[next] = depth[node] + 1;
                    parent[next] = node;
                    queue.Enqueue(next);
                }
            }
        }

        var childLists = new List<int>[n];
        for (int i = 0; i < n; i++)
            childLists[i] = [];
        for (int i = 0; i < n; i++)
            if (parent[i] >= 0)
                childLists[parent[i]].Add(i);
        var children = new int[n][];
        for (int i = 0; i < n; i++)
            children[i] = childLists[i].OrderBy(c => rankOf[c]).ToArray();

        var leaves = new int[n];
        var height = new int[n];
        for (int k = order.Count - 1; k >= 0; k--)
        {
            int node = order[k];
            if (children[node].Length == 0)
            {
                leaves[node] = 1;
                continue;
            }
            foreach (int child in children[node])
            {
                leaves[node] += leaves[child];
                height[node] = Math.Max(height[node], height[child] + 1);
            }
        }

        // Every edge the forest did not use closes exactly one cycle through the lowest common
        // ancestor of its ends. A BFS forest makes such an edge a cross edge as often as a back
        // edge, so the cycle is found through the ancestor, never by walking up from one end.
        var rings = new List<int[]>();
        foreach (int u in order)
        {
            foreach (int v in adjacent[u])
            {
                if (v < u || parent[u] == v || parent[v] == u)
                    continue;
                var up = new List<int>();
                var down = new List<int>();
                int a = u,
                    b = v;
                while (a != b)
                {
                    if (depth[a] >= depth[b])
                    {
                        up.Add(a);
                        a = parent[a];
                    }
                    else
                    {
                        down.Add(b);
                        b = parent[b];
                    }
                }
                int length = up.Count + down.Count + 1;
                if (length < 3)
                    continue;
                var ring = new List<int>(length) { a };
                for (int k = down.Count - 1; k >= 0; k--)
                    ring.Add(down[k]);
                ring.AddRange(up);
                rings.Add(ring.ToArray());
            }
        }

        return new StressStructure
        {
            Count = n,
            Anchors = anchors,
            Index = index,
            RankOrder = rankOrder,
            RankOf = rankOf,
            Parent = parent,
            Depth = depth,
            Leaves = leaves,
            Height = height,
            Children = children,
            Adjacent = adjacent,
            Roots = roots.ToArray(),
            BfsOrder = order.ToArray(),
            Rings = rings,
        };
    }
}
