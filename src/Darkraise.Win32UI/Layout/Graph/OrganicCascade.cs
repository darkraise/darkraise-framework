namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The cascade: every subtree is a block — its head card at the top-left, then its items in rows
/// to the right: the run of single children after the head, then the last card's child blocks,
/// in order. A row wraps when the next item would cross the block's budget — the square root of
/// the subtree's card area times the target aspect — except that a single card never wraps a row
/// holding fewer than four items, so a handful of cards stays a row; a block of several cards
/// may wrap any row that holds something. A block — and so the band — comes out near the aspect
/// whatever the card size, and a chain snakes instead of running straight right; with an edge
/// spacing, the gap before a wrapped row holds a channel per link entering it plus one. Rows descend and items increase in X within a row, so the order
/// (Y, then X) holds by construction for siblings, which are consecutive items. The code roots
/// are the items of a virtual root at the left. A join — a node with several parents — hangs off
/// the deepest, last-ranked one and stays in that block. Siblings the constraints do not pin are
/// sorted toward what they link to outside their branch — by row, then by column — so those
/// links need not cross; that reads a first layout, so the layout runs twice. With an edge
/// spacing, the gap after a card with several children grows to a channel per link plus one.
/// </summary>
internal static class OrganicCascade
{
    internal const float DefaultAspectRatio = 1.6f;

    private const int MinItemsPerRow = 4;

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
        float aspectRatio)
    {
        float aspect = aspectRatio > 0f ? aspectRatio : DefaultAspectRatio;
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

        // Orthogonal edges want a channel each in the gap after a card with several children.
        float ChildGap(int id) =>
            edgeSpacing > 0f && children[id].Count > 1 ? MathF.Max(columnGap, (children[id].Count + 1) * edgeSpacing) : columnGap;

        var area = new Dictionary<int, double>();
        double Area(int id)
        {
            if (area.TryGetValue(id, out double a))
                return a;
            var (w, h) = size(id);
            a = (double)(w + columnGap) * (h + rowGap);
            foreach (int child in children[id])
                a += Area(child);
            return area[id] = a;
        }

        List<int> Sequence(int head)
        {
            var seq = new List<int> { head };
            int cur = head;
            while (children[cur].Count == 1)
            {
                cur = children[cur][0];
                seq.Add(cur);
            }

            return seq;
        }

        var placed = new Dictionary<int, (float X, float Y)>(ids.Count);
        var blockSize = new Dictionary<int, (float W, float H)>();

        (float W, float H) BlockSize(int head)
        {
            if (blockSize.TryGetValue(head, out var cached))
                return cached;
            return blockSize[head] = Lay(head, 0f, 0f, commit: false);
        }

        // Lays the block whose head is `head` with its top-left at (x0, y0) and returns its size;
        // without commit it only measures.
        (float W, float H) Lay(int head, float x0, float y0, bool commit)
        {
            var seq = Sequence(head);
            int last = seq[^1];
            var (hw, hh) = size(head);
            var items = new List<(int Id, bool Block, bool Card, float W, float H, float GapAfter)>();
            for (int k = 1; k < seq.Count; k++)
            {
                var (w, h) = size(seq[k]);
                items.Add((seq[k], false, true, w, h, ChildGap(seq[k])));
            }

            foreach (int child in children[last])
            {
                var (bw, bh) = BlockSize(child);
                items.Add((child, true, children[child].Count == 0, bw, bh, columnGap));
            }

            if (commit)
                placed[head] = (x0, y0);

            float gridX = hw + ChildGap(head);
            float budget = MathF.Max((float)Math.Sqrt(Area(head) * aspect), gridX + (items.Count == 0 ? 0f : items.Max(i => i.W)));

            // Rows first: which items share one, and where each item sits in it.
            var rows = new List<List<(int Index, float X)>>();
            var row = new List<(int Index, float X)>();
            float rowX = gridX, gapBefore = 0f;
            for (int k = 0; k < items.Count; k++)
            {
                var item = items[k];
                if (row.Count >= (item.Card ? MinItemsPerRow : 1) && rowX + gapBefore + item.W > budget)
                {
                    rows.Add(row);
                    row = [];
                    rowX = gridX;
                    gapBefore = 0f;
                }

                float ix = rowX + gapBefore;
                row.Add((k, ix));
                rowX = ix + item.W;
                gapBefore = item.GapAfter;
            }

            if (row.Count > 0)
                rows.Add(row);

            // Then the rows down the block. Every item in a wrapped row is entered by a link
            // from above — the chain's previous card or the head — and with an edge spacing the
            // gap before that row holds a channel per link plus one, as the child gap does.
            float rowTop = 0f, bottom = hh, width = hw;
            for (int r = 0; r < rows.Count; r++)
            {
                if (r > 0)
                    rowTop = bottom + (edgeSpacing > 0f ? MathF.Max(rowGap, (rows[r].Count + 1) * edgeSpacing) : rowGap);
                float rowHeight = r == 0 ? hh : 0f;
                foreach (var (k, ix) in rows[r])
                {
                    var item = items[k];
                    if (commit)
                    {
                        if (item.Block)
                            Lay(item.Id, x0 + ix, y0 + rowTop, commit: true);
                        else
                            placed[item.Id] = (x0 + ix, y0 + rowTop);
                    }

                    rowHeight = MathF.Max(rowHeight, item.H);
                    width = MathF.Max(width, ix + item.W);
                }

                bottom = MathF.Max(bottom, rowTop + rowHeight);
            }

            return (width, bottom);
        }

        // The roots are the items of a virtual root with no head: same rows, from the band's area.
        void LayRoots()
        {
            double total = roots.Sum(Area);
            float widest = roots.Count == 0 ? 0f : roots.Max(r => BlockSize(r).W);
            float budget = MathF.Max((float)Math.Sqrt(total * aspect), widest);
            float rowX = 0f, rowTop = 0f, rowHeight = 0f, bottom = 0f;
            int inRow = 0;
            foreach (int root in roots)
            {
                var (bw, bh) = BlockSize(root);
                float gapBefore = inRow > 0 ? columnGap : 0f;
                if (inRow >= (children[root].Count == 0 ? MinItemsPerRow : 1) && rowX + gapBefore + bw > budget)
                {
                    rowTop = bottom + rowGap;
                    rowX = 0f;
                    rowHeight = 0f;
                    inRow = 0;
                    gapBefore = 0f;
                }

                float ix = rowX + gapBefore;
                Lay(root, ix, rowTop, commit: true);
                rowX = ix + bw;
                rowHeight = MathF.Max(rowHeight, bh);
                bottom = MathF.Max(bottom, rowTop + rowHeight);
                inRow++;
            }
        }

        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
                ReorderSiblings();
            area.Clear();
            blockSize.Clear();
            placed.Clear();
            LayRoots();
        }

        return placed;

        (float Y, float X) Middle(int id) => (placed[id].Y + (size(id).H / 2f), placed[id].X + (size(id).W / 2f));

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
                for (int i = 0; i < list.Count; i++)
                {
                    int child = list[i];
                    var outside = branch[child]
                        .OrderBy(node => node)
                        .SelectMany(node => outgoing[node].Concat(incoming[node]))
                        .Where(n => members.Contains(n) && n != parent && !branch[child].Contains(n))
                        .ToList();
                    key[child] = outside.Count == 0 ? Middle(child) : (outside.Average(n => Middle(n).Y), outside.Average(n => Middle(n).X));
                }

                children[parent] = list.OrderBy(child => key[child].Y).ThenBy(child => key[child].X).ThenBy(child => rank[child]).ToList();
            }
        }
    }
}
