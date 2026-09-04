namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The gather pass: the core reserved every fan as a square and every ring as its box, so what it
/// left between them is slack. Each unit — a hub with its fan, a ring, any other card — slides
/// left as far as it can, then toward the mean row of the units it links to, stopping before one
/// of its cards comes within two gaps of another unit's card — one gap walls the router in between
/// a fan and its neighbour. A unit moves rigidly, so nothing inside a fan or a ring changes. A
/// move never inverts an ordered pair and never brings the ends of a flow link — one whose ends
/// arrive a column apart — closer than that column, so a chain ends two gaps behind what it flows
/// from and the cascade's columns survive. A wrapped chain link's ends stay a clearance apart in
/// Y: lifted level, a backward link has no corridor between them. Sweeps in rank order until nothing moves.
/// </summary>
internal static class OrganicGather
{
    private const int Sweeps = 8;

    private const float Clearance = 2f;

    internal static void Run(
        Dictionary<int, (float X, float Y)> positions,
        Func<int, (float W, float H)> size,
        List<int>[] outgoing,
        IReadOnlyList<(int U, int V)> pairs,
        int[] rank,
        float columnGap,
        float rowGap,
        IReadOnlyList<List<int>>? clusters
    )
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
        for (int i = 0; i < n; i++)
        {
            (px[i], py[i]) = positions[ids[i]];
            (w[i], h[i]) = size(ids[i]);
        }

