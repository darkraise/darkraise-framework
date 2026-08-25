namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Crossing minimisation, the Sugiyama way: layer-by-layer sweeps that sort each layer by the
/// barycentre (even sweeps) or median (odd sweeps) of its neighbours' positions, a transpose pass
/// of adjacent swaps, and the best ordering by exact crossing count kept. Constraint-aware: a
/// same-layer pair that a constraint orders — directly or through other layers — is a precedence,
/// and each layer is a stable topological sort by key, so the pair is never inverted while every
/// free node still moves.
/// </summary>
internal static class HierarchicalOrdering
{
    private const int TransposeRounds = 10;

    internal sealed record Precedence(HashSet<(int Before, int After)> Pairs, Dictionary<int, List<int>> Successors);

    internal static void Run(LayeredGraph g, int sweeps)
    {
        var precedence = SameLayerPrecedence(g);

        // The initial order is rank order, which need not respect the constraints. Reconcile it
        // first: the sweeps below are skipped entirely when nothing crosses, and the coordinate
        // phase relies on the layer orders being consistent with every constraint at once to keep
        // its block graph acyclic.
        Reconcile(g);

        if (g.Layers.Count < 2)
            return;

        var best = g.Layers.Select(l => l.ToList()).ToList();
        int bestCrossings = CountCrossings(g);

        for (int sweep = 0; sweep < sweeps && bestCrossings > 0; sweep++)
        {
            bool median = (sweep & 1) == 1;
            for (int l = 1; l < g.Layers.Count; l++)
                Reorder(g, l, useIn: true, median, precedence);
            for (int l = g.Layers.Count - 2; l >= 0; l--)
                Reorder(g, l, useIn: false, median, precedence);
            Transpose(g, precedence);

            int crossings = CountCrossings(g);
            if (crossings < bestCrossings)
            {
                bestCrossings = crossings;
                best = g.Layers.Select(l => l.ToList()).ToList();
            }
        }

        for (int l = 0; l < g.Layers.Count; l++)
        {
            g.Layers[l].Clear();
            g.Layers[l].AddRange(best[l]);
            for (int i = 0; i < best[l].Count; i++)
                g.Position[best[l][i]] = i;
        }

        // A sweep keeps every same-layer precedence but can still leave two layers' free choices
        // in conflict through the constraints that join them; the reconcile pass settles that.
        Reconcile(g);
    }

