namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Points first, boxes last. Anchors are placed as the centres of their footprints: a structural
/// seed, sparse stress relaxation with the order constraints projected after every step, an axis
/// scale to the target aspect, then one uniform inflate that returns the sizes without changing
/// a crossing or an order. The rounded result is projected once more in integer space, so the
/// order repair every style runs at the end is expected to find nothing.
/// </summary>
public sealed class StressLayout : IGraphLayout
{
    public StressLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var s = StressStructure.Build(graph);
        int n = s.Count;
        var positions = new Dictionary<string, GraphPoint>(n);
        if (n == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        // Footprint centre relative to the anchor's top-left, and half extents.
        var offsetX = new float[n];
        var offsetY = new float[n];
        var halfW = new float[n];
        var halfH = new float[n];
        float diagonal = 0f;
        for (int i = 0; i < n; i++)
        {
            var f = graph.Footprint(s.Anchors[i].Id);
            offsetX[i] = f.X + (f.Width / 2f);
            offsetY[i] = f.Y + (f.Height / 2f);
            halfW[i] = f.Width / 2f;
            halfH[i] = f.Height / 2f;
            diagonal += MathF.Sqrt((f.Width * f.Width) + (f.Height * f.Height)) / n;
        }
        float L = MathF.Max(1f, diagonal + Options.NodeSpacing);

        var x = new float[n];
        var y = new float[n];
        StressSeed.Place(s, L, Options.WedgeOf, x, y);
        var pairs = StressConstraintProjection.Pairs(s, graph);
        var carry = StressConstraintProjection.CarryLists(s, pairs);
        float delta = MathF.Max(L / 4f, 1f);
        int guard = pairs.Length + n;
        if (!StressConstraintProjection.Project(x, y, pairs, carry, delta, guard, out _))
            return LayoutResult.Refused("The order constraints could not be projected onto the seed.");
        if (!StressRelaxation.Run(s, x, y, L, Options, pairs, carry, out _))
            return LayoutResult.Refused("The order constraints could not be projected during relaxation.");

        ScaleToAspect(x, y, Options.TargetAspect);
        Inflate(x, y, halfW, halfH, Options.NodeSpacing, L);

        // Anchor top-left from centres, shifted so the footprints start at (0, 0), then rounded.
        float minX = float.PositiveInfinity,
            minY = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            minX = MathF.Min(minX, x[i] - halfW[i]);
            minY = MathF.Min(minY, y[i] - halfH[i]);
        }
        for (int i = 0; i < n; i++)
        {
            x[i] = MathF.Round(x[i] - offsetX[i] - minX);
            y[i] = MathF.Round(y[i] - offsetY[i] - minY);
        }
        if (!StressConstraintProjection.Project(x, y, pairs, carry, 1f, guard, out _))
            return LayoutResult.Refused("The order constraints could not be projected onto whole units.");

        for (int i = 0; i < n; i++)
            positions[s.Anchors[i].Id] = new GraphPoint(x[i], y[i]);

        var rank = s.RankOrder.Select(i => s.Anchors[i].Id).ToList();
        if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rank, 1f, out int repaired))
            return LayoutResult.Refused("The order constraints could not be satisfied by the stress layout.");
        LayoutOrderRepair.SeparateAcross(graph, positions, Options.NodeSpacing);

        return new LayoutResult(
            positions,
            LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight: true, Options.EdgeStyle)
        );
    }

    /// <summary>Scale X about the left edge until width / height is the aspect; Y is untouched.</summary>
    private static void ScaleToAspect(float[] x, float[] y, float aspect)
    {
        if (!float.IsFinite(aspect) || aspect <= 0f || x.Length < 2)
            return;
        float minX = x.Min(),
            maxX = x.Max(),
            minY = y.Min(),
            maxY = y.Max();
        float width = maxX - minX,
            height = maxY - minY;
        if (width <= 0f || height <= 0f)
            return;
        float factor = (aspect * height) / width;
        for (int i = 0; i < x.Length; i++)
            x[i] = minX + ((x[i] - minX) * factor);
    }

    /// <summary>One uniform scale about the centroid, the least that clears every near pair.</summary>
    private static void Inflate(float[] x, float[] y, float[] halfW, float[] halfH, float gap, float L)
    {
        int n = x.Length;
        float maxHalf = 0f;
        for (int i = 0; i < n; i++)
            maxHalf = MathF.Max(maxHalf, MathF.Max(halfW[i], halfH[i]));
        var grid = new PointGrid(MathF.Max(L, 2f * maxHalf));
        for (int i = 0; i < n; i++)
            grid.AddPoint(i, x[i], y[i]);

        float scale = 1f;
        var hits = new List<int>();
        for (int i = 0; i < n; i++)
        {
            grid.QueryPoints(x[i], y[i], (2f * maxHalf) + gap, hits);
            foreach (int j in hits)
            {
                if (j <= i)
                    continue;
                float dx = MathF.Abs(x[i] - x[j]);
                float dy = MathF.Abs(y[i] - y[j]);
                float needX = halfW[i] + halfW[j] + gap;
                float needY = halfH[i] + halfH[j] + gap;
                float best = float.PositiveInfinity;
                if (dx > 1e-4f)
                    best = MathF.Min(best, needX / dx);
                if (dy > 1e-4f)
                    best = MathF.Min(best, needY / dy);
                if (float.IsFinite(best))
                    scale = MathF.Max(scale, best);
            }
        }

        if (scale <= 1f)
            return;
        float cx = x.Average(),
            cy = y.Average();
        for (int i = 0; i < n; i++)
        {
            x[i] = cx + ((x[i] - cx) * scale);
            y[i] = cy + ((y[i] - cy) * scale);
        }
    }
}
