namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The geometry the organic cascade path shares: overlap separation, rings, and the spokes on
/// their hubs' fans. The separation sweep is O(n²) per pass over the cards of one body.
/// </summary>
internal static class OrganicSimulation
{
    // Repulsion is derived from the spring so a lone linked pair rests at about 1.25 spring
    // lengths for any card size: the closed form is (d - L) * k = R / d², and R = 0.006 L³ puts
    // d there for k = 0.02.
    internal const float RepulsionPerSpringCubed = 0.006f;

    internal const int OverlapPasses = 50;

    /// <summary>Push overlapping cards apart along the axis of least penetration, the higher rank moving, with each card's own size and the gaps as the margin.</summary>
    internal static void Separate(
        Dictionary<int, (float X, float Y)> placed,
        int[] rank,
        Func<int, (float W, float H)> size,
        float columnGap,
        float rowGap,
        Func<int, int, bool>? alongX = null,
        Dictionary<int, (float X, float Y)>? reference = null
    )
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

    /// <summary>The two columns of a racetrack ring: the first half of the cycle runs down the
    /// left column, the rest comes back up the right, so every loop edge joins a vertical or
    /// horizontal neighbour. A circle spends its whole interior on nothing - a sixteen-member ring
    /// of standard cards took over a million square units - while the racetrack is two card
    /// columns and a gap.</summary>
    private static (List<int> Left, List<int> Right) RingColumns(List<int> order)
    {
        int left = (order.Count + 1) / 2;
        return (order.Take(left).ToList(), order.Skip(left).ToList());
    }

    /// <summary>The box a ring takes up in a cascade: two member columns and the gap between.</summary>
    internal static (float W, float H) RingBox(List<int> order, Func<int, (float W, float H)> size, float columnGap, float rowGap)
    {
        var (left, right) = RingColumns(order);
        float leftW = left.Max(id => size(id).W);
        float rightW = right.Count == 0 ? 0f : right.Max(id => size(id).W);
        float leftH = left.Sum(id => size(id).H) + ((left.Count - 1) * rowGap);
        float rightH = right.Count == 0 ? 0f : right.Sum(id => size(id).H) + ((right.Count - 1) * rowGap);
        return (leftW + (right.Count == 0 ? 0f : columnGap + rightW), MathF.Max(leftH, rightH));
    }

    /// <summary>Members on the racetrack centred at (cx, cy): down the left column in link order,
    /// back up the right, each card centred in its column, the columns centred on each other.</summary>
    internal static void LayRing(
        Dictionary<int, (float X, float Y)> placed,
        List<int> order,
        float cx,
        float cy,
        Func<int, (float W, float H)> size,
        float columnGap,
        float rowGap
    )
    {
        var (left, right) = RingColumns(order);
        float leftW = left.Max(id => size(id).W);
        float rightW = right.Count == 0 ? 0f : right.Max(id => size(id).W);
        float leftH = left.Sum(id => size(id).H) + ((left.Count - 1) * rowGap);
        float rightH = right.Count == 0 ? 0f : right.Sum(id => size(id).H) + ((right.Count - 1) * rowGap);
        float totalW = leftW + (right.Count == 0 ? 0f : columnGap + rightW);
        float leftCentreX = cx - (totalW / 2f) + (leftW / 2f);
        float rightCentreX = cx - (totalW / 2f) + leftW + columnGap + (rightW / 2f);

        float y = cy - (leftH / 2f);
        foreach (int id in left)
        {
            var (w, h) = size(id);
            placed[id] = (MathF.Round(leftCentreX - (w / 2f)), MathF.Round(y));
            y += h + rowGap;
        }

        // The right column is the returning half of the cycle, so it lays bottom-up.
        y = cy + (rightH / 2f);
        foreach (int id in right)
        {
            var (w, h) = size(id);
            y -= h;
            placed[id] = (MathF.Round(rightCentreX - (w / 2f)), MathF.Round(y));
            y -= rowGap;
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
        IReadOnlyDictionary<int, IReadOnlyList<float>>? quotientBlockedAngles = null
    )
    {
        (float X, float Y) Centre(int id)
        {
            var (w, h) = size(id);
            return (placed[id].X + (w / 2f), placed[id].Y + (h / 2f));
        }

        void Put(int id, float cx, float cy, float radius, float angle)
        {
            var (w, h) = size(id);
            placed[id] = (
                MathF.Round(cx + (radius * MathF.Cos(angle)) - (w / 2f)),
                MathF.Round(cy + (radius * MathF.Sin(angle)) - (h / 2f))
            );
        }

        foreach (
            int hub in spokeHubs.Where(h => placed.ContainsKey(h) && fans[h] is not null).OrderBy(h => rank[h]).ThenBy(h => h)
        )
        {
            var spokes = spokesOf[hub];
            float radius = fans[hub]!.Value.Radius;
            float step = fans[hub]!.Value.Step;
            var (hx, hy) = Centre(hub);
            var ordered = spokes.Where(s => constrained[s]).OrderBy(s => rank[s]).ThenBy(s => s).ToList();
            var free = spokes.Where(s => !constrained[s]).OrderBy(s => rank[s]).ThenBy(s => s).ToList();
            float footprint = spokes.Max(s => MathF.Max(size(s).W, size(s).H));
            float margin = footprint / radius / 2f;

            for (int i = 0; i < ordered.Count; i++)
                Put(ordered[i], hx, hy, radius, (MathF.PI / 2f) * (i + 1) / (ordered.Count + 1));

            if (free.Count == 0)
                continue;

            var busy = outgoing[hub]
                .Concat(incoming[hub])
                .Distinct()
                .OrderBy(m => m)
                .Where(m => m != hub && placed.ContainsKey(m) && hubOf[m] < 0)
                .Select(m =>
                {
                    var (mx, my) = Centre(m);
                    return MathF.Atan2(my - hy, mx - hx);
                })
                .ToList();
            if (quotientBlockedAngles?.TryGetValue(hub, out var bodyDirections) == true)
                busy.AddRange(bodyDirections);
            for (int i = 0; i < ordered.Count; i++)
                busy.Add((MathF.PI / 2f) * (i + 1) / (ordered.Count + 1));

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
                    int best = Enumerable
                        .Range(0, arcs.Count)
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
                    // Spreading the arc evenly spends two half-intervals on padding the ends that
                    // the radius was never sized for, so a full arc leaves neighbouring spokes
                    // closer than a card diagonal.
                    float spread = usable / (count[i] + 1);
                    if (spread < step && step * (count[i] - 1) <= usable)
                    {
                        float from = start + margin + ((usable - (step * (count[i] - 1))) / 2f);
                        for (int j = 0; j < count[i]; j++)
                            Put(group[next++], hx, hy, radius, from + (step * j));
                        continue;
                    }

                    for (int j = 0; j < count[i]; j++)
                        Put(group[next++], hx, hy, radius, start + margin + (usable * (j + 1) / (count[i] + 1)));
                }
            }
        }
    }
}
