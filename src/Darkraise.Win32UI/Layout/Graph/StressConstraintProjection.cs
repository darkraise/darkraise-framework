namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Keeps the compiler's (Y, then X) order over constrained pairs inside the relaxation. A pair
/// (u before v) holds when v is at least δ below u, or on exactly u's row and at least δ to its
/// right. A violator takes the cheaper of the two fixes and carries the members of its forest
/// subtree that take part in no constraint; a constrained member is left to its own pair, which
/// is what keeps a sweep from chasing its own tail. Sweeps repeat to a fixed point under a guard.
/// </summary>
internal static class StressConstraintProjection
{
    public static (int Before, int After)[] Pairs(StressStructure s, LayoutGraph graph) =>
        graph
            .OrderConstraints.Select(c => (Before: s.Index[c.BeforeId], After: s.Index[c.AfterId]))
            .OrderBy(p => s.RankOf[p.Before])
            .ThenBy(p => s.RankOf[p.After])
            .ToArray();

    public static int[][] CarryLists(StressStructure s, (int Before, int After)[] pairs)
    {
        var constrained = new bool[s.Count];
        foreach (var (before, after) in pairs)
        {
            constrained[before] = true;
            constrained[after] = true;
        }

        var carry = new int[s.Count][];
        for (int i = 0; i < s.Count; i++)
        {
            var list = new List<int>();
            Collect(s, i, constrained, list);
            carry[i] = list.ToArray();
        }
        return carry;
    }

    private static void Collect(StressStructure s, int node, bool[] constrained, List<int> into)
    {
        foreach (int child in s.Children[node])
        {
            if (!constrained[child])
                into.Add(child);
            Collect(s, child, constrained, into);
        }
    }

    /// <summary>A fix lands at y[u] + δ, and in float that difference can read a hair under δ —
    /// by a few ulps of the coordinate, which past a hundred thousand units is more than any
    /// fixed fraction of δ. Without slack the same pair would be fixed every sweep until the
    /// guard ran out.</summary>
    public static bool Satisfied(float[] x, float[] y, int u, int v, float delta)
    {
        float scale = MathF.Max(MathF.Max(MathF.Abs(x[u]), MathF.Abs(x[v])), MathF.Max(MathF.Abs(y[u]), MathF.Abs(y[v])));
        float margin = delta - MathF.Max(delta * 1e-4f, 4f * (MathF.BitIncrement(scale) - scale));
        return y[v] - y[u] >= margin || (y[v] == y[u] && x[v] - x[u] >= margin);
    }

    public static bool Project(
        float[] x,
        float[] y,
        (int Before, int After)[] pairs,
        int[][] carry,
        float delta,
        int guard,
        out int fixes
    )
    {
        fixes = 0;
        for (int sweep = 0; sweep <= guard; sweep++)
        {
            int moved = 0;
            foreach (var (u, v) in pairs)
            {
                if (Satisfied(x, y, u, v, delta))
                    continue;

                float downCost = y[u] + delta - y[v];
                float rowCost = MathF.Abs(y[v] - y[u]) + MathF.Max(0f, x[u] + delta - x[v]);
                // A fix never moves v up. Snapping a v that already sits below u back onto u's
                // row would re-break a pair an earlier before had just settled, and the two would
                // trade fixes forever; monotone moves settle in at most a sweep per DAG level.
                bool down = y[v] > y[u] || downCost <= rowCost;
                float dx = down ? 0f : MathF.Max(0f, x[u] + delta - x[v]);
                float dy = down ? downCost : y[u] - y[v];

                x[v] += dx;
                // Assigned, not accumulated: the row case must land on u's row exactly, and the
                // down case exactly δ below it, or a later float step could sit a hair off.
                y[v] = down ? y[u] + delta : y[u];
                foreach (int carried in carry[v])
                {
                    x[carried] += dx;
                    y[carried] += dy;
                }
                moved++;
            }

            fixes += moved;
            if (moved == 0)
                return true;
        }

        return false;
    }
}
