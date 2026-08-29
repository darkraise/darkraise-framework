namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// A spring embedder: nodes repel each other, edges pull their endpoints toward a rest length, and
/// the drawing relaxes to a local energy minimum under a cooling schedule (Fruchterman–Reingold).
/// It optimizes for even node spread and uniform edge length; it does not reduce crossings, which
/// are whatever the relaxed drawing happens to carry.
/// <para>
/// Nothing here is random. The seed is a phyllotaxis spiral taken in the graph's own rank order, so
/// the same graph relaxes to the same drawing every time — the layouts in this library are tested
/// for bit-determinism and a re-run has to reproduce its result exactly.
/// </para>
/// <para>
/// Relaxation leaves nodes overlapping: the forces act on centres and know nothing of the boxes
/// drawn around them. A separation pass runs afterwards and is not optional — every consumer's gate
/// treats a node overlap as a hard failure.
/// </para>
/// </summary>
public sealed class ForceDirectedLayout : IGraphLayout
{
    /// <summary>
    /// The golden angle. Successive multiples of it never repeat a direction, so seeding along it
    /// spreads a component evenly instead of laying it on the spokes a rational angle produces.
    /// </summary>
    private const float GoldenAngle = 2.399963f;

    private const int SeparationPasses = 64;

    public ForceDirectedLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var anchors = graph.Anchors;
        var positions = new Dictionary<string, GraphPoint>(anchors.Count);
        if (anchors.Count == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        int n = anchors.Count;
        var index = new Dictionary<string, int>(n);
        var width = new float[n];
        var height = new float[n];
        var boxX = new float[n];
        var boxY = new float[n];
        for (int i = 0; i < n; i++)
        {
            index[anchors[i].Id] = i;
            var footprint = graph.Footprint(anchors[i].Id);
            width[i] = footprint.Width;
            height[i] = footprint.Height;
            boxX[i] = footprint.X;
            boxY[i] = footprint.Y;
        }

        var neighbours = new List<int>[n];
        for (int i = 0; i < n; i++)
            neighbours[i] = [];
        var seen = new HashSet<(int, int)>();
        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u == v)
                continue;
            var pair = u < v ? (u, v) : (v, u);
            if (!seen.Add(pair))
                continue;
            neighbours[u].Add(v);
            neighbours[v].Add(u);
        }

        // The four orderings this format derives from position reach the layout as constraints.
        // Enforcing them during relaxation rather than repairing afterwards is what keeps the
        // drawing intact: a repair pass that has to move a crowd of nodes to restore an order the
        // springs ignored stacks them on each other on the way.
        var order = new List<(int Before, int After)>();
        foreach (var constraint in graph.OrderConstraints)
        {
            if (index.TryGetValue(constraint.BeforeId, out int u)
                && index.TryGetValue(constraint.AfterId, out int v)
                && u != v)
                order.Add((u, v));
        }

        float k = MathF.Max(1f, Options.PreferredEdgeLength);
        var cx = new float[n];
        var cy = new float[n];
        Seed(n, k, cx, cy);
        Relax(n, k, neighbours, order, height, cx, cy);
        // Once the relaxation carries the orderings, a node's cross-axis position means something,
        // and a separation free to move down the cross axis would spend the meaning to buy room.
        Separate(n, width, height, cx, cy, acrossOnly: order.Count > 0);

        float minX = float.MaxValue, minY = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            minX = MathF.Min(minX, cx[i] - (width[i] / 2f));
            minY = MathF.Min(minY, cy[i] - (height[i] / 2f));
        }

        for (int i = 0; i < n; i++)
            positions[anchors[i].Id] = new GraphPoint(
                MathF.Round(cx[i] - (width[i] / 2f) - minX - boxX[i]),
                MathF.Round(cy[i] - (height[i] / 2f) - minY - boxY[i]));

        if (Options.EdgeStyle != LayoutEdgeStyle.Orthogonal)
            StraightOcclusionPass.Run(
                graph,
                positions,
                leftToRight: true,
                Options.MinimumNodeDistance,
                Options.EdgeStyle == LayoutEdgeStyle.Curved ? Options.MinimumNodeDistance : 0f,
                StraightOcclusionPass.DefaultPasses);

        var rank = anchors.Select(anchor => anchor.Id).ToList();
        if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rank, 1f, out int repaired))
            return LayoutResult.Refused("The order constraints could not be satisfied by the force-directed layout.");

        SeparateAcross(anchors, graph, positions);
        return new LayoutResult(
            positions,
            LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight: true, Options.EdgeStyle));
    }

    /// <summary>Every node on one spiral, in rank order: a spread start with no randomness in it.</summary>
    private static void Seed(int n, float k, float[] cx, float[] cy)
    {
        float spread = k * 0.75f;
        for (int i = 0; i < n; i++)
        {
            float radius = spread * MathF.Sqrt(i);
            float angle = i * GoldenAngle;
            cx[i] = radius * MathF.Cos(angle);
            cy[i] = radius * MathF.Sin(angle);
        }
    }

    /// <summary>
    /// Fruchterman–Reingold: every pair repels by <c>k²/d</c>, every edge attracts by <c>d²/k</c>,
    /// and a step is capped by a temperature that cools linearly to nothing. The cap is what makes
    /// the early passes rearrange the drawing wholesale and the late ones only settle it.
    /// </summary>
    private void Relax(
        int n,
        float k,
        List<int>[] neighbours,
        List<(int Before, int After)> order,
        float[] height,
        float[] cx,
        float[] cy)
    {
        if (n < 2)
            return;

        // Repulsion is summed over every pair, so a pass costs n². The budget keeps a large graph
        // to a few seconds; a multipole or Barnes-Hut sum is what buys back the passes it drops.
        int iterations = Math.Max(60, Math.Min(Options.Iterations, 4_000_000 / (n * n)));
        float span = k * MathF.Sqrt(n);
        var dx = new float[n];
        var dy = new float[n];

        for (int pass = 0; pass < iterations; pass++)
        {
            Array.Clear(dx);
            Array.Clear(dy);

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    float ux = cx[i] - cx[j];
                    float uy = cy[i] - cy[j];
                    float d2 = (ux * ux) + (uy * uy);
                    // Two nodes exactly on top of each other have no direction to separate along.
                    // Deal them one from their indices rather than leaving the force undefined.
                    if (d2 < 1e-6f)
                    {
                        ux = ((i * GoldenAngle) % 1f) - 0.5f;
                        uy = ((j * GoldenAngle) % 1f) - 0.5f;
                        d2 = MathF.Max((ux * ux) + (uy * uy), 1e-6f);
                    }

                    float d = MathF.Sqrt(d2);
                    float force = (k * k) / d;
                    float fx = ux / d * force;
                    float fy = uy / d * force;
                    dx[i] += fx;
                    dy[i] += fy;
                    dx[j] -= fx;
                    dy[j] -= fy;
                }

                foreach (int j in neighbours[i])
                {
                    if (j <= i)
                        continue;
                    float ux = cx[i] - cx[j];
                    float uy = cy[i] - cy[j];
                    float d = MathF.Sqrt(MathF.Max((ux * ux) + (uy * uy), 1e-6f));
                    float force = (d * d) / k;
                    float fx = ux / d * force;
                    float fy = uy / d * force;
                    dx[i] -= fx;
                    dy[i] -= fy;
                    dx[j] += fx;
                    dy[j] += fy;
                }
            }

            // Order, as a one-sided penalty on the axis the comparator reads first: a constrained
            // pair owes nothing while it already sorts, and is pulled apart down the cross axis
            // when it does not. The penalty ramps in over the schedule so the early passes are
            // free to find a shape and the late ones settle it into a legal one. Clearing by the
            // pair's own half-heights, rather than by a hair, means the separation pass afterwards
            // never has to move either one vertically to keep their boxes apart.
            if (order.Count > 0)
            {
                float enforcement = 0.2f + (0.8f * pass / iterations);
                float gap = MathF.Max(0f, Options.MinimumNodeDistance);
                foreach (var (before, after) in order)
                {
                    float need = ((height[before] + height[after]) / 2f) + gap;
                    float slack = cy[after] - cy[before] - need;
                    if (slack >= 0f)
                        continue;
                    float push = -slack * enforcement * 0.5f;
                    dy[before] -= push;
                    dy[after] += push;
                }
            }

            // Gravity toward the drawing's own centre. Without it the outermost nodes of a sparse
            // graph keep drifting: nothing pulls on a leaf but its one edge.
            if (Options.Compactness > 0f)
            {
                float gx = 0f, gy = 0f;
                for (int i = 0; i < n; i++)
                {
                    gx += cx[i] / n;
                    gy += cy[i] / n;
                }

                for (int i = 0; i < n; i++)
                {
                    dx[i] += (gx - cx[i]) * Options.Compactness;
                    dy[i] += (gy - cy[i]) * Options.Compactness;
                }
            }

            float temperature = span * (1f - ((float)pass / iterations)) * 0.1f;
            for (int i = 0; i < n; i++)
            {
                float step = MathF.Sqrt((dx[i] * dx[i]) + (dy[i] * dy[i]));
                if (step < 1e-6f)
                    continue;
                float capped = MathF.Min(step, temperature) / step;
                cx[i] += dx[i] * capped;
                cy[i] += dy[i] * capped;
            }
        }
    }

    /// <summary>
    /// Push overlapping boxes apart until none touch. The springs act on centres and never saw the
    /// boxes, so a relaxed drawing routinely stacks a small node on a large one. If the passes run
    /// out — a crowd packed tighter than its boxes allow cannot always be settled locally — the
    /// whole drawing is scaled about its centre until it is clear, which always terminates because
    /// the gaps grow without the boxes growing with them.
    /// </summary>
    private void Separate(int n, float[] width, float[] height, float[] cx, float[] cy, bool acrossOnly)
    {
        if (n < 2)
            return;

        float gap = MathF.Max(0f, Options.MinimumNodeDistance);
        for (int pass = 0; pass < SeparationPasses; pass++)
        {
            bool moved = false;
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    float needX = ((width[i] + width[j]) / 2f) + gap;
                    float needY = ((height[i] + height[j]) / 2f) + gap;
                    float ux = cx[i] - cx[j];
                    float uy = cy[i] - cy[j];
                    float overlapX = needX - MathF.Abs(ux);
                    float overlapY = needY - MathF.Abs(uy);
                    if (overlapX <= 0f || overlapY <= 0f)
                        continue;

                    // Leave along the axis that needs the least travel: the drawing keeps more of
                    // the shape the springs found than a push along the centre line would leave it.
                    // Unless the cross axis is spoken for, in which case there is only one way out.
                    moved = true;
                    if (acrossOnly || overlapX <= overlapY)
                    {
                        float push = (overlapX / 2f) * (MathF.Abs(ux) < 1e-4f ? -1f : (ux < 0f ? -1f : 1f));
                        cx[i] += push;
                        cx[j] -= push;
                    }
                    else
                    {
                        float push = (overlapY / 2f) * (uy < 0f ? -1f : 1f);
                        cy[i] += push;
                        cy[j] -= push;
                    }
                }
            }

            if (!moved)
                return;
        }

        Inflate(n, width, height, cx, cy, gap);
    }

    /// <summary>
    /// The last word on overlap, run after the order repair has moved whatever it had to. Repair
    /// works down the cross axis to satisfy constraints and can stack a node onto one it clears,
    /// so this pass separates strictly along X: two boxes overlap only when they overlap on both
    /// axes, so an X-only push always settles it, and it cannot disturb a vertical order.
    /// </summary>
    private void SeparateAcross(
        IReadOnlyList<LayoutNode> anchors,
        LayoutGraph graph,
        Dictionary<string, GraphPoint> positions)
    {
        int n = anchors.Count;
        if (n < 2)
            return;

        var left = new float[n];
        var top = new float[n];
        var w = new float[n];
        var h = new float[n];
        for (int i = 0; i < n; i++)
        {
            var box = graph.Footprint(anchors[i].Id);
            var at = positions[anchors[i].Id];
            left[i] = at.X + box.X;
            top[i] = at.Y + box.Y;
            w[i] = box.Width;
            h[i] = box.Height;
        }

        float gap = MathF.Max(0f, Options.MinimumNodeDistance);
        for (int pass = 0; pass < SeparationPasses; pass++)
        {
            bool moved = false;
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (top[i] + h[i] + gap <= top[j] || top[j] + h[j] + gap <= top[i])
                        continue;
                    float need = ((w[i] + w[j]) / 2f) + gap;
                    float ux = (left[i] + (w[i] / 2f)) - (left[j] + (w[j] / 2f));
                    float overlap = need - MathF.Abs(ux);
                    if (overlap <= 0f)
                        continue;

                    // Two boxes on the same column have no side to leave by; the earlier anchor
                    // takes the west so the choice stays with the graph's own rank order.
                    float direction = MathF.Abs(ux) < 1e-4f ? -1f : (ux < 0f ? -1f : 1f);
                    float push = (overlap / 2f) * direction;
                    left[i] += push;
                    left[j] -= push;
                    moved = true;
                }
            }

            if (!moved)
                break;
        }

        // Local pushes alone do not always settle a crowd this size inside a bounded number of
        // passes, and an overlap left behind is a hard failure downstream. Spread the columns about
        // their own mean until nothing overlaps: the gaps grow, the boxes do not, and X-only
        // scaling still cannot disturb a vertical order.
        float mean = 0f;
        for (int i = 0; i < n; i++)
            mean += (left[i] + (w[i] / 2f)) / n;
        for (int attempt = 0; attempt < 32 && Overlaps(); attempt++)
            for (int i = 0; i < n; i++)
                left[i] = mean + ((left[i] + (w[i] / 2f) - mean) * 1.5f) - (w[i] / 2f);

        for (int i = 0; i < n; i++)
        {
            var box = graph.Footprint(anchors[i].Id);
            positions[anchors[i].Id] = new GraphPoint(MathF.Round(left[i] - box.X), positions[anchors[i].Id].Y);
        }

        bool Overlaps()
        {
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (left[i] + w[i] + gap > left[j]
                        && left[j] + w[j] + gap > left[i]
                        && top[i] + h[i] + gap > top[j]
                        && top[j] + h[j] + gap > top[i])
                        return true;
            return false;
        }
    }

    /// <summary>The guaranteed fallback: grow the gaps, not the boxes, until nothing overlaps.</summary>
    private static void Inflate(int n, float[] width, float[] height, float[] cx, float[] cy, float gap)
    {
        float centreX = 0f, centreY = 0f;
        for (int i = 0; i < n; i++)
        {
            centreX += cx[i] / n;
            centreY += cy[i] / n;
        }

        for (int attempt = 0; attempt < 32; attempt++)
        {
            bool clear = true;
            for (int i = 0; i < n && clear; i++)
                for (int j = i + 1; j < n; j++)
                {
                    if (MathF.Abs(cx[i] - cx[j]) >= ((width[i] + width[j]) / 2f) + gap
                        || MathF.Abs(cy[i] - cy[j]) >= ((height[i] + height[j]) / 2f) + gap)
                        continue;
                    clear = false;
                    break;
                }

            if (clear)
                return;

            for (int i = 0; i < n; i++)
            {
                cx[i] = centreX + ((cx[i] - centreX) * 1.5f);
                cy[i] = centreY + ((cy[i] - centreY) * 1.5f);
            }
        }
    }
}
