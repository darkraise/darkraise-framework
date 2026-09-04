namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Coordinate assignment in the block style of Brandes and Köpf, on an ordered
/// <see cref="LayeredGraph"/>. Layer axis: a column is as wide as its widest member and the gap
/// before it grows with the edges arriving. Cross axis: every real node is a block and every
/// dummy is aligned with its source (so a long edge's inner run is one straight line at the
/// source's centre), consecutive members of a column impose "next ≥ previous + height + spacing",
/// every order constraint imposes "after ≥ before" (plus a separation when the pair runs against
/// the flow), and a longest-path pass over that block graph is the most compact stacking that
/// satisfies everything. When an alignment closes a cycle with a constraint, the lowest-index
/// aligned dummy in the cycle becomes its own block and the pass repeats; with no alignment at
/// all the block graph is acyclic, so the loop terminates. A final balance pass moves blocks down
/// within their slack toward the median of their neighbours — straight chains where they cost no
/// height.
/// </summary>
internal static class HierarchicalCoordinates
{
    internal static (float[] X, float[] Y)? Assign(LayeredGraph g, HierarchicalLayoutOptions options)
    {
        int n = g.Count;
        var x = new float[n];
        var y = new float[n];
        if (n == 0)
            return (x, y);

        int layers = g.Layers.Count;
        var columnWidth = new float[layers];
        var arriving = new int[layers];
        for (int l = 0; l < layers; l++)
        {
            foreach (int node in g.Layers[l])
            {
                columnWidth[l] = MathF.Max(columnWidth[l], g.Width[node]);
                if (node < g.RealCount)
                    arriving[l] += g.In[node].Count;
            }
        }

        var columnX = new float[layers];
        for (int l = 1; l < layers; l++)
        {
            float gap = options.LayerSpacing;
            if (options.EdgeStyle == LayoutEdgeStyle.Orthogonal && options.EdgeSpacing > 0f && arriving[l] > 1)
                gap = MathF.Max(gap, (arriving[l] + 1) * options.EdgeSpacing);
            columnX[l] = columnX[l - 1] + columnWidth[l - 1] + gap;
        }

        var root = new int[n];
        var offset = new float[n];
        for (int i = 0; i < n; i++)
        {
            int source = g.DummySource[i];
            root[i] = source < 0 ? i : source;
            offset[i] = source < 0 ? 0f : (g.Height[source] / 2f) - (g.Height[i] / 2f);
        }

        float separation = MathF.Max(1f, options.NodeSpacing);
        float[] blockY;
        while (true)
        {
            var (candidate, cycle) = Compact(g, root, offset, options.NodeSpacing, separation);
            if (cycle is null)
            {
                blockY = candidate;
                break;
            }

            // Every aligned dummy of every block on the cycle at once: one pass per dummy would
            // be one full longest-path pass each, and a large graph carries thousands of dummies.
            var victims = new List<int>();
            for (int i = g.RealCount; i < n; i++)
                if (root[i] != i && cycle.Contains(root[i]))
                    victims.Add(i);
            if (victims.Count == 0)
                for (int i = g.RealCount; i < n && victims.Count == 0; i++)
                    if (root[i] != i)
                        victims.Add(i);
            if (victims.Count == 0)
                return null;
            foreach (int victim in victims)
            {
                root[victim] = victim;
                offset[victim] = 0f;
            }
        }

        if (options.Compact)
            Balance(g, root, offset, blockY, options.NodeSpacing, separation);

        float minY = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            x[i] = columnX[g.Layer[i]];
            y[i] = blockY[root[i]] + offset[i];
            minY = MathF.Min(minY, y[i]);
        }

