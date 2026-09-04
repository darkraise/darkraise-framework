namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// For straight and curved edges: a card the centre-to-centre line of an edge passes through is
/// moved along the free axis of its column (the cross axis: y left-to-right, x top-to-bottom)
/// to the nearest position that clears the line by <c>clearance</c>, as long as that stays
/// within its slack — the room to the neighbouring cards whose extent overlaps its own along the
/// layer axis, less the node spacing — and inverts no order constraint it takes part in. Edges
/// are visited in list order, up to <c>passes</c> times, until a pass moves nothing.
/// </summary>
internal static class StraightOcclusionPass
{
    internal const int DefaultPasses = 4;

    internal static int Run(
        LayoutGraph graph,
        Dictionary<string, GraphPoint> positions,
        bool leftToRight,
        float nodeSpacing,
        float clearance,
        int passes
    )
    {
        var anchors = graph.Anchors;
        int n = anchors.Count;
        if (n < 2)
            return 0;

        var index = new Dictionary<string, int>(n);
        var footprint = new GraphRect[n];
        for (int i = 0; i < n; i++)
        {
            index[anchors[i].Id] = i;
            footprint[i] = graph.Footprint(anchors[i].Id);
        }

        // The layout frame: x along the layers, y along the free axis. Top-to-bottom is the same
        // pass on transposed rectangles.
        GraphRect Rect(int i)
        {
            var p = positions[anchors[i].Id];
            var f = footprint[i];
            return leftToRight
                ? new GraphRect(p.X + f.X, p.Y + f.Y, f.Width, f.Height)
                : new GraphRect(p.Y + f.Y, p.X + f.X, f.Height, f.Width);
        }

        void Shift(int i, float along)
        {
            var p = positions[anchors[i].Id];
            positions[anchors[i].Id] = leftToRight ? new GraphPoint(p.X, p.Y + along) : new GraphPoint(p.X + along, p.Y);
        }

        var edges = new List<(int A, int B)>();
        foreach (var edge in graph.Edges)
        {
            int a = index[graph.AnchorOf(edge.SourceId)];
            int b = index[graph.AnchorOf(edge.TargetId)];
            if (a != b)
                edges.Add((a, b));
        }

        var pairs = new List<(int U, int V)>[n];
        for (int i = 0; i < n; i++)
            pairs[i] = [];
        foreach (var c in graph.OrderConstraints)
        {
            int u = index[c.BeforeId];
            int v = index[c.AfterId];
            pairs[u].Add((u, v));
            pairs[v].Add((u, v));
        }

        bool Sorted(int i)
        {
            foreach (var (u, v) in pairs[i])
            {
                var pu = positions[anchors[u].Id];
                var pv = positions[anchors[v].Id];
                if (!(pv.Y > pu.Y || (pv.Y == pu.Y && pv.X > pu.X)))
                    return false;
            }

            return true;
        }

        static GraphPoint Centre(GraphRect r) => new(r.X + (r.Width / 2f), r.Y + (r.Height / 2f));

        int moved = 0;
        for (int pass = 0; pass < passes; pass++)
        {
            bool any = false;
            foreach (var (a, b) in edges)
            {
                var ca = Centre(Rect(a));
                var cb = Centre(Rect(b));
                if (MathF.Abs(cb.X - ca.X) < 0.001f)
                    continue; // a vertical line: no move along the free axis clears it

                for (int k = 0; k < n; k++)
                {
                    if (k == a || k == b)
                        continue;
                    var rect = Rect(k);
                    var grown = new GraphRect(
                        rect.X - clearance,
                        rect.Y - clearance,
                        rect.Width + (2f * clearance),
                        rect.Height + (2f * clearance)
                    );
                    if (!LayoutMetricsCounter.SegmentHitsRect(ca, cb, grown))
                        continue;

                    // The line's y over the card's x span.
                    float x0 = MathF.Max(grown.X, MathF.Min(ca.X, cb.X));
                    float x1 = MathF.Min(grown.Right, MathF.Max(ca.X, cb.X));
                    float slope = (cb.Y - ca.Y) / (cb.X - ca.X);
                    float y0 = ca.Y + ((x0 - ca.X) * slope);
                    float y1 = ca.Y + ((x1 - ca.X) * slope);
                    float lineLo = MathF.Min(y0, y1);
                    float lineHi = MathF.Max(y0, y1);

                    float up = (lineLo - clearance - 1f - rect.Height) - rect.Y;
                    float down = (lineHi + clearance + 1f) - rect.Y;

                    // Slack: the nearest cards above and below whose x extent overlaps this one's.
                    float ceiling = float.NegativeInfinity;
                    float floor = float.PositiveInfinity;
                    for (int j = 0; j < n; j++)
                    {
                        if (j == k)
                            continue;
                        var other = Rect(j);
                        if (other.X >= rect.Right || rect.X >= other.Right)
                            continue;
                        if (other.Bottom <= rect.Y + 0.001f)
                            ceiling = MathF.Max(ceiling, other.Bottom);
                        else if (other.Y >= rect.Bottom - 0.001f)
                            floor = MathF.Min(floor, other.Y);
                    }

                    float least = float.IsNegativeInfinity(ceiling) ? float.NegativeInfinity : ceiling + nodeSpacing - rect.Y;
                    float most = float.IsPositiveInfinity(floor)
                        ? float.PositiveInfinity
                        : floor - nodeSpacing - rect.Height - rect.Y;

                    bool applied = false;
                    foreach (float delta in MathF.Abs(up) <= MathF.Abs(down) ? new[] { up, down } : new[] { down, up })
                    {
                        if (delta < least || delta > most)
                            continue;
                        Shift(k, delta);
                        if (Sorted(k))
                        {
                            applied = true;
                            break;
                        }

                        Shift(k, -delta);
                    }

                    if (applied)
                    {
                        moved++;
                        any = true;
                        break; // the edge's other hits are re-examined next pass on fresh geometry
                    }
                }
            }

            if (!any)
                break;
        }

        return moved;
    }
}
