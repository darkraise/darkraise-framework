namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The force side of the organic layout, and the geometry it shares with the cascade path: a
/// deterministic spring–repulsion simulation over cards (for consumers of the old path) and over
/// rigid bodies, overlap separation, shrink-wrap compaction, rings, and the spokes on their hubs'
/// fans. Flat arrays indexed by rank
/// inside the simulation: the pair loop is O(n²) per iteration.
/// </summary>
internal static class OrganicSimulation
{
    internal const int Iterations = 200;

    private const float SpringStrength = 0.02f;

    // Repulsion is derived from the spring so a lone linked pair rests at about 1.25 spring
    // lengths for any card size: the closed form is (d - L) * k = R / d², and R = 0.006 L³ puts
    // d there for k = 0.02.
    internal const float RepulsionPerSpringCubed = 0.006f;

    // Repulsion is local: beyond this many spring lengths a pair ignores each other, or a single
    // spring cannot hold a node against the sum of a large component.
    private const float RepulsionRangeInSprings = 2.5f;

    private const float RepulsionCap = 40f;

    private const float FlowStrength = 0.05f;

    private const float GravityStrength = 0.002f;

    private const float InitialStep = 24f;

    internal const int OverlapPasses = 50;

    private const float CompactFactor = 0.8f;

    internal const int CompactRounds = 8;

    /// <summary>
    /// Force simulation over one component, seeded on a diagonal in rank order (no randomness):
    /// springs at the spring length, repulsion with a local cutoff, gravity toward the centroid,
    /// and a flow bias along a snake — within a fold row a target belongs beside its source (right
    /// on even rows, left on odd), across a fold a row below.
    /// </summary>
    internal static Dictionary<int, (float X, float Y)> Simulate(
        List<int> ids,
        List<int>[] outgoing,
        int[] rank,
        float springLength,
        float repulsionStrength,
        Dictionary<int, int> depth,
        float rowStep,
        int foldColumns)
    {
        var order = ids.OrderBy(id => rank[id]).ThenBy(id => id).ToArray();
        int n = order.Length;
        var index = new Dictionary<int, int>(n);
        for (int i = 0; i < n; i++)
            index[order[i]] = i;

        var x = new float[n];
        var y = new float[n];
        for (int i = 0; i < n; i++)
        {
            x[i] = i * springLength;
            y[i] = i * springLength;
        }

        var links = new List<(int A, int B)>();
        for (int i = 0; i < n; i++)
            foreach (int target in outgoing[order[i]])
                if (index.TryGetValue(target, out int j))
                    links.Add((i, j));

        var fx = new float[n];
        var fy = new float[n];
        float range2 = RepulsionRangeInSprings * springLength * RepulsionRangeInSprings * springLength;
        for (int step = 0; step < Iterations; step++)
        {
            float cooling = InitialStep * (1f - ((float)step / Iterations));
            Array.Clear(fx);
            Array.Clear(fy);

            float cx = 0f, cy = 0f;
            for (int i = 0; i < n; i++)
            {
                cx += x[i];
                cy += y[i];
            }

            cx /= n;
            cy /= n;

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    float dx = x[j] - x[i];
                    float dy = y[j] - y[i];
                    float d2 = MathF.Max((dx * dx) + (dy * dy), 1f);
                    if (d2 > range2)
                        continue;
                    float d = MathF.Sqrt(d2);
                    float push = MathF.Min(repulsionStrength / d2, RepulsionCap) / d;
                    fx[i] -= push * dx;
                    fy[i] -= push * dy;
                    fx[j] += push * dx;
                    fy[j] += push * dy;
                }

                fx[i] += (cx - x[i]) * GravityStrength;
                fy[i] += (cy - y[i]) * GravityStrength;
            }

