namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The cascade: columns by link depth, and every node's children stacked immediately to its
/// right in rank order, with subtree heights summed so no two branches interleave, and a parent
/// centred on its children's span. A join — a node with several parents — hangs off the deepest,
/// last-ranked one for stacking, then moves with its subtree to its parents' mean row so their
/// links leave sideways. Siblings descend in rank order, so their (Y, X) order is the rank order;
/// siblings the constraints do not pin are then sorted toward what they link to outside their
/// branch, so those links need not cross. With an edge spacing, the gap before a column that two
/// or more links enter grows to a channel per link plus one.
/// </summary>
internal static class OrganicCascade
{
    internal static Dictionary<int, (float X, float Y)> Place(
        List<int> ids,
        List<int>[] outgoing,
        List<int>[] incoming,
        int[] rank,
        Dictionary<int, int> depth,
        Func<int, (float W, float H)> size,
        float columnGap,
        float rowGap,
        float edgeSpacing,
        HashSet<int> pinned)
    {
        var members = ids.ToHashSet();
        var children = ids.ToDictionary(id => id, _ => new List<int>());
        var parentsOf = new Dictionary<int, List<int>>();
        var roots = new List<int>();
        foreach (int id in ids.OrderBy(id => rank[id]))
        {
            var parents = incoming[id].Where(p => members.Contains(p) && p != id && depth[p] < depth[id]).ToList();
            parentsOf[id] = parents;
            if (parents.Count == 0)
            {
                roots.Add(id);
                continue;
            }

            int parent = parents.OrderByDescending(p => depth[p]).ThenByDescending(p => rank[p]).First();
            children[parent].Add(id);
        }

        int columns = depth.Values.Max() + 1;
        var columnWidth = new float[columns];
        var arriving = new int[columns];
        foreach (int id in ids)
        {
            columnWidth[depth[id]] = MathF.Max(columnWidth[depth[id]], size(id).W);
            foreach (int target in outgoing[id])
                if (members.Contains(target) && target != id)
                    arriving[depth[target]]++;
        }

        // Orthogonal edges want a channel each in the gap before a column they enter.
        var x = new float[columns];
        for (int c = 1; c < columns; c++)
        {
            float gap = edgeSpacing > 0f && arriving[c] > 1 ? MathF.Max(columnGap, (arriving[c] + 1) * edgeSpacing) : columnGap;
            x[c] = x[c - 1] + columnWidth[c - 1] + gap;
        }

        var height = new Dictionary<int, float>();
        float Height(int id)
        {
            if (height.TryGetValue(id, out float h))
                return h;
            float own = size(id).H;
            float stacked = children[id].Count == 0 ? 0f : children[id].Sum(Height) + ((children[id].Count - 1) * rowGap);
            return height[id] = MathF.Max(own, stacked);
        }

        var placed = new Dictionary<int, (float X, float Y)>(ids.Count);
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
                ReorderSiblings();
            placed.Clear();
            LayOut();
        }

        return placed;

        float Middle(int id) => placed[id].Y + (size(id).H / 2f);

        void ReorderSiblings()
        {
            foreach (int parent in ids.Where(id => children[id].Count > 1 && !children[id].Any(pinned.Contains)))
            {
                var list = children[parent];
                var branch = new Dictionary<int, HashSet<int>>();
                foreach (int child in list)
                {
                    var own = new HashSet<int>();
                    var stack = new Stack<int>([child]);
                    while (stack.Count > 0)
                    {
                        int node = stack.Pop();
                        if (!own.Add(node))
                            continue;
                        foreach (int grandchild in children[node])
                            stack.Push(grandchild);
                    }

                    branch[child] = own;
                }

                var key = new Dictionary<int, float>();
                for (int i = 0; i < list.Count; i++)
                {
                    int child = list[i];
                    var outside = branch[child]
                        .OrderBy(node => node)
                        .SelectMany(node => outgoing[node].Concat(incoming[node]))
                        .Where(n => members.Contains(n) && n != parent && !branch[child].Contains(n))
                        .ToList();
                    key[child] = outside.Count == 0 ? Middle(list[i]) : outside.Average(Middle);
                }

                children[parent] = list.OrderBy(child => key[child]).ThenBy(child => rank[child]).ToList();
            }
        }

        void LayOut()
        {
            void Put(int id, float top)
            {
                placed[id] = (x[depth[id]] + ((columnWidth[depth[id]] - size(id).W) / 2f), top);
                float cursor = top;
                foreach (int child in children[id])
                {
                    Put(child, cursor);
                    cursor += Height(child) + rowGap;
                }
            }

            float band = 0f;
            foreach (int root in roots)
            {
                Put(root, band);
                band += Height(root) + rowGap;
            }

            // Then two passes, twice, so they settle: a join moves with its subtree to the mean
            // row of its parents, so the links into it leave them sideways instead of running
            // over the parents in between; and every other parent is centred on the rows its
            // children now hold, deepest first so the centring climbs — a join keeps its
            // parents' row, whatever its subtree does. A lone child keeps its parent's row.
            void MoveSubtree(int id, float delta)
            {
                var stack = new Stack<int>([id]);
                while (stack.Count > 0)
                {
                    int node = stack.Pop();
                    placed[node] = (placed[node].X, placed[node].Y + delta);
                    foreach (int child in children[node])
                        stack.Push(child);
                }
            }

            for (int round = 0; round < 2; round++)
            {
                foreach (int id in ids.Where(id => parentsOf[id].Count > 1).OrderBy(id => rank[id]))
                {
                    float mean = parentsOf[id].Average(Middle) - (size(id).H / 2f);
                    MoveSubtree(id, MathF.Max(0f, mean) - placed[id].Y);
                }

                foreach (int id in ids.Where(id => children[id].Count > 0 && parentsOf[id].Count <= 1).OrderByDescending(id => depth[id]).ThenBy(id => rank[id]))
                {
                    int first = children[id][0];
                    int last = children[id][^1];
                    float y = ((Middle(first) + Middle(last)) / 2f) - (size(id).H / 2f);
                    placed[id] = (placed[id].X, MathF.Max(0f, y));
                }
            }

            // A join stayed on its parents' row while its children were centred on their own
            // subtrees, which for a big fan is far away; bring the join's children back level.
            foreach (int id in ids.Where(id => parentsOf[id].Count > 1 && children[id].Count > 0).OrderBy(id => rank[id]))
            {
                float delta = Middle(id) - children[id].Average(Middle);
                float lowest = float.PositiveInfinity;
                foreach (int child in children[id])
                {
                    var stack = new Stack<int>([child]);
                    while (stack.Count > 0)
                    {
                        int node = stack.Pop();
                        lowest = MathF.Min(lowest, placed[node].Y + delta);
                        foreach (int grandchild in children[node])
                            stack.Push(grandchild);
                    }
                }

                delta -= MathF.Min(0f, lowest);
                foreach (int child in children[id])
                    MoveSubtree(child, delta);
            }

            // Whatever now overlaps in a column is pushed down, in row order.
            foreach (var column in ids.GroupBy(id => depth[id]).OrderBy(g => g.Key))
            {
                float bottom = float.NegativeInfinity;
                foreach (int id in column.OrderBy(id => placed[id].Y).ThenBy(id => rank[id]))
                {
                    if (!float.IsNegativeInfinity(bottom) && placed[id].Y < bottom + rowGap)
                        placed[id] = (placed[id].X, bottom + rowGap);
                    bottom = placed[id].Y + size(id).H;
                }
            }
        }
    }
}
