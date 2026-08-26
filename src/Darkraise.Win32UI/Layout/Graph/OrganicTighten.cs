namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The tightening pass the organic layout runs last. The cascade and the rings leave every
/// branch at arm's length; this pulls each node toward what it links to — and, faintly, toward
/// the middle of the drawing — as long as the picture gets no worse. Worse is a weighted sum: a
/// card over a card costs most, a link over a card next, a link crossing a link next, and link
/// length least, so a node moves closer to its neighbours only through space where nothing is
/// drawn. A candidate that would invert any ordered pair the node belongs to is never tried. A
/// cluster — a hub with its fan, a ring — moves as one piece. A link whose ends arrive a column
/// apart is a flow link and stays one: length alone would rather have every child under its
/// parent, and the cascade's columns would fold into a stack. Incremental: only the moved
/// node's card and links are re-scored, so a candidate costs O(links + cards).
/// </summary>
internal static class OrganicTighten
{
    private const float OverlapCost = 100_000f;

    private const float OcclusionCost = 1_000f;

    private const float CrossingCost = 200f;

    private const float LengthCost = 1f;

    private const float GravityCost = 0.15f;

    internal static void Run(
        Dictionary<int, (float X, float Y)> positions,
        Func<int, (float W, float H)> size,
        List<int>[] outgoing,
        IReadOnlyList<(int U, int V)> pairs,
        int[] rank,
        float columnGap,
        float rowGap,
        IReadOnlyList<List<int>>? clusters,
        int rounds)
    {
        var ids = positions.Keys.OrderBy(id => rank[id]).ThenBy(id => id).ToList();
        int n = ids.Count;
        if (n < 2)
            return;

        var index = new Dictionary<int, int>(n);
        for (int i = 0; i < n; i++)
            index[ids[i]] = i;
        var px = new float[n];
        var py = new float[n];
        var w = new float[n];
        var h = new float[n];
        var cx = new float[n];
        var cy = new float[n];
        for (int i = 0; i < n; i++)
        {
            (px[i], py[i]) = positions[ids[i]];
            (w[i], h[i]) = size(ids[i]);
            cx[i] = px[i] + (w[i] / 2f);
            cy[i] = py[i] + (h[i] / 2f);
        }

        var linkA = new List<int>();
        var linkB = new List<int>();
        var incident = new List<int>[n];
        var neighbours = new List<int>[n];
        for (int i = 0; i < n; i++)
        {
            incident[i] = [];
            neighbours[i] = [];
        }

        foreach (int a in ids)
        {
            if (!index.TryGetValue(a, out int ia))
                continue;
            foreach (int b in outgoing[a])
            {
                if (a == b || !index.TryGetValue(b, out int ib))
                    continue;
                incident[ia].Add(linkA.Count);
                incident[ib].Add(linkA.Count);
                neighbours[ia].Add(ib);
                neighbours[ib].Add(ia);
                linkA.Add(ia);
                linkB.Add(ib);
            }
        }

        int m = linkA.Count;
        var la = linkA.ToArray();
        var lb = linkB.ToArray();

        var ordered = new List<(int U, int V)>[n];
        for (int i = 0; i < n; i++)
            ordered[i] = [];
        foreach (var (u, v) in pairs)
        {
            if (!index.TryGetValue(u, out int iu) || !index.TryGetValue(v, out int iv))
                continue;
            ordered[iu].Add((iu, iv));
            ordered[iv].Add((iu, iv));
        }

        var unitOf = new int[n];
        Array.Fill(unitOf, -1);
        var units = new List<int[]>();
        foreach (var cluster in clusters ?? [])
        {
            var members = cluster.Where(index.ContainsKey).Select(id => index[id]).Where(i => unitOf[i] < 0).OrderBy(i => i).ToArray();
            if (members.Length == 0)
                continue;
            foreach (int i in members)
                unitOf[i] = units.Count;
            units.Add(members);
        }

        for (int i = 0; i < n; i++)
        {
            if (unitOf[i] >= 0)
                continue;
            unitOf[i] = units.Count;
            units.Add([i]);
        }

        bool Sorted(int u, int v) => py[v] > py[u] || (py[v] == py[u] && px[v] > px[u]);

        // +1: the target lies a column right of the source; -1: a column left (a folded chain);
        // 0: not a flow link. Fixed from the geometry the pass is given.
        int Flow(int link)
        {
            int a = la[link], b = lb[link];
            if (px[a] + w[a] + columnGap <= px[b] + 0.01f)
                return 1;
            if (px[b] + w[b] + columnGap <= px[a] + 0.01f)
                return -1;
            return 0;
        }

        var flow = new int[m];
        for (int j = 0; j < m; j++)
            flow[j] = unitOf[la[j]] == unitOf[lb[j]] ? 0 : Flow(j);

        bool Flows(int link) => flow[link] == 0 || Flow(link) == flow[link];

        bool Hits(int link, int card)
        {
            int a = la[link], b = lb[link];
            if (a == card || b == card)
                return false;
            float ax = cx[a], ay = cy[a], bx = cx[b], by = cy[b];
            float left = px[card], top = py[card], right = left + w[card], bottom = top + h[card];
            if (MathF.Max(ax, bx) <= left || MathF.Min(ax, bx) >= right || MathF.Max(ay, by) <= top || MathF.Min(ay, by) >= bottom)
                return false;
            return SegmentHitsCard((ax, ay), (bx, by), (px[card], py[card]), (w[card], h[card]));
        }

        bool Crosses(int link, int other)
        {
            int a = la[link], b = lb[link], c = la[other], d = lb[other];
            if (a == c || a == d || b == c || b == d)
                return false;
            if (MathF.Max(cx[a], cx[b]) < MathF.Min(cx[c], cx[d]) || MathF.Max(cx[c], cx[d]) < MathF.Min(cx[a], cx[b]))
                return false;
            if (MathF.Max(cy[a], cy[b]) < MathF.Min(cy[c], cy[d]) || MathF.Max(cy[c], cy[d]) < MathF.Min(cy[a], cy[b]))
                return false;
            return SegmentsCross((cx[a], cy[a]), (cx[b], cy[b]), (cx[c], cy[c]), (cx[d], cy[d]));
        }

        float Local(int i)
        {
            float cost = 0f;
            float x = px[i], y = py[i], wi = w[i], hi = h[i];
            for (int o = 0; o < n; o++)
            {
                if (o == i)
                    continue;
                if (x < px[o] + w[o] + columnGap && px[o] < x + wi + columnGap && y < py[o] + h[o] + rowGap && py[o] < y + hi + rowGap)
                    cost += OverlapCost;
            }

            foreach (int link in incident[i])
            {
                int a = la[link], b = lb[link];
                float dx = cx[a] - cx[b], dy = cy[a] - cy[b];
                cost += LengthCost * MathF.Sqrt((dx * dx) + (dy * dy));
                for (int o = 0; o < n; o++)
                    if (Hits(link, o))
                        cost += OcclusionCost;
                for (int j = 0; j < m; j++)
                    if (j != link && Crosses(link, j))
                        cost += CrossingCost;
            }

            for (int j = 0; j < m; j++)
                if (Hits(j, i))
                    cost += OcclusionCost;

            return cost;
        }

        void Move(int i, float sx, float sy)
        {
            px[i] += sx;
            py[i] += sy;
            cx[i] += sx;
            cy[i] += sy;
        }

        for (int round = 0; round < rounds; round++)
        {
            float gx = 0f, gy = 0f;
            for (int i = 0; i < n; i++)
            {
                gx += cx[i];
                gy += cy[i];
            }

            gx /= n;
            gy /= n;
            bool moved = false;

            foreach (var members in units)
            {
                float ucx = 0f, ucy = 0f;
                foreach (int i in members)
                {
                    ucx += cx[i];
                    ucy += cy[i];
                }

                ucx /= members.Length;
                ucy /= members.Length;

                float tx = 0f, ty = 0f;
                int outside = 0;
                foreach (int i in members)
                    foreach (int o in neighbours[i])
                        if (unitOf[o] != unitOf[i])
                        {
                            tx += cx[o];
                            ty += cy[o];
                            outside++;
                        }

                float dx = 0f, dy = 0f;
                if (outside > 0)
                {
                    dx = (tx / outside) - ucx;
                    dy = (ty / outside) - ucy;
                }

                float pull = MathF.Sqrt((dx * dx) + (dy * dy));
                float ggx = gx - ucx, ggy = gy - ucy;
                float gravity = MathF.Sqrt((ggx * ggx) + (ggy * ggy));
                float before = GravityCost * gravity * members.Length;
                foreach (int i in members)
                    before += Local(i);

                // Half way, a gap, and each axis alone, toward the neighbours; then toward the
                // middle, and straight up or across when the middle lies that way, so a piece
                // slides along an obstacle into free space. The first improvement wins.
                var candidates = new List<(float X, float Y)>(8);
                if (pull > 1f)
                {
                    candidates.Add((MathF.Round(dx / 2f), MathF.Round(dy / 2f)));
                    candidates.Add((MathF.Round(dx / pull * columnGap), MathF.Round(dy / pull * rowGap)));
                    candidates.Add((MathF.Round(dx / 2f), 0f));
                    candidates.Add((0f, MathF.Round(dy / 2f)));
                }

                if (gravity > 1f)
                {
                    candidates.Add((MathF.Round(ggx / gravity * columnGap), MathF.Round(ggy / gravity * rowGap)));
                    if (MathF.Abs(ggy) > rowGap)
                        candidates.Add((0f, ggy < 0f ? -rowGap : rowGap));
                    if (MathF.Abs(ggx) > columnGap)
                        candidates.Add((ggx < 0f ? -columnGap : columnGap, 0f));
                }

                foreach (var (sx, sy) in candidates)
                {
                    if (sx == 0f && sy == 0f)
                        continue;
                    bool inside = true;
                    foreach (int i in members)
                        if (px[i] + sx < 0f || py[i] + sy < 0f)
                            inside = false;
                    if (!inside)
                        continue;

                    foreach (int i in members)
                        Move(i, sx, sy);

                    bool sorted = true;
                    foreach (int i in members)
                    {
                        foreach (var (u, v) in ordered[i])
                            if (!Sorted(u, v))
                                sorted = false;
                        foreach (int link in incident[i])
                            if (!Flows(link))
                                sorted = false;
                    }

                    if (sorted)
                    {
                        float ncx = ucx + sx, ncy = ucy + sy;
                        float after = GravityCost * MathF.Sqrt(((gx - ncx) * (gx - ncx)) + ((gy - ncy) * (gy - ncy))) * members.Length;
                        foreach (int i in members)
                            after += Local(i);
                        if (after < before - 0.5f)
                        {
                            moved = true;
                            break;
                        }
                    }

                    foreach (int i in members)
                        Move(i, -sx, -sy);
                }
            }

            if (!moved)
                break;
        }

        for (int i = 0; i < n; i++)
            positions[ids[i]] = (px[i], py[i]);
    }

