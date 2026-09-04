namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Sparse stress majorisation. Every point has targets: the nodes within <c>Hops</c> of it at
/// their hop distance × L (weight 1/d²), and every pivot at its BFS distance (weight 1/d²/Pivots).
/// A step moves each point, in BFS order, to the weighted mean of the positions its targets imply,
/// plus a short-range push off any non-neighbour nearer than L and off any non-incident edge
/// nearer than L/2, both found through the grid. The order projection runs after every step. The
/// loop stops when the largest move is under L/100 or at MaxIterations.
/// </summary>
internal static class StressRelaxation
{
    private const int Unreached = int.MaxValue;

    public static bool Run(
        StressStructure s,
        float[] x,
        float[] y,
        float L,
        StressLayoutOptions options,
        (int Before, int After)[] pairs,
        int[][] carry,
        out int iterations
    )
    {
        iterations = 0;
        int n = s.Count;
        if (n < 2)
            return true;

        var (targetId, targetHops) = HopTargets(s, Math.Max(1, options.Hops));
        var pivots = Pivots(s, Math.Max(0, Math.Min(options.Pivots, n)));
        var pivotDistance = new int[pivots.Length][];
        for (int p = 0; p < pivots.Length; p++)
            pivotDistance[p] = Bfs(s, pivots[p], Unreached);

        float delta = MathF.Max(L / 4f, 1f);
        int guard = pairs.Length + n;
        var grid = new PointGrid(L);
        var hits = new List<int>();
        var edges = Edges(s);
        float pivotWeight = pivots.Length == 0 ? 0f : 1f / pivots.Length;

        for (iterations = 1; iterations <= options.MaxIterations; iterations++)
        {
            grid.Clear();
            for (int i = 0; i < n; i++)
                grid.AddPoint(i, x[i], y[i]);
            for (int e = 0; e < edges.Length; e++)
                grid.AddSegment(e, x[edges[e].A], y[edges[e].A], x[edges[e].B], y[edges[e].B]);

            float largest = 0f;
            foreach (int i in s.BfsOrder)
            {
                float sumW = 0f,
                    sumX = 0f,
                    sumY = 0f;

                for (int k = 0; k < targetId[i].Length; k++)
                {
                    int j = targetId[i][k];
                    float ideal = targetHops[i][k] * L;
                    float w = 1f / (targetHops[i][k] * targetHops[i][k]);
                    Accumulate(x, y, i, j, ideal, w, ref sumW, ref sumX, ref sumY);
                }

                for (int p = 0; p < pivots.Length; p++)
                {
                    int j = pivots[p];
                    int d = pivotDistance[p][i];
                    if (j == i || d == Unreached || d == 0)
                        continue;
                    Accumulate(x, y, i, j, d * L, pivotWeight / (d * d), ref sumW, ref sumX, ref sumY);
                }

                grid.QueryPoints(x[i], y[i], L, hits);
                foreach (int j in hits)
                {
                    if (j == i || s.AreAdjacent(i, j))
                        continue;
                    float dx = x[i] - x[j];
                    float dy = y[i] - y[j];
                    float dist = MathF.Sqrt((dx * dx) + (dy * dy));
                    if (dist >= L)
                        continue;
                    Accumulate(x, y, i, j, L, 1f, ref sumW, ref sumX, ref sumY);
                }

                grid.QuerySegments(x[i], y[i], L / 2f, hits);
                foreach (int e in hits)
                {
                    var (a, b) = edges[e];
                    if (a == i || b == i)
                        continue;
                    var (px, py, dist) = Nearest(x[a], y[a], x[b], y[b], x[i], y[i]);
                    if (dist >= L / 2f)
                        continue;
                    // Push off the segment along its normal; a point exactly on the line takes
                    // the segment's left normal so the direction is defined and deterministic.
                    float nx = x[i] - px,
                        ny = y[i] - py;
                    if (dist < 1e-4f)
                    {
                        float ex = x[b] - x[a],
                            ey = y[b] - y[a];
                        float len = MathF.Max(1e-4f, MathF.Sqrt((ex * ex) + (ey * ey)));
                        nx = ey / len;
                        ny = -ex / len;
                        dist = 1f;
                    }
                    sumW += 1f;
                    sumX += px + (nx / dist * (L / 2f));
                    sumY += py + (ny / dist * (L / 2f));
                }

                if (sumW <= 0f)
                    continue;
                float newX = sumX / sumW;
                float newY = sumY / sumW;
                largest = MathF.Max(largest, MathF.Abs(newX - x[i]) + MathF.Abs(newY - y[i]));
                x[i] = newX;
                y[i] = newY;
            }

            if (!StressConstraintProjection.Project(x, y, pairs, carry, delta, guard, out _))
                return false;

            if (largest < L / 100f)
                return true;
        }

        iterations = options.MaxIterations;
        return true;
    }