        for (int i = 0; i < n; i++)
            y[i] -= minY;
        return (x, y);
    }

    private static List<(int From, int To, float Weight)> BlockEdges(
        LayeredGraph g,
        int[] root,
        float[] offset,
        float nodeSpacing,
        float separation
    )
    {
        var edges = new List<(int From, int To, float Weight)>();
        foreach (var members in g.Layers)
        {
            for (int i = 0; i + 1 < members.Count; i++)
            {
                int p = members[i];
                int q = members[i + 1];
                edges.Add((root[p], root[q], offset[p] + g.Height[p] + nodeSpacing - offset[q]));
            }
        }

        foreach (var (before, after) in g.Constraints)
            edges.Add((before, after, g.Layer[before] < g.Layer[after] ? 0f : separation));
        return edges;
    }

    private static (float[] Y, HashSet<int>? Cycle) Compact(
        LayeredGraph g,
        int[] root,
        float[] offset,
        float nodeSpacing,
        float separation
    )
    {
        int n = g.Count;
        var outgoing = new List<(int To, float Weight)>[n];
        var inDegree = new int[n];
        for (int i = 0; i < n; i++)
            outgoing[i] = [];
        foreach (var (from, to, weight) in BlockEdges(g, root, offset, nodeSpacing, separation))
        {
            if (from == to)
                continue;
            outgoing[from].Add((to, weight));
            inDegree[to]++;
        }

        var y = new float[n];
        var ready = new Queue<int>();
        int blocks = 0;
        for (int i = 0; i < n; i++)
        {
            if (root[i] != i)
                continue;
            blocks++;
            if (inDegree[i] == 0)
                ready.Enqueue(i);
        }

        int processed = 0;
        while (ready.Count > 0)
        {
            int block = ready.Dequeue();
            processed++;
            foreach (var (to, weight) in outgoing[block])
            {
                y[to] = MathF.Max(y[to], y[block] + weight);
                if (--inDegree[to] == 0)
                    ready.Enqueue(to);
            }
        }

        if (processed == blocks)
            return (y, null);

        var cycle = CycleBlocks(n, root, outgoing);
        if (cycle.Count == 0)
            for (int i = 0; i < n; i++)
                if (root[i] == i && inDegree[i] > 0)
                    cycle.Add(i);
        return (y, cycle);
    }

    /// <summary>Blocks on an actual alignment cycle: members of strongly connected components of
    /// two or more in the block graph. Kahn's residual set also holds everything DOWNSTREAM of a
    /// cycle, and detaching that shatters the aligned dummies of unrelated long edges.</summary>
    private static HashSet<int> CycleBlocks(int n, int[] root, List<(int To, float Weight)>[] outgoing)
    {
        var index = new int[n];
        var low = new int[n];
        var onStack = new bool[n];
        Array.Fill(index, -1);
        var stack = new Stack<int>();
        var frames = new Stack<(int Block, int Edge)>();
        var members = new HashSet<int>();
        int next = 1;
        for (int start = 0; start < n; start++)
        {
            if (root[start] != start || index[start] != -1)
                continue;
            index[start] = low[start] = next++;
            stack.Push(start);
            onStack[start] = true;
            frames.Push((start, 0));
            while (frames.Count > 0)
            {
                var (block, edge) = frames.Pop();
                if (edge < outgoing[block].Count)
                {
                    frames.Push((block, edge + 1));
                    int to = outgoing[block][edge].To;
                    if (index[to] == -1)
                    {
                        index[to] = low[to] = next++;
                        stack.Push(to);
                        onStack[to] = true;
                        frames.Push((to, 0));
                    }
                    else if (onStack[to])
                    {
                        low[block] = Math.Min(low[block], index[to]);
                    }

                    continue;
                }

                if (low[block] == index[block])
                {
                    var component = new List<int>();
                    int popped;
                    do
                    {
                        popped = stack.Pop();
                        onStack[popped] = false;
                        component.Add(popped);
                    } while (popped != block);
                    if (component.Count > 1)
                        foreach (int member in component)
                            members.Add(member);
                }

                if (frames.Count > 0)
                    low[frames.Peek().Block] = Math.Min(low[frames.Peek().Block], low[block]);
            }
        }

        return members;
    }

    private static void Balance(LayeredGraph g, int[] root, float[] offset, float[] blockY, float nodeSpacing, float separation)
    {
        int n = g.Count;
        var outgoing = new List<(int To, float Weight)>[n];
        var extent = new float[n];
        for (int i = 0; i < n; i++)
            outgoing[i] = [];
        foreach (var (from, to, weight) in BlockEdges(g, root, offset, nodeSpacing, separation))
            if (from != to)
                outgoing[from].Add((to, weight));

        float bottom = float.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            extent[root[i]] = MathF.Max(extent[root[i]], offset[i] + g.Height[i]);
            bottom = MathF.Max(bottom, blockY[root[i]] + offset[i] + g.Height[i]);
        }

        // Bottom-most blocks first, so a block that moves down frees slack for the ones above it.
        var order = Enumerable
            .Range(0, g.RealCount)
            .Where(i => root[i] == i)
            .OrderByDescending(i => blockY[i])
            .ThenBy(i => i)
            .ToList();
        foreach (int block in order)
        {
            var centres = new List<float>();
            foreach (int neighbour in g.In[block].Concat(g.Out[block]))
                centres.Add(blockY[root[neighbour]] + offset[neighbour] + (g.Height[neighbour] / 2f));
            if (centres.Count == 0)
                continue;

            centres.Sort();
            int m = centres.Count / 2;
            float target = centres.Count % 2 == 1 ? centres[m] : (centres[m - 1] + centres[m]) / 2f;
            float desired = target - (g.Height[block] / 2f);

            float limit = bottom - extent[block];
            foreach (var (to, weight) in outgoing[block])
                limit = MathF.Min(limit, blockY[to] - weight);

            float moved = MathF.Min(MathF.Max(desired, blockY[block]), limit);
            if (moved > blockY[block])
                blockY[block] = moved;
        }
    }
}
