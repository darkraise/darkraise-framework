namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The cascade: every subtree is a block — the node's card at the top-left, its children's blocks
/// to the right in rows of at most <c>childrenPerRow</c>, rank order left to right, rows top to
/// bottom, each row as tall as its tallest block — so siblings read like text and the order
/// (Y, then X) holds by construction. The code roots are the children of a virtual root at the
/// left. A join — a node with several parents — hangs off the deepest, last-ranked one and stays
/// in that block. Siblings the constraints do not pin are sorted toward what they link to outside
/// their branch — by row, then by column — so those links need not cross; that reads a first
/// layout, so the layout runs twice. With an edge spacing, the gap before a card's children grows to a channel
/// per link plus one.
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
        int childrenPerRow)
    {
        int perRow = Math.Max(1, childrenPerRow);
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

        // Orthogonal edges want a channel each in the gap before a card's children.
        float ChildGap(int id) =>
            edgeSpacing > 0f && children[id].Count > 1 ? MathF.Max(columnGap, (children[id].Count + 1) * edgeSpacing) : columnGap;

        var blockSize = new Dictionary<int, (float W, float H)>();

        (float W, float H) RowsSize(List<int> list)
        {
            float width = 0f, height = 0f;
            for (int start = 0; start < list.Count; start += perRow)
            {
                float rowWidth = 0f, rowHeight = 0f;
                for (int k = start; k < Math.Min(start + perRow, list.Count); k++)
                {
                    var (bw, bh) = BlockSize(list[k]);
                    rowWidth += (k > start ? columnGap : 0f) + bw;
                    rowHeight = MathF.Max(rowHeight, bh);
                }

                width = MathF.Max(width, rowWidth);
                height += (start > 0 ? rowGap : 0f) + rowHeight;
            }

            return (width, height);
        }

        (float W, float H) BlockSize(int id)
        {
            if (blockSize.TryGetValue(id, out var cached))
                return cached;
            var (w, h) = size(id);
            if (children[id].Count == 0)
                return blockSize[id] = (w, h);
            var (rw, rh) = RowsSize(children[id]);
            return blockSize[id] = (w + ChildGap(id) + rw, MathF.Max(h, rh));
        }

        var placed = new Dictionary<int, (float X, float Y)>(ids.Count);
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
                ReorderSiblings();
            blockSize.Clear();
            placed.Clear();
            PutRows(roots, 0f, 0f);
        }

        return placed;

        void PutRows(List<int> list, float x, float top)
        {
            float cursor = top;
            for (int start = 0; start < list.Count; start += perRow)
            {
                float cx = x, rowHeight = 0f;
                for (int k = start; k < Math.Min(start + perRow, list.Count); k++)
                {
                    Put(list[k], cx, cursor);
                    var (bw, bh) = BlockSize(list[k]);
                    cx += bw + columnGap;
                    rowHeight = MathF.Max(rowHeight, bh);
                }

                cursor += rowHeight + rowGap;
            }
        }

        void Put(int id, float x, float top)
        {
            placed[id] = (x, top);
            if (children[id].Count > 0)
                PutRows(children[id], x + size(id).W + ChildGap(id), top);
        }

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