    private static void Accumulate(
        float[] x,
        float[] y,
        int i,
        int j,
        float ideal,
        float w,
        ref float sumW,
        ref float sumX,
        ref float sumY
    )
    {
        float dx = x[i] - x[j];
        float dy = y[i] - y[j];
        float dist = MathF.Sqrt((dx * dx) + (dy * dy));
        if (dist < 1e-4f)
        {
            // Coincident: deal the direction from the indices so it is defined and deterministic.
            dx = i > j ? 1f : -1f;
            dy = 0f;
            dist = 1f;
        }
        sumW += w;
        sumX += w * (x[j] + (dx / dist * ideal));
        sumY += w * (y[j] + (dy / dist * ideal));
    }

    private static (float X, float Y, float Distance) Nearest(float ax, float ay, float bx, float by, float px, float py)
    {
        float ex = bx - ax,
            ey = by - ay;
        float len2 = (ex * ex) + (ey * ey);
        float t = len2 < 1e-8f ? 0f : Math.Clamp((((px - ax) * ex) + ((py - ay) * ey)) / len2, 0f, 1f);
        float qx = ax + (t * ex),
            qy = ay + (t * ey);
        return (qx, qy, MathF.Sqrt(((px - qx) * (px - qx)) + ((py - qy) * (py - qy))));
    }

    private static (int A, int B)[] Edges(StressStructure s)
    {
        var list = new List<(int, int)>();
        for (int a = 0; a < s.Count; a++)
            foreach (int b in s.Adjacent[a])
                if (a < b)
                    list.Add((a, b));
        return list.ToArray();
    }

    /// <summary>Per node: the nodes within <paramref name="hops"/> (excluding itself) and their hop
    /// distance, in ascending index order.</summary>
    private static (int[][] Ids, int[][] Hops) HopTargets(StressStructure s, int hops)
    {
        var ids = new int[s.Count][];
        var distances = new int[s.Count][];
        var seen = new int[s.Count];
        Array.Fill(seen, -1);
        var found = new List<(int Id, int Hop)>();
        for (int i = 0; i < s.Count; i++)
        {
            found.Clear();
            var frontier = new List<int> { i };
            seen[i] = i;
            for (int hop = 1; hop <= hops && frontier.Count > 0; hop++)
            {
                var next = new List<int>();
                foreach (int node in frontier)
                {
                    foreach (int adj in s.Adjacent[node])
                    {
                        if (seen[adj] == i)
                            continue;
                        seen[adj] = i;
                        found.Add((adj, hop));
                        next.Add(adj);
                    }
                }
                frontier = next;
            }
            found.Sort((p, q) => p.Id.CompareTo(q.Id));
            ids[i] = found.Select(f => f.Id).ToArray();
            distances[i] = found.Select(f => f.Hop).ToArray();
        }
        return (ids, distances);
    }

    /// <summary>Farthest-first traversal from the lowest-ranked anchor; ties break by index.</summary>
    private static int[] Pivots(StressStructure s, int count)
    {
        if (count == 0)
            return [];
        var pivots = new List<int> { s.RankOrder[0] };
        var nearest = Bfs(s, pivots[0], Unreached);
        while (pivots.Count < count)
        {
            int best = -1;
            int bestDistance = -1;
            for (int i = 0; i < s.Count; i++)
            {
                int d = nearest[i] == Unreached ? int.MaxValue - 1 : nearest[i];
                if (d > bestDistance)
                {
                    best = i;
                    bestDistance = d;
                }
            }
            if (best < 0 || bestDistance == 0)
                break;
            pivots.Add(best);
            var fromNew = Bfs(s, best, Unreached);
            for (int i = 0; i < s.Count; i++)
                nearest[i] = Math.Min(nearest[i], fromNew[i]);
        }
        return pivots.ToArray();
    }

    private static int[] Bfs(StressStructure s, int source, int unreached)
    {
        var distance = new int[s.Count];
        Array.Fill(distance, unreached);
        distance[source] = 0;
        var queue = new Queue<int>();
        queue.Enqueue(source);
        while (queue.Count > 0)
        {
            int node = queue.Dequeue();
            foreach (int adj in s.Adjacent[node])
            {
                if (distance[adj] != unreached)
                    continue;
                distance[adj] = distance[node] + 1;
                queue.Enqueue(adj);
            }
        }
        return distance;
    }
}
