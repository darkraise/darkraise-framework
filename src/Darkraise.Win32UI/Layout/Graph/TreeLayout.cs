namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// A tree layout over a spanning forest: roots are the anchors with no incoming edge, in rank
/// order (a component that is all cycle takes its lowest-ranked member), children are found
/// breadth-first in rank order, and every other edge is left for the renderer. Trees stack down
/// the cross axis in root order. Order constraints are not structural here, so the float repair
/// runs before return and reports through <see cref="LayoutMetrics.Repaired"/>.
/// </summary>
public sealed class TreeLayout : IGraphLayout
{
    private sealed record Placed(
        Dictionary<int, GraphPoint> At,
        List<(float Top, float Bottom)> Contour,
        float Width,
        float Height
    );

    public TreeLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var anchors = graph.Anchors;
        var positions = new Dictionary<string, GraphPoint>(anchors.Count);
        if (anchors.Count == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        bool leftToRight = Options.Orientation == LayoutOrientation.LeftToRight;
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
            width[i] = leftToRight ? footprint.Width : footprint.Height;
            height[i] = leftToRight ? footprint.Height : footprint.Width;
            boxX[i] = leftToRight ? footprint.X : footprint.Y;
            boxY[i] = leftToRight ? footprint.Y : footprint.X;
        }