    /// <summary>
    /// Global consistency over blocks — a real node together with the dummies of its long edges,
    /// which the coordinate phase aligns on one line. A total order over the blocks in which each
    /// constraint runs forward and, wherever possible, each layer keeps its current order; every
    /// layer is then re-sorted by it. Two things a per-layer view cannot see are settled here: a
    /// conflict that runs through another layer (a above b in one, c above d in another, with
    /// constraints b before c and d before a), and two dummy chains ordered one way in one column
    /// and the other way in the next — each is a cycle in the coordinate phase's block graph, and
    /// the second would cost a long edge the row it reserves. Constraint edges are hard; adjacency
    /// edges are soft and are dropped, at the block whose first member has the smallest (layer,
    /// position) that no hard edge still holds back, when nothing else is ready.
    /// </summary>
    internal static void Reconcile(LayeredGraph g)
    {
        int n = g.Count;
        if (n == 0)
            return;

        var root = new int[n];
        for (int i = 0; i < n; i++)
            root[i] = g.DummySource[i] < 0 ? i : g.DummySource[i];

        var hardOut = new List<int>[n];
        var softOut = new List<int>[n];
        var hardIn = new int[n];
        var softIn = new int[n];
        var first = new (int Layer, int Position)[n];
        for (int i = 0; i < n; i++)
        {
            hardOut[i] = [];
            softOut[i] = [];
            first[i] = (int.MaxValue, int.MaxValue);
        }

        for (int i = 0; i < n; i++)
            if ((g.Layer[i], g.Position[i]).CompareTo(first[root[i]]) < 0)
                first[root[i]] = (g.Layer[i], g.Position[i]);

        foreach (var (before, after) in g.Constraints)
        {
            hardOut[before].Add(after);
            hardIn[after]++;
        }

        var softSeen = new HashSet<(int, int)>();
        foreach (var members in g.Layers)
        {
            for (int i = 0; i + 1 < members.Count; i++)
            {
                int from = root[members[i]];
                int to = root[members[i + 1]];
                if (from == to || !softSeen.Add((from, to)))
                    continue;
                softOut[from].Add(to);
                softIn[to]++;
            }
        }

        var done = new bool[n];
        var order = new int[n];
        var ready = new SortedSet<(int Layer, int Position, int Block)>();
        int blocks = 0;
        for (int i = 0; i < n; i++)
        {
            if (root[i] != i)
                continue;
            blocks++;
            if (hardIn[i] == 0 && softIn[i] == 0)
                ready.Add((first[i].Layer, first[i].Position, i));
        }

        for (int next = 0; next < blocks; next++)
        {
            if (ready.Count == 0)
            {
                // Only soft edges hold the rest back (the hard edges alone are acyclic): release
                // the earliest block no hard edge still constrains, dropping its soft in-edges.
                int pick = -1;
                for (int i = 0; i < n; i++)
                    if (root[i] == i && !done[i] && hardIn[i] == 0 && (pick < 0 || first[i].CompareTo(first[pick]) < 0))
                        pick = i;
                softIn[pick] = 0;
                ready.Add((first[pick].Layer, first[pick].Position, pick));
            }

            var head = ready.Min;
            ready.Remove(head);
            int block = head.Block;
            done[block] = true;
            order[block] = next;
            foreach (int target in hardOut[block])
                if (--hardIn[target] == 0 && softIn[target] == 0)
                    ready.Add((first[target].Layer, first[target].Position, target));
            foreach (int target in softOut[block])
                if (softIn[target] > 0 && --softIn[target] == 0 && hardIn[target] == 0)
                    ready.Add((first[target].Layer, first[target].Position, target));
        }

        foreach (var members in g.Layers)
        {
            var sorted = members.OrderBy(m => order[root[m]]).ThenBy(m => g.Position[m]).ToList();
            for (int i = 0; i < sorted.Count; i++)
            {
                members[i] = sorted[i];
                g.Position[sorted[i]] = i;
            }
        }
    }

    /// <summary>
    /// Every same-layer pair (u, w) with a constraint path from u to w. Reachability over the
    /// constraint graph from each constrained node, in rank order.
    /// </summary>
    internal static Precedence SameLayerPrecedence(LayeredGraph g)
    {
        var next = new Dictionary<int, List<int>>();
        foreach (var (before, after) in g.Constraints)
        {
            if (!next.TryGetValue(before, out var list))
                next[before] = list = [];
            list.Add(after);
        }

        var pairs = new HashSet<(int, int)>();
        var successors = new Dictionary<int, List<int>>();
        foreach (int start in next.Keys.OrderBy(k => k))
        {
            var seen = new HashSet<int> { start };
            var queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int node = queue.Dequeue();
                if (!next.TryGetValue(node, out var nexts))
                    continue;
                foreach (int target in nexts)
                {
                    if (!seen.Add(target))
                        continue;
                    if (g.Layer[target] == g.Layer[start] && pairs.Add((start, target)))
                    {
                        if (!successors.TryGetValue(start, out var list))
                            successors[start] = list = [];
                        list.Add(target);
                    }

                    queue.Enqueue(target);
                }
            }
        }

