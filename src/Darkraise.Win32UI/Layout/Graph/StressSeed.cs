namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The structural seed: a tidy tree in which each subtree owns a band of height leaves × L (East
/// wedge, reading east) or a sector of a circle around its hub (Full wedge), children in rank
/// order so the order constraints — chains over siblings and roots — mostly hold before the first
/// projection. Rings are then re-laid as regular polygons in cycle order, each member's own
/// subtree translated with it. Disjoint bands and sectors give a tree no crossings at all.
/// </summary>
internal static class StressSeed
{
    public static void Place(StressStructure s, float L, Func<string, Wedge>? wedgeOf, float[] x, float[] y)
    {
        var wedge = new Wedge[s.Count];
        for (int i = 0; i < s.Count; i++)
        {
            var w = wedgeOf?.Invoke(s.Anchors[i].Id) ?? Wedge.Auto;
            if (w == Wedge.Auto)
                w = s.Parent[i] < 0 ? Wedge.Full : Wedge.East;
            wedge[i] = w;
        }

        // Band height of a subtree: leaves × L for an East node; a Full hub reserves the diameter
        // of its outermost ring so neighbouring bands never enter its circle.
        var band = new float[s.Count];
        for (int k = s.BfsOrder.Length - 1; k >= 0; k--)
        {
            int i = s.BfsOrder[k];
            band[i] =
                wedge[i] == Wedge.Full && s.Children[i].Length > 0
                    ? MathF.Max(L, 2f * Radius(s, i, L) * s.Height[i])
                    : MathF.Max(L, s.Children[i].Sum(c => band[c]));
        }

        float top = 0f;
        foreach (int root in s.Roots)
        {
            PlaceEast(s, root, 0f, top, wedge, band, L, x, y);
            top += band[root];
        }

        foreach (int[] ring in s.Rings)
            LayRing(s, ring, L, x, y);
    }

    private static float Radius(StressStructure s, int hub, float L) => L * MathF.Max(1f, s.Leaves[hub] / 4f);

    /// <summary>Node at (left, band centre); East children stacked below one another in the band.</summary>
    private static void PlaceEast(
        StressStructure s,
        int node,
        float left,
        float top,
        Wedge[] wedge,
        float[] band,
        float L,
        float[] x,
        float[] y
    )
    {
        x[node] = left;
        y[node] = top + (band[node] / 2f);
        if (s.Children[node].Length == 0)
            return;

        if (wedge[node] == Wedge.Full)
        {
            PlaceRadial(s, node, 0f, 2f * MathF.PI, 1, L, x, y);
            return;
        }

        float childTop = top + ((band[node] - s.Children[node].Sum(c => band[c])) / 2f);
        foreach (int child in s.Children[node])
        {
            PlaceEast(s, child, left + L, childTop, wedge, band, L, x, y);
            childTop += band[child];
        }
    }

    /// <summary>Children of <paramref name="hub"/> on ring <paramref name="ring"/> around the
    /// Full hub's centre, each subtree owning a sector proportional to its leaves.</summary>
    private static void PlaceRadial(StressStructure s, int hub, float from, float to, int ring, float L, float[] x, float[] y)
    {
        // The hub whose circle this is: walk back up the number of rings we are out.
        int root = hub;
        while (s.Parent[root] >= 0 && ring > 1)
        {
            root = s.Parent[root];
            ring--;
        }
        float centreX = x[root];
        float centreY = y[root];
        int depthOut = s.Depth[hub] - s.Depth[root] + 1;
        float radius = Radius(s, root, L) * depthOut;

        int totalLeaves = s.Leaves[hub];
        float angle = from;
        foreach (int child in s.Children[hub])
        {
            float span = (to - from) * s.Leaves[child] / totalLeaves;
            float mid = angle + (span / 2f);
            x[child] = centreX + (radius * MathF.Cos(mid));
            y[child] = centreY + (radius * MathF.Sin(mid));
            if (s.Children[child].Length > 0)
                PlaceRadial(s, child, angle, angle + span, depthOut + 1, L, x, y);
            angle += span;
        }
    }

    private static void LayRing(StressStructure s, int[] ring, float L, float[] x, float[] y)
    {
        float cx = 0f,
            cy = 0f;
        foreach (int i in ring)
        {
            cx += x[i] / ring.Length;
            cy += y[i] / ring.Length;
        }
        // Chord of at least L between neighbours: r = L / (2 sin(π / n)).
        float radius = MathF.Max(L, L / (2f * MathF.Sin(MathF.PI / ring.Length)));
        var inRing = new HashSet<int>(ring);
        for (int k = 0; k < ring.Length; k++)
        {
            int i = ring[k];
            float angle = (-MathF.PI / 2f) + (2f * MathF.PI * k / ring.Length);
            float nx = cx + (radius * MathF.Cos(angle));
            float ny = cy + (radius * MathF.Sin(angle));
            Translate(s, i, nx - x[i], ny - y[i], inRing, x, y);
        }
    }

    private static void Translate(StressStructure s, int node, float dx, float dy, HashSet<int> stop, float[] x, float[] y)
    {
        x[node] += dx;
        y[node] += dy;
        foreach (int child in s.Children[node])
        {
            if (!stop.Contains(child))
                Translate(s, child, dx, dy, stop, x, y);
        }
    }
}