        var outgoing = new List<int>[n];
        var inDegree = new int[n];
        for (int i = 0; i < n; i++)
            outgoing[i] = [];
        var seen = new HashSet<(int, int)>();
        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u != v && seen.Add((u, v)))
            {
                outgoing[u].Add(v);
                inDegree[v]++;
            }
        }

        for (int i = 0; i < n; i++)
            outgoing[i].Sort();

        var children = new List<int>[n];
        var visited = new bool[n];
        var roots = new List<int>();
        for (int i = 0; i < n; i++)
            children[i] = [];
        for (int i = 0; i < n; i++)
            if (!visited[i] && inDegree[i] == 0)
                Grow(i);
        for (int i = 0; i < n; i++)
            if (!visited[i])
                Grow(i);

        void Grow(int root)
        {
            visited[root] = true;
            roots.Add(root);
            var queue = new Queue<int>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                int node = queue.Dequeue();
                foreach (int next in outgoing[node])
                {
                    if (visited[next])
                        continue;
                    visited[next] = true;
                    children[node].Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        var x = new float[n];
        var y = new float[n];
        float top = 0f;
        foreach (int root in roots)
        {
            var placed =
                Options.Placer == TreePlacer.Layered
                    ? PlaceLayered(root, children, outgoing, width, height)
                    : PlaceCompact(root, children, width, height);
            foreach (var (node, at) in placed.At)
            {
                x[node] = at.X;
                y[node] = top + at.Y;
            }

            top += placed.Height + (Options.NodeSpacing * 2f);
        }

        for (int i = 0; i < n; i++)
        {
            float bx = x[i] - boxX[i];
            float by = y[i] - boxY[i];
            positions[anchors[i].Id] = leftToRight ? new GraphPoint(bx, by) : new GraphPoint(by, bx);
        }

        if (Options.EdgeStyle != LayoutEdgeStyle.Orthogonal)
            StraightOcclusionPass.Run(
                graph,
                positions,
                leftToRight,
                Options.NodeSpacing,
                Options.EdgeStyle == LayoutEdgeStyle.Curved ? Options.NodeSpacing : 0f,
                StraightOcclusionPass.DefaultPasses
            );

        var rank = anchors.Select(a => a.Id).ToList();
        if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rank, 1f, out int repaired))
            return LayoutResult.Refused("The order constraints could not be satisfied by the tree layout.");
        repaired += LayoutOrderRepair.SeparateAcross(graph, positions, Options.NodeSpacing);
        return new LayoutResult(
            positions,
            LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight, Options.EdgeStyle)
        );
    }

    /// <summary>The gap before a column that <paramref name="arriving"/> edges enter: a channel each plus one, when the edges are orthogonal.</summary>
    private float Gap(int arriving) =>
        Options.EdgeStyle == LayoutEdgeStyle.Orthogonal && Options.EdgeSpacing > 0f && arriving > 1
            ? MathF.Max(Options.LayerSpacing, (arriving + 1) * Options.EdgeSpacing)
            : Options.LayerSpacing;

    /// <summary>
    /// Reingold–Tilford by contour: a subtree's contour is its (top, bottom) extent per depth; each
    /// sibling subtree is dropped just far enough below the merged contour of the ones before it at
    /// every depth they share; the parent is centred on (or aligned with the first of) its children.
    /// Depth d sits at the sum of the widest node at each shallower depth plus the layer spacing,
    /// computed over the whole tree so columns line up across branches.
    /// </summary>
    private Placed PlaceLayered(int root, List<int>[] children, List<int>[] outgoing, float[] width, float[] height)
    {
        var depthWidth = new List<float>();
        var depthOf = new Dictionary<int, int>();
        Measure(root, 0);
        void Measure(int node, int depth)
        {
            if (depthWidth.Count <= depth)
                depthWidth.Add(0f);
            depthWidth[depth] = MathF.Max(depthWidth[depth], width[node]);
            depthOf[node] = depth;
            foreach (int child in children[node])
                Measure(child, depth + 1);
        }

        // Every edge into a node of this tree counts toward its column's channels, tree edge or not.
        var arriving = new int[depthWidth.Count];
        foreach (var (node, _) in depthOf.OrderBy(p => p.Key))
        foreach (int target in outgoing[node])
            if (depthOf.TryGetValue(target, out int depth))
                arriving[depth]++;

        var columnX = new float[depthWidth.Count];
        for (int d = 1; d < columnX.Length; d++)
            columnX[d] = columnX[d - 1] + depthWidth[d - 1] + Gap(arriving[d]);

        return Place(root, 0);

        Placed Place(int node, int depth)
        {
            var at = new Dictionary<int, GraphPoint>();
            if (children[node].Count == 0)
            {
                at[node] = new GraphPoint(columnX[depth], 0f);
                return new Placed(at, [(0f, height[node])], columnX[depth] + width[node], height[node]);
            }

            var merged = new List<(float Top, float Bottom)>();
            float firstChildTop = 0f;
            float lastChildBottom = 0f;
            for (int c = 0; c < children[node].Count; c++)
            {
                var sub = Place(children[node][c], depth + 1);
                float shift = 0f;
                for (int d = 0; d < merged.Count && d < sub.Contour.Count; d++)
                    shift = MathF.Max(shift, merged[d].Bottom + Options.NodeSpacing - sub.Contour[d].Top);

                foreach (var (child, p) in sub.At)
                    at[child] = new GraphPoint(p.X, p.Y + shift);
                for (int d = 0; d < sub.Contour.Count; d++)
                {
                    var (t, b) = (sub.Contour[d].Top + shift, sub.Contour[d].Bottom + shift);
                    if (d < merged.Count)
                        merged[d] = (MathF.Min(merged[d].Top, t), MathF.Max(merged[d].Bottom, b));
                    else
                        merged.Add((t, b));
                }

                if (c == 0)
                    firstChildTop = sub.Contour[0].Top + shift;
                lastChildBottom = sub.Contour[0].Bottom + shift;
            }

            float parentY =
                Options.ParentAlignment == ParentAlignment.Centre
                    ? ((firstChildTop + lastChildBottom) / 2f) - (height[node] / 2f)
                    : firstChildTop;

            // A parent taller than its children's span would poke above the subtree: push everything down.
            float lift = MathF.Max(0f, -parentY);
            parentY += lift;
            if (lift > 0f)
            {
                foreach (var key in at.Keys.ToList())
                    at[key] = new GraphPoint(at[key].X, at[key].Y + lift);
                for (int d = 0; d < merged.Count; d++)
                    merged[d] = (merged[d].Top + lift, merged[d].Bottom + lift);
            }

            at[node] = new GraphPoint(columnX[depth], parentY);
            var contour = new List<(float Top, float Bottom)> { (parentY, parentY + height[node]) };
            contour.AddRange(merged);
            float bottom = contour.Max(c => c.Bottom);
            float right = at.Max(p => p.Value.X + width[p.Key]);
            return new Placed(at, contour, right, bottom);
        }
    }

    /// <summary>
    /// Bounding boxes: a subtree is its node on the left and its children's boxes to the right —
    /// one column for up to three children, a near-square grid of equal cells for more — with the
    /// parent centred on (or aligned with the top of) that arrangement.
    /// </summary>
    private Placed PlaceCompact(int root, List<int>[] children, float[] width, float[] height)
    {
        return Place(root);

        Placed Place(int node)
        {
            var at = new Dictionary<int, GraphPoint>();
            if (children[node].Count == 0)
            {
                at[node] = new GraphPoint(0f, 0f);
                return new Placed(at, [(0f, height[node])], width[node], height[node]);
            }

            var boxes = children[node].Select(Place).ToList();
            int columns = boxes.Count <= 3 ? 1 : (int)Math.Ceiling(Math.Sqrt(boxes.Count));
            int rows = (boxes.Count + columns - 1) / columns;
            float cellWidth = boxes.Max(b => b.Width);
            float cellHeight = boxes.Max(b => b.Height);
            float gridLeft = width[node] + Gap(children[node].Count);
            float gridWidth = (columns * cellWidth) + ((columns - 1) * Options.LayerSpacing);
            float gridHeight = (rows * cellHeight) + ((rows - 1) * Options.NodeSpacing);

            float parentY = Options.ParentAlignment == ParentAlignment.Centre ? (gridHeight - height[node]) / 2f : 0f;
            float lift = MathF.Max(0f, -parentY);
            parentY += lift;

            for (int k = 0; k < boxes.Count; k++)
            {
                float cellX = gridLeft + ((k % columns) * (cellWidth + Options.LayerSpacing));
                float cellY = lift + ((k / columns) * (cellHeight + Options.NodeSpacing));
                foreach (var (child, p) in boxes[k].At)
                    at[child] = new GraphPoint(p.X + cellX, p.Y + cellY);
            }

            at[node] = new GraphPoint(0f, parentY);
            float totalHeight = MathF.Max(parentY + height[node], lift + gridHeight);
            return new Placed(at, [(0f, totalHeight)], gridLeft + gridWidth, totalHeight);
        }
    }
}
