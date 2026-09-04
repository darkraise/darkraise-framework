namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Counts a result's metrics on its final geometry. The step path is the one a smooth-step
/// renderer with spread channels draws: out of the exit side, across to a channel two units before
/// the target's entry side, along that channel, and in. A back link (target not ahead of the
/// source) is a straight centre-to-centre segment for every count. Attached nodes sit at their
/// offset from their anchor and take part as edge endpoints and as obstacles. In the straight
/// and curved modes every path is the centre-to-centre segment, so Crossings equals
/// StraightCrossings and Occlusions counts cards on that segment.
/// </summary>
internal static class LayoutMetricsCounter
{
    private const float ChannelInset = 2f;

    internal static LayoutMetrics Count(
        LayoutGraph graph,
        IReadOnlyDictionary<string, GraphPoint> positions,
        int repaired,
        bool leftToRight = true,
        LayoutEdgeStyle style = LayoutEdgeStyle.Orthogonal
    )
    {
        var rects = new Dictionary<string, GraphRect>(graph.Nodes.Count);
        foreach (var node in graph.Nodes)
            if (positions.ContainsKey(graph.AnchorOf(node.Id)))
                rects[node.Id] = RectOf(graph, positions, node.Id, rects);

        var placed = graph.Nodes.Where(n => rects.ContainsKey(n.Id)).Select(n => n.Id).ToList();

        var paths = new List<(string Source, string Target, GraphPoint[] Points, GraphRect Bounds)>();
        var straights = new List<(GraphPoint A, GraphPoint B, GraphRect Bounds)>();
        foreach (var edge in graph.Edges)
        {
            if (
                !rects.TryGetValue(edge.SourceId, out var s)
                || !rects.TryGetValue(edge.TargetId, out var t)
                || edge.SourceId == edge.TargetId
            )
                continue;
            var centreS = new GraphPoint(s.X + (s.Width / 2f), s.Y + (s.Height / 2f));
            var centreT = new GraphPoint(t.X + (t.Width / 2f), t.Y + (t.Height / 2f));
            straights.Add((centreS, centreT, Bounds([centreS, centreT])));
            var points = style == LayoutEdgeStyle.Orthogonal ? StepPath(s, t, centreS, centreT, leftToRight) : [centreS, centreT];
            paths.Add((edge.SourceId, edge.TargetId, points, Bounds(points)));
        }

        // All pairs, but a pair whose bounding boxes do not overlap cannot cross: on a laid-out
        // graph that rejects nearly every pair before any segment test runs.
        int crossings = 0;
        int straightCrossings = 0;
        for (int i = 0; i < paths.Count; i++)
        {
            for (int j = i + 1; j < paths.Count; j++)
            {
                var p = paths[i];
                var q = paths[j];
                if (p.Source == q.Source || p.Source == q.Target || p.Target == q.Source || p.Target == q.Target)
                    continue;
                if (Overlaps(p.Bounds, q.Bounds) && PolylinesCross(p.Points, q.Points))
                    crossings++;
                if (
                    Overlaps(straights[i].Bounds, straights[j].Bounds)
                    && SegmentsCross(straights[i].A, straights[i].B, straights[j].A, straights[j].B)
                )
                    straightCrossings++;
            }
        }

        int occlusions = 0;
        float edgeLength = 0f;
        foreach (var (source, target, points, bounds) in paths)
        {
            for (int k = 1; k < points.Length; k++)
                edgeLength += Distance(points[k - 1], points[k]);

            bool hit = false;
            foreach (string id in placed)
            {
                if (hit || id == source || id == target)
                    continue;
                var rect = rects[id];
                if (!Overlaps(bounds, rect))
                    continue;
                for (int k = 1; k < points.Length && !hit; k++)
                    hit = SegmentHitsRect(points[k - 1], points[k], rect);
            }

            if (hit)
                occlusions++;
        }

        float minX = float.PositiveInfinity,
            minY = float.PositiveInfinity,
            maxX = float.NegativeInfinity,
            maxY = float.NegativeInfinity;
        foreach (string id in placed)
        {
            var r = rects[id];
            minX = MathF.Min(minX, r.X);
            minY = MathF.Min(minY, r.Y);
            maxX = MathF.Max(maxX, r.Right);
            maxY = MathF.Max(maxY, r.Bottom);
        }

        float width = placed.Count == 0 ? 0f : maxX - minX;
        float height = placed.Count == 0 ? 0f : maxY - minY;
        return new LayoutMetrics(crossings, straightCrossings, occlusions, width, height, edgeLength, repaired);
    }