        return new Precedence(pairs, successors);
    }

    private static void Reorder(LayeredGraph g, int layer, bool useIn, bool median, Precedence precedence)
    {
        var members = g.Layers[layer];
        if (members.Count < 2)
            return;

        var key = new Dictionary<int, float>(members.Count);
        foreach (int node in members)
        {
            var neighbours = useIn ? g.In[node] : g.Out[node];
            if (neighbours.Count == 0)
            {
                key[node] = g.Position[node];
                continue;
            }

            if (median)
            {
                var positions = neighbours.Select(n => (float)g.Position[n]).OrderBy(p => p).ToList();
                int m = positions.Count / 2;
                key[node] = positions.Count % 2 == 1 ? positions[m] : (positions[m - 1] + positions[m]) / 2f;
            }
            else
            {
                key[node] = (float)neighbours.Average(n => g.Position[n]);
            }
        }

        var sorted = members.OrderBy(n => key[n]).ThenBy(n => g.Position[n]).ToList();
        Apply(g, layer, sorted, precedence);
    }

    /// <summary>
    /// Write <paramref name="sorted"/> back as the layer's order, holding back a node until every
    /// same-layer predecessor is placed and releasing held nodes as they become free — a stable
    /// topological sort keyed by the given order. A layer with no precedence takes it as is.
    /// </summary>
    private static void Apply(LayeredGraph g, int layer, List<int> sorted, Precedence precedence)
    {
        var members = g.Layers[layer];
        var pending = new Dictionary<int, int>();
        foreach (int node in members)
            if (precedence.Successors.TryGetValue(node, out var list))
                foreach (int target in list)
                    pending[target] = pending.GetValueOrDefault(target) + 1;

        List<int> ordered;
        if (pending.Count == 0)
        {
            ordered = sorted;
        }
        else
        {
            ordered = new List<int>(members.Count);
            var held = new List<int>();
            foreach (int node in sorted)
            {
                if (pending.GetValueOrDefault(node) > 0)
                {
                    held.Add(node);
                    continue;
                }

                Place(node);
            }

            void Place(int node)
            {
                ordered.Add(node);
                if (!precedence.Successors.TryGetValue(node, out var list))
                    return;
                foreach (int target in list)
                    pending[target]--;
                for (int i = 0; i < held.Count; i++)
                {
                    int candidate = held[i];
                    if (pending[candidate] > 0)
                        continue;
                    held.RemoveAt(i);
                    Place(candidate);
                    i = -1;
                }
            }
        }

        for (int i = 0; i < ordered.Count; i++)
        {
            members[i] = ordered[i];
            g.Position[ordered[i]] = i;
        }
    }

    private static void Transpose(LayeredGraph g, Precedence precedence)
    {
        bool improved = true;
        for (int round = 0; improved && round < TransposeRounds; round++)
        {
            improved = false;
            foreach (var members in g.Layers)
            {
                for (int i = 0; i + 1 < members.Count; i++)
                {
                    int upper = members[i];
                    int lower = members[i + 1];
                    if (precedence.Pairs.Contains((upper, lower)))
                        continue;
                    if (PairCrossings(g, lower, upper) < PairCrossings(g, upper, lower))
                    {
                        members[i] = lower;
                        members[i + 1] = upper;
                        g.Position[lower] = i;
                        g.Position[upper] = i + 1;
                        improved = true;
                    }
                }
            }
        }
    }

    /// <summary>Crossings among the edges of two nodes in one layer when <paramref name="upper"/> sits above <paramref name="lower"/>.</summary>
    private static int PairCrossings(LayeredGraph g, int upper, int lower)
    {
        int count = 0;
        foreach (int u in g.In[upper])
            foreach (int v in g.In[lower])
                if (g.Position[u] > g.Position[v])
                    count++;
        foreach (int u in g.Out[upper])
            foreach (int v in g.Out[lower])
                if (g.Position[u] > g.Position[v])
                    count++;
        return count;
    }

    /// <summary>
    /// Exact crossing count: for each pair of adjacent layers, segments sorted by (source
    /// position, target position) and the inversions of the target sequence counted with a Fenwick
    /// tree. Two segments from one source, or into one target, never count.
    /// </summary>
    internal static int CountCrossings(LayeredGraph g)
    {
        int total = 0;
        for (int l = 0; l + 1 < g.Layers.Count; l++)
        {
            var segments = new List<(int U, int V)>();
            foreach (int u in g.Layers[l])
                foreach (int v in g.Out[u])
                    segments.Add((g.Position[u], g.Position[v]));
            if (segments.Count < 2)
                continue;

            segments.Sort((a, b) => a.U != b.U ? a.U.CompareTo(b.U) : a.V.CompareTo(b.V));
            int size = g.Layers[l + 1].Count;
            var tree = new int[size + 1];
            int inserted = 0;
            foreach (var (_, v) in segments)
            {
                int atOrBelow = 0;
                for (int i = v + 1; i > 0; i -= i & -i)
                    atOrBelow += tree[i];
                total += inserted - atOrBelow;
                for (int i = v + 1; i <= size; i += i & -i)
                    tree[i]++;
                inserted++;
            }
        }

        return total;
    }
}