            foreach (var (a, b) in links)
            {
                float dx = x[b] - x[a];
                float dy = y[b] - y[a];
                float d = MathF.Max(MathF.Sqrt((dx * dx) + (dy * dy)), 1f);
                float pull = (d - springLength) * SpringStrength / d;
                fx[a] += pull * dx;
                fy[a] += pull * dy;
                fx[b] -= pull * dx;
                fy[b] -= pull * dy;

                int rowA = depth[order[a]] / foldColumns;
                int rowB = depth[order[b]] / foldColumns;
                if (rowA == rowB)
                {
                    float dir = (rowA & 1) == 0 ? 1f : -1f;
                    float shortfall = dir * ((x[a] + (dir * springLength)) - x[b]);
                    if (shortfall > 0f)
                    {
                        fx[b] += dir * shortfall * FlowStrength;
                        fx[a] -= dir * shortfall * FlowStrength;
                    }
                }
                else
                {
                    float shortfall = (y[a] + rowStep) - y[b];
                    if (shortfall > 0f)
                    {
                        fy[b] += shortfall * FlowStrength;
                        fy[a] -= shortfall * FlowStrength;
                    }
                }
            }

            for (int i = 0; i < n; i++)
            {
                float len = MathF.Max(MathF.Sqrt((fx[i] * fx[i]) + (fy[i] * fy[i])), 1e-3f);
                float scale = MathF.Min(len, cooling) / len;
                x[i] += fx[i] * scale;
                y[i] += fy[i] * scale;
            }
        }

        var placed = new Dictionary<int, (float X, float Y)>(n);
        for (int i = 0; i < n; i++)
            placed[order[i]] = (MathF.Round(x[i]), MathF.Round(y[i]));
        return placed;
    }

    /// <summary>
    /// A spring between two bodies, attached where the linked cards sit: each attachment is the
    /// card's centre relative to its body's centre, with the card's size for the rest length.
    /// </summary>
    internal readonly record struct BodySpring(int A, int B, float AX, float AY, float AW, float AH, float BX, float BY, float BW, float BH, bool Flow = true);

    /// <summary>A card of a body: its box relative to the body's centre.</summary>
    internal readonly record struct BodyCard(float X, float Y, float W, float H);

    /// <summary>
    /// Force simulation over rigid bodies: each id is a box whose centre is the particle. A spring
    /// per link pulls the two linked cards — not the body centres — to rest a gap apart edge to
    /// edge, so a card at the edge of a wide body draws its neighbour to itself and not to the
    /// far side of the body; repulsion acts on the gap between two bodies — between their nearest
    /// cards when <paramref name="cardsOf"/> is given, so a body can nestle into a fan's free
    /// sector, else between their boxes — with a local cutoff on that gap; gravity toward the
    /// centroid; a spring with <see cref="BodySpring.Flow"/> keeps its source card left of its
    /// target card by the gap. Seeded on a diagonal in rank order, boxes end to end, so there is
    /// no randomness. Returns top-left corners.
    /// </summary>
    internal static Dictionary<int, (float X, float Y)> SimulateBodies(
        List<int> ids,
        List<BodySpring> springs,
        int[] rank,
        Func<int, (float W, float H)> size,
        float restGap,
        float repulsionStrength,
        Func<int, IReadOnlyList<BodyCard>>? cardsOf = null,
        Dictionary<int, (float X, float Y)>? initial = null)
    {
        var order = ids.OrderBy(id => rank[id]).ThenBy(id => id).ToArray();
        int n = order.Length;
        var index = new Dictionary<int, int>(n);
        for (int i = 0; i < n; i++)
            index[order[i]] = i;

        var w = new float[n];
        var h = new float[n];
        for (int i = 0; i < n; i++)
            (w[i], h[i]) = size(order[i]);

        var pairs = new List<BodySpring>();
        foreach (var spring in springs)
            if (index.TryGetValue(spring.A, out int ia) && index.TryGetValue(spring.B, out int ib) && ia != ib)
                pairs.Add(spring with { A = ia, B = ib });

        // A body's mass is its card count: the forces on a chain of thirty cards move it a
        // thirtieth as far as a lone card, so the lone cards arrange themselves around the big
        // body instead of the big body fleeing them.
        var cards = new IReadOnlyList<BodyCard>[n];
        var mass = new float[n];
        for (int i = 0; i < n; i++)
        {
            cards[i] = cardsOf is null ? [new BodyCard(-w[i] / 2f, -h[i] / 2f, w[i], h[i])] : cardsOf(order[i]);
            mass[i] = Math.Max(1, cards[i].Count);
        }

        // Seed outward from the heaviest body along the springs, breadth first (ties by rank): a
        // body linked to bodies already seeded starts where those springs want it — the mean of
        // their far attachment points less its own, nudged a gap so two bodies never start on one
        // spot — so no spring has to haul a body across the drawing, and two heavy bodies that
        // share a neighbour start beside it rather than at opposite ends of a diagonal; a body
        // with no seeded neighbour continues the diagonal, boxes end to end.
        var adjacent = new List<int>[n];
        for (int i = 0; i < n; i++)
            adjacent[i] = [];
        foreach (var s in pairs)
        {
            adjacent[s.A].Add(s.B);
            adjacent[s.B].Add(s.A);
        }

        var seedOrder = new List<int>(n);
        var queued = new bool[n];
        foreach (int start in Enumerable.Range(0, n).OrderByDescending(i => mass[i]).ThenBy(i => i))
        {
            if (queued[start])
                continue;
            var queue = new Queue<int>();
            queue.Enqueue(start);
            queued[start] = true;
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                seedOrder.Add(i);
                foreach (int next in adjacent[i].Distinct().OrderByDescending(j => mass[j]).ThenBy(j => j))
                {
                    if (queued[next])
                        continue;
                    queued[next] = true;
                    queue.Enqueue(next);
                }
            }
        }

        var x = new float[n];
        var y = new float[n];
        var seeded = new bool[n];
        float diagX = 0f, diagY = 0f;
        int step0 = 0;
        foreach (int i in seedOrder)
        {
            step0++;
            if (initial is not null && initial.TryGetValue(order[i], out var from))
            {
                x[i] = from.X + (w[i] / 2f);
                y[i] = from.Y + (h[i] / 2f);
                seeded[i] = true;
                continue;
            }

            float sx = 0f, sy = 0f;
            int linked = 0;
            foreach (var s in pairs)
            {
                if (s.A == i && seeded[s.B])
                {
                    sx += x[s.B] + s.BX - s.AX;
                    sy += y[s.B] + s.BY - s.AY;
                    linked++;
                }
                else if (s.B == i && seeded[s.A])
                {
                    sx += x[s.A] + s.AX - s.BX;
                    sy += y[s.A] + s.AY - s.BY;
                    linked++;
                }
            }

            if (linked > 0)
            {
                x[i] = sx / linked;
                y[i] = (sy / linked) + ((step0 % 2 == 0 ? 1f : -1f) * restGap);
            }
            else
            {
                x[i] = diagX + (w[i] / 2f);
                y[i] = diagY + (h[i] / 2f);
                diagX += w[i] + restGap;
                diagY += h[i] + restGap;
            }

            seeded[i] = true;
        }

        // The gap between two bodies: the least edge-to-edge distance between a card of one and a
        // card of the other, at the bodies' current offset.
        float Gap(int i, int j)
        {
            float ox = x[j] - x[i], oy = y[j] - y[i];
            float best = float.PositiveInfinity;
            foreach (var a in cards[i])
            {
                foreach (var b in cards[j])
                {
                    float bx = b.X + ox, by = b.Y + oy;
                    float dx = MathF.Max(0f, MathF.Max(bx - (a.X + a.W), a.X - (bx + b.W)));
                    float dy = MathF.Max(0f, MathF.Max(by - (a.Y + a.H), a.Y - (by + b.H)));
                    best = MathF.Min(best, (dx * dx) + (dy * dy));
                }
            }

            return MathF.Sqrt(best);
        }

        // Repulsion is local on the gap between two boxes, not their centres, or a wide body would
        // hold every other body at arm's length.
        float range = RepulsionRangeInSprings * restGap;

        // Half of a box's extent along a unit direction: its width's share horizontally, its
        // height's share vertically.
        static float Half(float bw, float bh, float ux, float uy) => (MathF.Abs(ux) * bw / 2f) + (MathF.Abs(uy) * bh / 2f);

        var fx = new float[n];
        var fy = new float[n];
        for (int step = 0; step < Iterations; step++)
        {
            float cooling = InitialStep * (1f - ((float)step / Iterations));
            Array.Clear(fx);
            Array.Clear(fy);

            float cx = 0f, cy = 0f;
            for (int i = 0; i < n; i++)
            {
                cx += x[i];
                cy += y[i];
            }

            cx /= n;
            cy /= n;

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    float dx = x[j] - x[i];
                    float dy = y[j] - y[i];
                    float d = MathF.Max(MathF.Sqrt((dx * dx) + (dy * dy)), 1f);
                    float gap = MathF.Max(Gap(i, j), 1f);
                    if (gap > range)
                        continue;
                    float push = MathF.Min(repulsionStrength / (gap * gap), RepulsionCap) / d;
                    fx[i] -= push * dx;
                    fy[i] -= push * dy;
                    fx[j] += push * dx;
                    fy[j] += push * dy;
                }

                fx[i] += (cx - x[i]) * GravityStrength;
                fy[i] += (cy - y[i]) * GravityStrength;
            }

            foreach (var s in pairs)
            {
                float ax = x[s.A] + s.AX, ay = y[s.A] + s.AY;
                float bx = x[s.B] + s.BX, by = y[s.B] + s.BY;
                float dx = bx - ax;
                float dy = by - ay;
                float d = MathF.Max(MathF.Sqrt((dx * dx) + (dy * dy)), 1f);
                float rest = restGap + Half(s.AW, s.AH, dx / d, dy / d) + Half(s.BW, s.BH, dx / d, dy / d);
                float pull = (d - rest) * SpringStrength / d;
                fx[s.A] += pull * dx;
                fy[s.A] += pull * dy;
                fx[s.B] -= pull * dx;
                fy[s.B] -= pull * dy;

                float shortfall = (ax + (s.AW / 2f) + restGap + (s.BW / 2f)) - bx;
                if (s.Flow && shortfall > 0f)
                {
                    fx[s.B] += shortfall * FlowStrength;
                    fx[s.A] -= shortfall * FlowStrength;
                }
            }

            for (int i = 0; i < n; i++)
            {
                float len = MathF.Max(MathF.Sqrt((fx[i] * fx[i]) + (fy[i] * fy[i])), 1e-3f);
                float scale = MathF.Min(len, cooling) / len / mass[i];
                x[i] += fx[i] * scale;
                y[i] += fy[i] * scale;
            }
        }

        var placed = new Dictionary<int, (float X, float Y)>(n);
        for (int i = 0; i < n; i++)
            placed[order[i]] = (MathF.Round(x[i] - (w[i] / 2f)), MathF.Round(y[i] - (h[i] / 2f)));
        return placed;
    }

    /// <summary>Push overlapping cards apart along the axis of least penetration, the higher rank moving, with each card's own size and the gaps as the margin.</summary>
    internal static void Separate(
        Dictionary<int, (float X, float Y)> placed,
        int[] rank,
        Func<int, (float W, float H)> size,
        float columnGap,
        float rowGap,
        Func<int, int, bool>? alongX = null,
        Dictionary<int, (float X, float Y)>? reference = null)
    {
        var order = placed.Keys.OrderBy(id => rank[id]).ThenBy(id => id).ToList();
        for (int pass = 0; pass < OverlapPasses; pass++)
        {
            bool moved = false;
            for (int i = 0; i < order.Count; i++)
            {
                for (int j = i + 1; j < order.Count; j++)
                {
                    var a = placed[order[i]];
                    var b = placed[order[j]];
                    var (aw, ah) = size(order[i]);
                    var (bw, bh) = size(order[j]);
                    float overlapX = MathF.Min(a.X + aw, b.X + bw) - MathF.Max(a.X, b.X) + columnGap;
                    float overlapY = MathF.Min(a.Y + ah, b.Y + bh) - MathF.Max(a.Y, b.Y) + rowGap;
                    if (overlapX <= 0f || overlapY <= 0f)
                        continue;

                    moved = true;
                    bool horizontal = alongX is null ? overlapX < overlapY : alongX(order[i], order[j]);
                    var ra = reference is null ? a : reference[order[i]];
                    var rb = reference is null ? b : reference[order[j]];
                    if (horizontal)
                        placed[order[j]] = (b.X + (rb.X >= ra.X ? overlapX : -overlapX), b.Y);
                    else
                        placed[order[j]] = (b.X, b.Y + (rb.Y >= ra.Y ? overlapY : -overlapY));
                }
            }

            if (!moved)
                return;
        }
    }

    /// <summary>Scale the drawing toward its top-left and let <see cref="Separate"/> push the cards back apart; keep going while the bounding area falls, restore the last round when it does not.</summary>
    internal static void Compact(Dictionary<int, (float X, float Y)> placed, int[] rank, Func<int, (float W, float H)> size, float columnGap, float rowGap)
    {
        static double Area(Dictionary<int, (float X, float Y)> p, Func<int, (float W, float H)> sz)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var (id, at) in p)
            {
                var (w, h) = sz(id);
                minX = Math.Min(minX, at.X);
                minY = Math.Min(minY, at.Y);
                maxX = Math.Max(maxX, at.X + w);
                maxY = Math.Max(maxY, at.Y + h);
            }

            return (maxX - minX) * (maxY - minY);
        }

        for (int round = 0; round < CompactRounds; round++)
        {
            var before = new Dictionary<int, (float X, float Y)>(placed);
            double areaBefore = Area(placed, size);
            float minX = placed.Values.Min(p => p.X);
            float minY = placed.Values.Min(p => p.Y);
            foreach (int id in before.Keys.OrderBy(id => id))
                placed[id] = (minX + ((placed[id].X - minX) * CompactFactor), minY + ((placed[id].Y - minY) * CompactFactor));
            Separate(placed, rank, size, columnGap, rowGap, (a, b) => MathF.Abs(before[a].X - before[b].X) >= MathF.Abs(before[a].Y - before[b].Y), before);
            if (Area(placed, size) >= areaBefore)
            {
                foreach (var (id, at) in before)
                    placed[id] = at;
                return;
            }
        }
    }

    internal static float RingRadius(List<int> order, Func<int, (float W, float H)> size, float columnGap, float spring)
    {
        float footprint = order.Max(id => MathF.Max(size(id).W, size(id).H) + columnGap);
        return MathF.Max(spring, order.Count * footprint / (2f * MathF.PI));
    }

    /// <summary>The box a ring takes up in a cascade: its diameter plus the widest member each way.</summary>
    internal static (float W, float H) RingBox(List<int> order, Func<int, (float W, float H)> size, float columnGap, float rowGap, float spring)
    {
        float radius = RingRadius(order, size, columnGap, spring);
        float w = (2f * radius) + order.Max(id => size(id).W) + columnGap;
        float h = (2f * radius) + order.Max(id => size(id).H) + rowGap;
        return (w, h);
    }

    /// <summary>Members evenly round a circle, the first at the top, clockwise in link order.</summary>
    internal static void LayRing(Dictionary<int, (float X, float Y)> placed, List<int> order, float cx, float cy, float radius, Func<int, (float W, float H)> size)
    {
        for (int i = 0; i < order.Count; i++)
        {
            var (w, h) = size(order[i]);
            float angle = (-MathF.PI / 2f) + (2f * MathF.PI * i / order.Count);
            placed[order[i]] = (MathF.Round(cx + (radius * MathF.Cos(angle)) - (w / 2f)), MathF.Round(cy + (radius * MathF.Sin(angle)) - (h / 2f)));
        }
    }

    /// <summary>
    /// Put every spoke on its hub's ring, in the arcs the hub's other neighbours leave free.
    /// Order-constrained spokes are laid on the east-to-south quarter in rank order: down that
    /// quarter Y only grows, so their (Y, X) order is the rank order. Free spokes take the free
    /// arcs, largest share first; a lone spoke lands opposite the hub's other neighbours; an east
    /// hub fans the spokes it leads to over its east half and the spokes that lead to it over
    /// its west half.
    /// </summary>
    internal static void PlaceSpokes(
        Dictionary<int, (float X, float Y)> placed,
        int[] hubOf,
        IReadOnlyList<IReadOnlyList<int>> spokesOf,
        IReadOnlyList<int> spokeHubs,
        OrganicSubstructures.Fan?[] fans,
        List<int>[] outgoing,
        List<int>[] incoming,
        bool[] constrained,
        int[] rank,
        Func<int, (float W, float H)> size,
        Func<int, FanSpan> span,
        IReadOnlyDictionary<int, IReadOnlyList<float>>? quotientBlockedAngles = null)
    {
        (float X, float Y) Centre(int id)
        {
            var (w, h) = size(id);
            return (placed[id].X + (w / 2f), placed[id].Y + (h / 2f));
        }

        void Put(int id, float cx, float cy, float radius, float angle)
        {
            var (w, h) = size(id);
            placed[id] = (MathF.Round(cx + (radius * MathF.Cos(angle)) - (w / 2f)), MathF.Round(cy + (radius * MathF.Sin(angle)) - (h / 2f)));
        }

        foreach (int hub in spokeHubs.Where(h => placed.ContainsKey(h) && fans[h] is not null).OrderBy(h => rank[h]).ThenBy(h => h))
        {
            var spokes = spokesOf[hub];
            float radius = fans[hub]!.Value.Radius;
            var (hx, hy) = Centre(hub);
            var ordered = spokes.Where(s => constrained[s]).OrderBy(s => rank[s]).ThenBy(s => s).ToList();
            var free = spokes.Where(s => !constrained[s]).OrderBy(s => rank[s]).ThenBy(s => s).ToList();
            float footprint = spokes.Max(s => MathF.Max(size(s).W, size(s).H));
            float margin = footprint / radius / 2f;

            for (int i = 0; i < ordered.Count; i++)
                Put(ordered[i], hx, hy, radius, (MathF.PI / 2f) * (i + 1) / (ordered.Count + 1));

            if (free.Count == 0)
                continue;

            var busy = outgoing[hub].Concat(incoming[hub]).Distinct().OrderBy(m => m)
                .Where(m => m != hub && placed.ContainsKey(m) && hubOf[m] < 0)
                .Select(m =>
                {
                    var (mx, my) = Centre(m);
                    return MathF.Atan2(my - hy, mx - hx);
                })
                .ToList();
            if (quotientBlockedAngles?.TryGetValue(hub, out var bodyDirections) == true)
                busy.AddRange(bodyDirections);
            if (ordered.Count > 0)
                busy.Add(MathF.PI / 4f);

            if (span(hub) == FanSpan.East)
            {
                busy.Add(-MathF.PI / 2f);
                busy.Add(MathF.PI / 2f);
                PlaceFree(free.Where(s => outgoing[hub].Contains(s)).ToList(), busy, 1);
                PlaceFree(free.Where(s => !outgoing[hub].Contains(s)).ToList(), busy, -1);
            }
            else
            {
                PlaceFree(free, busy, 0);
            }

            void PlaceFree(List<int> group, List<float> blocked, int side)
            {
                if (group.Count == 0)
                    return;

                if (blocked.Count == 0)
                {
                    for (int i = 0; i < group.Count; i++)
                        Put(group[i], hx, hy, radius, (-MathF.PI / 2f) + (2f * MathF.PI * i / group.Count));
                    return;
                }

                // Free arcs between consecutive blocked directions, each shortened by a spoke's
                // worth of angle at both ends, kept only on the side asked for.
                var sorted = blocked.OrderBy(a => a).ToList();
                var arcs = new List<(float Start, float Length)>();
                for (int i = 0; i < sorted.Count; i++)
                {
                    float start = sorted[i];
                    float length = (i + 1 < sorted.Count ? sorted[i + 1] : sorted[0] + (2f * MathF.PI)) - start;
                    float facing = MathF.Cos(start + (length / 2f));
                    if ((side > 0 && facing < 0f) || (side < 0 && facing > 0f))
                        continue;
                    arcs.Add((start, length));
                }

                if (arcs.Count == 0)
                    arcs.Add((side < 0 ? MathF.PI / 2f : -MathF.PI / 2f, MathF.PI));

                // Assign each next spoke to the arc where adding it leaves the widest minimum
                // separation. Proportional largest-remainder allocation can put one spoke too
                // many in a short arc even while a long arc still has ample capacity.
                var count = Enumerable.Repeat(0, arcs.Count).ToList();
                for (int placedCount = 0; placedCount < group.Count; placedCount++)
                {
                    int best = Enumerable.Range(0, arcs.Count)
                        .OrderByDescending(i => MathF.Max(arcs[i].Length - (2f * margin), 0f) / (count[i] + 2))
                        .ThenByDescending(i => arcs[i].Length)
                        .ThenBy(i => i)
                        .First();
                    count[best]++;
                }

                int next = 0;
                for (int i = 0; i < arcs.Count; i++)
                {
                    var (start, length) = arcs[i];
                    float usable = MathF.Max(length - (2f * margin), 0f);
                    for (int j = 0; j < count[i]; j++)
                        Put(group[next++], hx, hy, radius, start + margin + (usable * (j + 1) / (count[i] + 1)));
                }
            }
        }
    }
}