    /// <summary>Whether a segment passes through a card's box (touching an edge does not count).</summary>
    internal static bool SegmentHitsCard((float X, float Y) a, (float X, float Y) b, (float X, float Y) card, (float W, float H) size)
    {
        float left = card.X, top = card.Y, right = card.X + size.W, bottom = card.Y + size.H;
        float t0 = 0f, t1 = 1f;
        float dx = b.X - a.X, dy = b.Y - a.Y;
        foreach (var (p, q) in new[] { (-dx, a.X - left), (dx, right - a.X), (-dy, a.Y - top), (dy, bottom - a.Y) })
        {
            if (p == 0f)
            {
                if (q <= 0f)
                    return false;
                continue;
            }

            float r = q / p;
            if (p < 0f)
            {
                if (r > t1)
                    return false;
                if (r > t0)
                    t0 = r;
            }
            else
            {
                if (r < t0)
                    return false;
                if (r < t1)
                    t1 = r;
            }
        }

        return t1 - t0 > 0.001f;
    }

    private static bool SegmentsCross((float X, float Y) a, (float X, float Y) b, (float X, float Y) c, (float X, float Y) d)
    {
        static float Side((float X, float Y) p, (float X, float Y) q, (float X, float Y) r) => ((q.X - p.X) * (r.Y - p.Y)) - ((q.Y - p.Y) * (r.X - p.X));
        float d1 = Side(a, b, c), d2 = Side(a, b, d), d3 = Side(c, d, a), d4 = Side(c, d, b);
        return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
    }
}
