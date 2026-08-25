namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

/// <summary>Seeded random graphs: anchors first (so anchor index is rank), then attached nodes;
/// constraints always point from a lower anchor index to a higher one, so they are acyclic.
/// <paramref name="span"/> bounds how far apart in rank an edge's ends may be — a script's links
/// are local, so its layered form has few long edges — and 0 leaves edges unbounded.</summary>
internal static class LayoutTestGraphs
{
    internal static LayoutGraph Random(int seed, int anchors, int edges, int constraints, int attached, int span = 0)
    {
        var random = new Random(seed);
        var nodes = new List<LayoutNode>(anchors + attached);
        for (int i = 0; i < anchors; i++)
            nodes.Add(new LayoutNode($"n{i}", new GraphSize(40f + random.Next(80), 20f + random.Next(40))));
        for (int i = 0; i < attached; i++)
        {
            int parent = random.Next(anchors);
            nodes.Add(new LayoutNode($"c{i}", new GraphSize(30f, 16f), $"n{parent}", new GraphPoint(nodes[parent].Size.Width + 8f, 0f)));
        }

        var edgeList = new List<LayoutEdge>(edges);
        var seen = new HashSet<(int, int)>();
        while (edgeList.Count < edges)
        {
            int u = random.Next(anchors);
            int v = span > 0 ? Math.Min(anchors - 1, u + 1 + random.Next(span)) : random.Next(anchors);
            if (u != v && seen.Add((u, v)))
                edgeList.Add(new LayoutEdge($"n{u}", $"n{v}"));
        }

        var constraintList = new List<LayoutOrderConstraint>(constraints);
        var seenConstraints = new HashSet<(int, int)>();
        while (constraintList.Count < constraints)
        {
            int u = random.Next(anchors);
            int v = random.Next(anchors);
            if (u < v && seenConstraints.Add((u, v)))
                constraintList.Add(new LayoutOrderConstraint($"n{u}", $"n{v}"));
        }

        return new LayoutGraph(nodes, edgeList, constraintList);
    }
}