    private static GraphRect RectOf(
        LayoutGraph graph,
        IReadOnlyDictionary<string, GraphPoint> positions,
        string id,
        Dictionary<string, GraphRect> memo
    )
    {
        if (memo.TryGetValue(id, out var known))
            return known;
        var node = graph[id];
        GraphRect rect;
        if (node.ParentId is null)
        {
            var p = positions[id];
            rect = new GraphRect(p.X, p.Y, node.Size.Width, node.Size.Height);
        }
        else
        {
            var parent = RectOf(graph, positions, node.ParentId, memo);
            rect = new GraphRect(parent.X + node.Offset.X, parent.Y + node.Offset.Y, node.Size.Width, node.Size.Height);
        }

        memo[id] = rect;
        return rect;
    }

    private static GraphPoint[] StepPath(GraphRect s, GraphRect t, GraphPoint centreS, GraphPoint centreT, bool leftToRight)
    {
        if (leftToRight)
        {
            if (t.X <= s.Right)
                return [centreS, centreT];
            float channel = t.X - ChannelInset;
            return [new(s.Right, centreS.Y), new(channel, centreS.Y), new(channel, centreT.Y), new(t.X, centreT.Y)];
        }

        if (t.Y <= s.Bottom)
            return [centreS, centreT];
        float row = t.Y - ChannelInset;
        return [new(centreS.X, s.Bottom), new(centreS.X, row), new(centreT.X, row), new(centreT.X, t.Y)];
    }

    private static GraphRect Bounds(GraphPoint[] points)
    {
        float minX = float.PositiveInfinity,
            minY = float.PositiveInfinity,
            maxX = float.NegativeInfinity,
            maxY = float.NegativeInfinity;
        foreach (var p in points)
        {
            minX = MathF.Min(minX, p.X);
            minY = MathF.Min(minY, p.Y);
            maxX = MathF.Max(maxX, p.X);
            maxY = MathF.Max(maxY, p.Y);
        }

        return new GraphRect(minX, minY, maxX - minX, maxY - minY);
    }

    private static bool Overlaps(GraphRect a, GraphRect b) =>
        a.X <= b.Right && b.X <= a.Right && a.Y <= b.Bottom && b.Y <= a.Bottom;

    private static bool PolylinesCross(GraphPoint[] p, GraphPoint[] q)
    {
        for (int i = 1; i < p.Length; i++)
        for (int j = 1; j < q.Length; j++)
            if (SegmentsCross(p[i - 1], p[i], q[j - 1], q[j]))
                return true;
        return false;
    }

    private static float Distance(GraphPoint a, GraphPoint b) =>
        MathF.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));

    /// <summary>Proper crossing only: touching at an endpoint or overlapping collinearly is not a crossing.</summary>
    internal static bool SegmentsCross(GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d)
    {
        static float Side(GraphPoint p, GraphPoint q, GraphPoint r) => ((q.X - p.X) * (r.Y - p.Y)) - ((q.Y - p.Y) * (r.X - p.X));
        float d1 = Side(a, b, c),
            d2 = Side(a, b, d),
            d3 = Side(c, d, a),
            d4 = Side(c, d, b);
        return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
    }

    /// <summary>Liang–Barsky clip: true when a positive length of the segment lies strictly inside the rectangle.</summary>
    internal static bool SegmentHitsRect(GraphPoint a, GraphPoint b, GraphRect rect)
    {
        float t0 = 0f,
            t1 = 1f;
        float dx = b.X - a.X,
            dy = b.Y - a.Y;
        foreach (
            var (p, q) in new[] { (-dx, a.X - rect.X), (dx, rect.Right - a.X), (-dy, a.Y - rect.Y), (dy, rect.Bottom - a.Y) }
        )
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
}
