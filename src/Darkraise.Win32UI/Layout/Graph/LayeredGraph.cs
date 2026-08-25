namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The hierarchical layout's working graph: anchors only (edges collapsed onto anchors, self
/// links dropped, duplicates merged), back edges reversed so the rest is a DAG, a longest-path
/// layering pulled toward successors, and one dummy node per (source, crossed layer) so a long
/// edge's horizontal run — which the renderer draws at its source's row — reserves space in every
/// column it crosses. Index order is rank: anchors in list order, then dummies in edge order.
/// Layer 0 is the leftmost column when the caller lays out left-to-right; with
/// <c>swapAxes</c> the caller feeds heights as widths and reads the result transposed.
/// </summary>
internal sealed class LayeredGraph
{
    public int RealCount { get; private set; }

    public int Count => Width.Count;

    public List<string> Ids { get; } = [];

    public List<float> Width { get; } = [];

    public List<float> Height { get; } = [];

    /// <summary>Footprint origin relative to the anchor, per real node, so the caller can turn a
    /// box position back into an anchor position.</summary>
    public List<float> BoxX { get; } = [];

    public List<float> BoxY { get; } = [];

    public List<int> Layer { get; } = [];

    /// <summary>Segment adjacency in DAG direction; a long edge appears as a chain through its dummies.</summary>
    public List<List<int>> Out { get; } = [];

    public List<List<int>> In { get; } = [];

    /// <summary>For a dummy, the real node whose edge it belongs to; -1 for a real node.</summary>
    public List<int> DummySource { get; } = [];

    public List<List<int>> Layers { get; } = [];

    public List<int> Position { get; } = [];

    public List<(int Before, int After)> Constraints { get; } = [];

    internal static LayeredGraph Build(LayoutGraph graph, float edgeThickness, bool swapAxes)
    {
        var g = new LayeredGraph();
        var index = new Dictionary<string, int>(graph.Anchors.Count);
        foreach (var anchor in graph.Anchors)
        {
            index[anchor.Id] = g.Ids.Count;
            g.Ids.Add(anchor.Id);
            var footprint = graph.Footprint(anchor.Id);
            g.Width.Add(swapAxes ? footprint.Height : footprint.Width);
            g.Height.Add(swapAxes ? footprint.Width : footprint.Height);
            g.BoxX.Add(swapAxes ? footprint.Y : footprint.X);
            g.BoxY.Add(swapAxes ? footprint.X : footprint.Y);
            g.AddSlot(0, -1);
        }

        g.RealCount = g.Ids.Count;

        var edges = new List<(int U, int V)>();
        var seen = new HashSet<(int, int)>();
        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u != v && seen.Add((u, v)))
                edges.Add((u, v));
        }

        foreach (var constraint in graph.OrderConstraints)
            g.Constraints.Add((index[constraint.BeforeId], index[constraint.AfterId]));

        var dag = RemoveCycles(g.RealCount, edges);
        g.AssignLayers(dag);
        g.InsertDummies(dag, edgeThickness);
        return g;
    }

    private void AddSlot(int layer, int dummySource)
    {
        Layer.Add(layer);
        Out.Add([]);
        In.Add([]);
        DummySource.Add(dummySource);
        Position.Add(0);
    }

    /// <summary>
    /// Depth-first in rank order; an edge into a node still on the stack is a back edge and comes
    /// out reversed. A two-cycle collapses to one edge. Everything else keeps its direction and
    /// its order.
    /// </summary>
    internal static List<(int U, int V)> RemoveCycles(int count, List<(int U, int V)> edges)
    {
        var outgoing = new List<int>[count];
        for (int i = 0; i < count; i++)
            outgoing[i] = [];
        foreach (var (u, v) in edges)
            outgoing[u].Add(v);

        var state = new int[count];
        var reversed = new HashSet<(int, int)>();
        var stack = new Stack<(int Node, int Next)>();
        for (int root = 0; root < count; root++)
        {
            if (state[root] != 0)
                continue;
            state[root] = 1;
            stack.Push((root, 0));
            while (stack.Count > 0)
            {
                var (node, next) = stack.Pop();
                if (next < outgoing[node].Count)
                {
                    stack.Push((node, next + 1));
                    int target = outgoing[node][next];
                    if (state[target] == 0)
                    {
                        state[target] = 1;
                        stack.Push((target, 0));
                    }
                    else if (state[target] == 1)
                    {
                        reversed.Add((node, target));
                    }
                }
                else
                {
                    state[node] = 2;
                }
            }
        }

        var result = new List<(int U, int V)>(edges.Count);
        var seen = new HashSet<(int, int)>();
        foreach (var (u, v) in edges)
        {
            var edge = reversed.Contains((u, v)) ? (v, u) : (u, v);
            if (seen.Add(edge))
                result.Add(edge);
        }

        return result;
    }

    private void AssignLayers(List<(int U, int V)> dag)
    {
        int n = RealCount;
        var outgoing = new List<int>[n];
        var inDegree = new int[n];
        for (int i = 0; i < n; i++)
            outgoing[i] = [];
        foreach (var (u, v) in dag)
        {
            outgoing[u].Add(v);
            inDegree[v]++;
        }

        // Longest path from the sources, sources released in rank order.
        var ready = new List<int>();
        for (int i = 0; i < n; i++)
            if (inDegree[i] == 0)
                ready.Add(i);
        for (int cursor = 0; cursor < ready.Count; cursor++)
        {
            int node = ready[cursor];
            foreach (int target in outgoing[node])
            {
                Layer[target] = Math.Max(Layer[target], Layer[node] + 1);
                if (--inDegree[target] == 0)
                    ready.Add(target);
            }
        }

        // Pull every node right into the slack under its successors, deepest first so a
        // predecessor can follow its successor on the same pass.
        var deepestFirst = Enumerable.Range(0, n).OrderByDescending(i => Layer[i]).ThenBy(i => i).ToList();
        foreach (int node in deepestFirst)
        {
            int? nearest = null;
            foreach (int target in outgoing[node])
                nearest = nearest is { } known ? Math.Min(known, Layer[target]) : Layer[target];
            if (nearest is { } next && next - 1 > Layer[node])
                Layer[node] = next - 1;
        }
    }

    private void InsertDummies(List<(int U, int V)> dag, float thickness)
    {
        var shared = new Dictionary<(int Source, int Layer), int>();
        foreach (var (u, v) in dag)
        {
            int previous = u;
            for (int layer = Layer[u] + 1; layer < Layer[v]; layer++)
            {
                if (!shared.TryGetValue((u, layer), out int dummy))
                {
                    dummy = Count;
                    Width.Add(0f);
                    Height.Add(thickness);
                    BoxX.Add(0f);
                    BoxY.Add(0f);
                    AddSlot(layer, u);
                    shared[(u, layer)] = dummy;
                }

                Link(previous, dummy);
                previous = dummy;
            }

            Link(previous, v);
        }

        int layers = Layer.Count == 0 ? 0 : Layer.Max() + 1;
        for (int l = 0; l < layers; l++)
            Layers.Add([]);
        for (int i = 0; i < Count; i++)
        {
            Position[i] = Layers[Layer[i]].Count;
            Layers[Layer[i]].Add(i);
        }
    }

    private void Link(int from, int to)
    {
        if (Out[from].Contains(to))
            return;
        Out[from].Add(to);
        In[to].Add(from);
    }
}
