namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The order repair. For every constraint (before, after), if <c>after</c> does not sort strictly
/// after <c>before</c> under (Y, then X), put it on <c>before</c>'s row one unit to the right; then
/// break every exact tie by one unit of X on the later-ranked key. A constraint pass is
/// topological when the pairs run in rank order and every pair points to a later rank, so only
/// the tie pass can re-break a pair, and positions only ever grow, so the loop settles. Returns
/// whether it did within the guard; a false must be treated as a refusal by the caller.
/// <para/>
/// The public overload is the one a consumer runs in its OWN integer coordinates after converting
/// a result, because unit conversion can round two distinct rows together. The internal float
/// overload is what styles that are not order-safe by construction run before returning.
/// </summary>
public static class LayoutOrderRepair
{
    /// <summary>
    /// Repairs <paramref name="positions"/> in place, in the caller's own integer coordinates, moving a node one unit at
    /// a time.
    /// </summary>
    /// <typeparam name="TKey">The node id type.</typeparam>
    /// <param name="positions">The positions to repair, keyed by node id; every moved node is written back.</param>
    /// <param name="constraints">The (before, after) order constraints; a pair naming a key that is not in
    /// <paramref name="positions"/> is skipped.</param>
    /// <param name="rank">Every key of <paramref name="positions"/> in rank order; an exact tie moves the later-ranked
    /// key.</param>
    /// <returns>True when the repair settled within the guard; false must be treated as a refusal.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">A key of <paramref name="positions"/> is not in <paramref name="rank"/>.</exception>
    public static bool Apply<TKey>(
        IDictionary<TKey, (int X, int Y)> positions,
        IReadOnlyList<(TKey Before, TKey After)> constraints,
        IReadOnlyList<TKey> rank
    )
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(constraints);
        ArgumentNullException.ThrowIfNull(rank);

        var rankOf = RankOf(positions.Keys, rank);
        var pairs = constraints
            .Where(p => positions.ContainsKey(p.Before) && positions.ContainsKey(p.After))
            .OrderBy(p => rankOf[p.Before])
            .ThenBy(p => rankOf[p.After])
            .ToList();
        var byRank = positions.Keys.OrderBy(k => rankOf[k]).ToList();

        int guard = pairs.Count + positions.Count;
        for (int pass = 0; pass <= guard; pass++)
        {
            bool changed = false;
            foreach (var (u, v) in pairs)
            {
                var pu = positions[u];
                var pv = positions[v];
                if (pv.Y > pu.Y || (pv.Y == pu.Y && pv.X > pu.X))
                    continue;
                positions[v] = (pu.X + 1, pu.Y);
                changed = true;
            }

            var seen = new HashSet<(int, int)>();
            foreach (var key in byRank)
            {
                var p = positions[key];
                while (!seen.Add(p))
                {
                    p = (p.X + 1, p.Y);
                    changed = true;
                }

                positions[key] = p;
            }

            if (!changed)
                return true;
        }