        var unitOf = new int[n];
        Array.Fill(unitOf, -1);
        var units = new List<int[]>();
        foreach (var cluster in clusters ?? [])
        {
            var members = cluster
                .Where(index.ContainsKey)
                .Select(id => index[id])
                .Where(i => unitOf[i] < 0)
                .OrderBy(i => i)
                .ToArray();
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

        var neighbours = new List<int>[n];
        for (int i = 0; i < n; i++)
            neighbours[i] = [];
        var links = new List<(int A, int B)>();
        foreach (int a in ids)
        {
            foreach (int b in outgoing[a])
            {
                if (a == b || !index.TryGetValue(b, out int ib))
                    continue;
                int ia = index[a];
                neighbours[ia].Add(ib);
                neighbours[ib].Add(ia);
                if (unitOf[ia] != unitOf[ib])
                    links.Add((ia, ib));
            }
        }

        var ordered = new List<(int U, int V)>();
        foreach (var (u, v) in pairs)
            if (index.TryGetValue(u, out int iu) && index.TryGetValue(v, out int iv))
                ordered.Add((iu, iv));

        // A flow link keeps the sign it arrives with; 0 is not a flow link.
        int Flow(int a, int b)
        {
            if (px[a] + w[a] + columnGap <= px[b] + 0.01f)
                return 1;
            if (px[b] + w[b] + columnGap <= px[a] + 0.01f)
                return -1;
            return 0;
        }

        var flow = links.Select(l => Flow(l.A, l.B)).ToArray();

        float Cy(int i) => py[i] + (h[i] / 2f);

        // A wrapped chain link — its downstream end left of its upstream end — keeps its ends a
        // clearance apart in Y: lifted level, or nearly, a backward link has no corridor between
        // the two cards.
        bool Apart(int j)
        {
            var (a, b) = links[j];
            float clearY = rowGap * Clearance;
            return py[a] + h[a] + clearY <= py[b] || py[b] + h[b] + clearY <= py[a];
        }

        // A pair the placement already violates is the order repair's to fix; a move is refused
        // only when it breaks a pair that held before it.
        var held = new bool[ordered.Count + links.Count];
        var heldApart = new bool[links.Count];

        void Snapshot()
        {
            for (int j = 0; j < ordered.Count; j++)
            {
                var (u, v) = ordered[j];
                held[j] = py[v] > py[u] || (py[v] == py[u] && px[v] > px[u]);
            }

            for (int j = 0; j < links.Count; j++)
            {
                held[ordered.Count + j] = flow[j] == 0 || Flow(links[j].A, links[j].B) == flow[j];
                heldApart[j] = flow[j] < 0 && Apart(j);
            }
        }

        bool Sorted()
        {
            for (int j = 0; j < ordered.Count; j++)
            {
                var (u, v) = ordered[j];
                if (held[j] && !(py[v] > py[u] || (py[v] == py[u] && px[v] > px[u])))
                    return false;
            }

            for (int j = 0; j < links.Count; j++)
            {
                if (held[ordered.Count + j] && flow[j] != 0 && Flow(links[j].A, links[j].B) != flow[j])
                    return false;
                if (heldApart[j] && !Apart(j))
                    return false;
            }

            return true;
        }

        // How far the unit can slide along one axis toward the wanted offset before a member's
        // card, grown by the clearance, meets another unit's card.
        float Room(int[] members, bool alongX, float want)
        {
            float room = MathF.Abs(want);
            float sign = MathF.Sign(want);
            float clearX = columnGap * Clearance,
                clearY = rowGap * Clearance;
            if (alongX)
            {
                // A flow link holds its column: the downstream end never comes within a gap of
                // the upstream end's far edge.
                int unit = unitOf[members[0]];
                for (int j = 0; j < links.Count; j++)
                {
                    if (flow[j] == 0)
                        continue;
                    var (a, b) = links[j];
                    (int up, int down) = flow[j] > 0 ? (a, b) : (b, a);
                    bool closing = unitOf[down] == unit ? sign < 0 : unitOf[up] == unit && sign > 0;
                    if (closing)
                        room = MathF.Min(room, MathF.Max(0f, px[down] - columnGap - (px[up] + w[up])));
                }
            }

            foreach (int i in members)
            {
                for (int o = 0; o < n; o++)
                {
                    if (unitOf[o] == unitOf[i])
                        continue;
                    // Only a card wholly past the mover on this axis blocks: at its distance, or
                    // outright when it is already inside the clearance — the separation pass
                    // leaves cards one gap apart — or the unit would slide through it. A card
                    // beside the mover (a sibling in the same column) is not in the way.
                    if (alongX)
                    {
                        if (py[i] >= py[o] + h[o] + clearY || py[o] >= py[i] + h[i] + clearY)
                            continue;
                        bool ahead = sign > 0 ? px[o] >= px[i] + w[i] : px[o] + w[o] <= px[i];
                        if (!ahead)
                            continue;
                        float d = sign > 0 ? px[o] - clearX - (px[i] + w[i]) : px[i] - clearX - (px[o] + w[o]);
                        room = MathF.Min(room, MathF.Max(0f, d));
                    }
                    else
                    {
                        if (px[i] >= px[o] + w[o] + clearX || px[o] >= px[i] + w[i] + clearX)
                            continue;
                        bool ahead = sign > 0 ? py[o] >= py[i] + h[i] : py[o] + h[o] <= py[i];
                        if (!ahead)
                            continue;
                        float d = sign > 0 ? py[o] - clearY - (py[i] + h[i]) : py[i] - clearY - (py[o] + h[o]);
                        room = MathF.Min(room, MathF.Max(0f, d));
                    }
                }
            }

            return MathF.Max(0f, room) * sign;
        }

        void Move(int[] members, float dx, float dy)
        {
            foreach (int i in members)
            {
                px[i] += dx;
                py[i] += dy;
            }
        }

        bool Try(int[] members, bool alongX, float want)
        {
            Snapshot();
            float step = Room(members, alongX, want);
            for (int attempt = 0; attempt < 4 && MathF.Abs(step) >= 1f; attempt++)
            {
                float dx = alongX ? MathF.Round(step) : 0f;
                float dy = alongX ? 0f : MathF.Round(step);
                if (dx == 0f && dy == 0f)
                    return false;
                Move(members, dx, dy);
                if (Sorted())
                    return true;
                Move(members, -dx, -dy);
                step /= 2f;
            }

            return false;
        }

        var order = units
            .Select((members, u) => (Unit: u, Rank: members.Min(i => rank[ids[i]])))
            .OrderBy(t => t.Rank)
            .ThenBy(t => t.Unit)
            .Select(t => t.Unit)
            .ToList();
        for (int sweep = 0; sweep < Sweeps; sweep++)
        {
            bool moved = false;
            foreach (int u in order)
            {
                var members = units[u];
                float ty = 0f;
                int outside = 0;
                foreach (int i in members)
                {
                    foreach (int o in neighbours[i])
                    {
                        if (unitOf[o] == u)
                            continue;
                        ty += Cy(o) - Cy(i);
                        outside++;
                    }
                }

                float left = members.Min(i => px[i]);
                if (left >= 1f && Try(members, true, -left))
                    moved = true;
                if (outside == 0)
                    continue;

                ty /= outside;
                if (MathF.Abs(ty) >= 1f && Try(members, false, ty))
                    moved = true;
            }

            if (!moved)
                break;
        }

        for (int i = 0; i < n; i++)
            positions[ids[i]] = (px[i], py[i]);
    }
}
