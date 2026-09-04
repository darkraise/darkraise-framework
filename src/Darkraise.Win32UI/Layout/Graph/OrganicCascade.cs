namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The cascade lays one tree body: every card's children stacked immediately to its right — a
/// gap right of the card itself, not in a column as wide as the widest card at that depth — in
/// list order with subtree heights summed so no two branches interleave, and a parent level with
/// its first child, so a chain runs right along one row. A chain longer than <c>foldColumns</c>
/// cards wraps under its own first card, so a long run snakes instead of running off. A join — a
/// card with several parents — hangs off the deepest, last-ranked one for its column and its
/// stacking, then moves with its subtree to its parents' mean row — a constrained join never past
/// the constrained siblings above and below it in its parent's list, so every ordered set keeps
/// its order — and its links leave its parents sideways; whatever then overlaps is pushed down in
/// row order. Siblings the constraints do not pin are sorted toward what they link to outside
/// their branch, which reads a first layout, so the layout runs twice. With an edge spacing, the
/// gap after a card with several children grows to a channel per link plus one; no gap is
/// narrower than <c>minimumGap</c>.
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
        HashSet<int> pinned,
        int foldColumns,
        float minimumGap
    )
    {
        int fold = Math.Max(2, foldColumns);
        float gapFloor = MathF.Max(columnGap, minimumGap);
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

            children[HangParent(id)].Add(id);
        }

        int HangParent(int id) => parentsOf[id].OrderByDescending(p => depth[p]).ThenByDescending(p => rank[p]).First();

        // Every card sits a gap right of its own parent — not in a column as wide as the widest
        // card at that depth, so a fan's or a ring's box in one branch stretches nothing in
        // another. The k-th card of a run of single children wraps under the run's first card
        // when k reaches the fold.
        var wraps = new HashSet<int>();
        var runStartOf = new Dictionary<int, int>(ids.Count);
        void Assign(int id, int runStart, int run)
        {
            runStartOf[id] = runStart;
            foreach (int child in children[id])
            {
                if (children[id].Count != 1)
                {
                    Assign(child, child, 0);
                    continue;
                }

                int next = run + 1;
                int start = run == 0 ? id : runStart;
                if (next % fold == 0)
                    wraps.Add(child);
                Assign(child, start, next);
            }
        }

        foreach (int root in roots)
            Assign(root, root, 0);

        // Orthogonal edges want a channel each in the gap after a card with several children;
        // every gap is at least the floor, so the router has a corridor between a card and its
        // children.
        float ChildGap(int id) =>
            edgeSpacing > 0f && children[id].Count > 1 ? MathF.Max(gapFloor, (children[id].Count + 1) * edgeSpacing) : gapFloor;

        var height = new Dictionary<int, float>();
        float Height(int id)
        {
            if (height.TryGetValue(id, out float h))
                return h;
            float own = size(id).H;
            var kids = children[id];
            float stacked;
            if (kids.Count == 1 && wraps.Contains(kids[0]))
                stacked = own + rowGap + Height(kids[0]);
            else
                stacked = kids.Count == 0 ? 0f : kids.Sum(Height) + ((kids.Count - 1) * rowGap);
            return height[id] = MathF.Max(own, stacked);
        }

        var placed = new Dictionary<int, (float X, float Y)>(ids.Count);
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
                ReorderSiblings();
            height.Clear();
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

                var key = new Dictionary<int, (float Y, float X)>();
                foreach (int child in list)
                {
                    var outside = branch[child]
                        .OrderBy(node => node)
                        .SelectMany(node => outgoing[node].Concat(incoming[node]))
                        .Where(n => members.Contains(n) && n != parent && !branch[child].Contains(n))
                        .ToList();
                    key[child] =
                        outside.Count == 0
                            ? (Middle(child), placed[child].X)
                            : (outside.Average(Middle), outside.Average(n => placed[n].X));
                }

                children[parent] = list.OrderBy(child => key[child].Y)
                    .ThenBy(child => key[child].X)
                    .ThenBy(child => rank[child])
                    .ToList();
            }
        }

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

        void LayOut()
        {
            void Put(int id, float x, float top)
            {
                placed[id] = (x, top);
                var kids = children[id];
                if (kids.Count == 1 && wraps.Contains(kids[0]))
                {
                    Put(kids[0], placed[runStartOf[kids[0]]].X, top + size(id).H + rowGap);
                    return;
                }

                float cursor = top;
                float childX = x + size(id).W + ChildGap(id);
                foreach (int child in kids)
                {
                    Put(child, childX, cursor);
                    cursor += Height(child) + rowGap;
                }
            }

            float band = 0f;
            foreach (int root in roots)
            {
                Put(root, 0f, band);
                band += Height(root) + rowGap;
            }

            // A join moves with its subtree to its parents' mean row. A constrained join never
            // passes the nearest constrained sibling above or below it in its parent's list, so
            // every ordered set keeps its order; an unconstrained one is free to go.
            foreach (int id in ids.Where(id => parentsOf[id].Count > 1).OrderBy(id => rank[id]))
            {
                float lowest = float.NegativeInfinity,
                    highest = float.PositiveInfinity;
                if (pinned.Contains(id))
                {
                    var siblings = children[HangParent(id)];
                    int at = siblings.IndexOf(id);
                    for (int k = at - 1; k >= 0; k--)
                    {
                        if (!pinned.Contains(siblings[k]))
                            continue;
                        lowest = placed[siblings[k]].Y + size(siblings[k]).H + rowGap;
                        break;
                    }

                    for (int k = at + 1; k < siblings.Count; k++)
                    {
                        if (!pinned.Contains(siblings[k]))
                            continue;
                        highest = placed[siblings[k]].Y - rowGap - size(id).H;
                        break;
                    }
                }

                float mean = parentsOf[id].Average(Middle) - (size(id).H / 2f);
                float target = MathF.Max(lowest, MathF.Min(highest, mean));
                MoveSubtree(id, target - placed[id].Y);
            }

            // Whatever now overlaps is pushed down, in row order, the later card moving: two cards
            // whose x ranges meet are in one column for this.
            var byRow = ids.OrderBy(id => placed[id].Y).ThenBy(id => rank[id]).ToList();
            for (int a = 0; a < byRow.Count; a++)
            {
                int id = byRow[a];
                var (x0, top) = placed[id];
                var (w0, h0) = size(id);
                for (int b = 0; b < a; b++)
                {
                    int other = byRow[b];
                    var (x1, y1) = placed[other];
                    var (w1, h1) = size(other);
                    if (x0 >= x1 + w1 || x1 >= x0 + w0)
                        continue;
                    if (top < y1 + h1 + rowGap && y1 < top + h0 + rowGap)
                        top = y1 + h1 + rowGap;
                }

                placed[id] = (x0, top);
            }
        }
    }
}