        return false;
    }

    /// <param name="positions">The positions to repair, keyed by node id.</param>
    /// <param name="constraints">The order constraints to satisfy.</param>
    /// <param name="rank">The node ids in rank order.</param>
    /// <param name="unit">The spacing unit.</param>
    /// <param name="repaired">The number of nodes moved.</param>
    /// <param name="rowStep">When given, a violator goes to the row below <c>before</c> — its top plus
    /// this much — instead of beside it, so a card of the same size does not land on top of it.</param>
    internal static bool Apply(
        Dictionary<string, GraphPoint> positions,
        IReadOnlyList<LayoutOrderConstraint> constraints,
        IReadOnlyList<string> rank,
        float unit,
        out int repaired,
        Func<string, float>? rowStep = null
    )
    {
        var rankOf = RankOf(positions.Keys, rank);
        var pairs = constraints
            .Where(c => positions.ContainsKey(c.BeforeId) && positions.ContainsKey(c.AfterId))
            .OrderBy(c => rankOf[c.BeforeId])
            .ThenBy(c => rankOf[c.AfterId])
            .ToList();
        var byRank = positions.Keys.OrderBy(k => rankOf[k]).ToList();
        var initial = byRank.ToDictionary(k => k, k => positions[k]);

        bool settled = false;
        int guard = pairs.Count + positions.Count;
        for (int pass = 0; pass <= guard; pass++)
        {
            bool changed = false;
            foreach (var pair in pairs)
            {
                var pu = positions[pair.BeforeId];
                var pv = positions[pair.AfterId];
                if (pv.Y > pu.Y || (pv.Y == pu.Y && pv.X > pu.X))
                    continue;
                positions[pair.AfterId] = rowStep is null
                    ? new GraphPoint(pu.X + unit, pu.Y)
                    : new GraphPoint(pu.X, pu.Y + rowStep(pair.BeforeId));
                changed = true;
            }

            var seen = new HashSet<GraphPoint>();
            foreach (var key in byRank)
            {
                var p = positions[key];
                while (!seen.Add(p))
                {
                    p = new GraphPoint(p.X + unit, p.Y);
                    changed = true;
                }

                positions[key] = p;
            }

            if (!changed)
            {
                settled = true;
                break;
            }
        }

        repaired = byRank.Count(k => positions[k] != initial[k]);
        return settled;
    }

    /// <summary>
    /// The last word on overlap, run after the order repair has moved whatever it had to. Repair
    /// puts a violator one unit beside its predecessor and breaks ties by one unit, so a style
    /// that had to repair reaches the caller with boxes stacked. This pass separates strictly
    /// along X: two boxes overlap only when they overlap on both axes, so an X-only move always
    /// settles it, and Y is never touched. It is a sweep in (anchor X, then rank) order — the
    /// anchor, not the footprint, because the order comparator reads the anchor and a child can
    /// hang west of it — that only ever moves a box east, past every already-placed box it
    /// overlaps vertically and, for a box on the same anchor row, past that box's anchor by a
    /// unit. A box therefore never passes one that started west of it, so no (Y, then X) order
    /// can change. <paramref name="gap"/> is what the push leaves between two boxes in X; the
    /// write-back rounds up, so a pushed box never lands short of its clearance. Only boxes that
    /// moved are written back. Returns how many anchors moved.
    /// </summary>
    internal static int SeparateAcross(LayoutGraph graph, Dictionary<string, GraphPoint> positions, float gap)
    {
        var anchors = graph.Anchors;
        int n = anchors.Count;
        if (n < 2)
            return 0;

        // Floor of one unit, not zero: a zero-spacing option would otherwise leave two pushed
        // boxes flush, which the geometry gate reads as an overlap.
        gap = MathF.Max(1f, gap);
        var left = new float[n];
        var top = new float[n];
        var w = new float[n];
        var h = new float[n];
        var boxX = new float[n];
        var anchorX = new float[n];
        var anchorY = new float[n];
        for (int i = 0; i < n; i++)
        {
            var box = graph.Footprint(anchors[i].Id);
            var at = positions[anchors[i].Id];
            anchorX[i] = at.X;
            anchorY[i] = at.Y;
            left[i] = at.X + box.X;
            top[i] = at.Y + box.Y;
            w[i] = box.Width;
            h[i] = box.Height;
            boxX[i] = box.X;
        }

        var order = Enumerable.Range(0, n).ToArray();
        Array.Sort(
            order,
            (a, b) =>
            {
                int byX = anchorX[a].CompareTo(anchorX[b]);
                return byX != 0 ? byX : a.CompareTo(b);
            }
        );

        int changed = 0;
        var placed = new List<int>(n);
        foreach (int i in order)
        {
            float x = left[i];
            foreach (int j in placed)
            {
                if (top[j] + h[j] > top[i] && top[i] + h[i] > top[j])
                    x = MathF.Max(x, left[j] + w[j] + gap);
                if (anchorY[j] == anchorY[i])
                    x = MathF.Max(x, anchorX[j] + 1f + boxX[i]);
            }

            if (x != left[i])
            {
                float at = MathF.Ceiling(x - boxX[i]);
                anchorX[i] = at;
                left[i] = at + boxX[i];
                changed++;
                positions[anchors[i].Id] = new GraphPoint(at, positions[anchors[i].Id].Y);
            }

            placed.Add(i);
        }

        return changed;
    }

    private static Dictionary<TKey, int> RankOf<TKey>(IEnumerable<TKey> keys, IReadOnlyList<TKey> rank)
        where TKey : notnull
    {
        var rankOf = new Dictionary<TKey, int>(rank.Count);
        for (int i = 0; i < rank.Count; i++)
            rankOf[rank[i]] = i;
        foreach (var key in keys)
            if (!rankOf.ContainsKey(key))
                throw new ArgumentException($"Position key '{key}' is not in the rank list.", nameof(rank));
        return rankOf;
    }
}
