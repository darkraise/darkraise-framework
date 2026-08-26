namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The organic layout: spokes sit out the placement and go on a circle round their hub afterwards;
/// what is left — the core — has every loop condensed to one node and is drawn as a cascade
/// (root at the left, children in rows beside it) when it is shallow enough, or through a force
/// simulation that folds long chains when it is not; loops open as rings in the slot the core
/// gave them; a tightening pass pulls everything together through free space; the float order
/// repair runs last and reports through <see cref="LayoutMetrics.Repaired"/>. Run it inside a
/// <see cref="ComponentLayout"/> for a graph of many components. Deterministic: no randomness,
/// ids always in list order.
/// </summary>
public sealed class OrganicLayout : IGraphLayout
{
    private const int RepairRounds = 32;

    public OrganicLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var anchors = graph.Anchors;
        int n = anchors.Count;
        var positions = new Dictionary<string, GraphPoint>(n);
        if (n == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        var index = new Dictionary<string, int>(n);
        var w = new float[n];
        var h = new float[n];
        var boxX = new float[n];
        var boxY = new float[n];
        for (int i = 0; i < n; i++)
        {
            index[anchors[i].Id] = i;
            var footprint = graph.Footprint(anchors[i].Id);
            w[i] = footprint.Width;
            h[i] = footprint.Height;
            boxX[i] = footprint.X;
            boxY[i] = footprint.Y;
        }

        var outgoing = new List<int>[n];
        var incoming = new List<int>[n];
        for (int i = 0; i < n; i++)
        {
            outgoing[i] = [];
            incoming[i] = [];
        }

        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u == v)
                continue;
            if (!outgoing[u].Contains(v))
                outgoing[u].Add(v);
            if (!incoming[v].Contains(u))
                incoming[v].Add(u);
        }

        for (int i = 0; i < n; i++)
        {
            outgoing[i].Sort();
            incoming[i].Sort();
        }

        var constrained = new bool[n];
        var pairs = new List<(int U, int V)>(graph.OrderConstraints.Count);
        foreach (var c in graph.OrderConstraints)
        {
            int u = index[c.BeforeId];
            int v = index[c.AfterId];
            constrained[u] = constrained[v] = true;
            pairs.Add((u, v));
        }

        var rank = Enumerable.Range(0, n).ToArray();
        float columnGap = Options.LayerSpacing;
        float rowGap = Options.NodeSpacing;
        float spring = (w.Sum() / n) + columnGap;
        float repulsion = OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring;
        (float W, float H) SizeOf(int i) => (w[i], h[i]);



        // Without a consumer's rule, a hub whose spokes all lead the same way is a star and fans
        // all round; a hub with spokes on both sides of the flow — the middle of a chain — has
        // them cascade, or a chain of three would stand on end.
        var hubOf = OrganicSubstructures.Spokes(n, outgoing, incoming);
        var spanOf = new FanSpan[n];
        for (int hub = 0; hub < n; hub++)
        {
            if (Options.FanOf is { } fanOf)
            {
                spanOf[hub] = fanOf(anchors[hub].Id);
                continue;
            }

            bool leads = false, follows = false;
            for (int i = 0; i < n; i++)
            {
                if (hubOf[i] != hub)
                    continue;
                if (outgoing[hub].Contains(i))
                    leads = true;
                else
                    follows = true;
            }

            spanOf[hub] = leads && follows ? FanSpan.East : FanSpan.Full;
        }

        FanSpan Span(int i) => spanOf[i];

        // Only a hub that fans all round takes spokes; an east hub's leaves cascade like the rest.
        for (int i = 0; i < n; i++)
            if (hubOf[i] >= 0 && Span(hubOf[i]) == FanSpan.East)
                hubOf[i] = -1;
        var inCore = new bool[n];
        var core = new List<int>();
        for (int i = 0; i < n; i++)
        {
            inCore[i] = hubOf[i] < 0;
            if (inCore[i])
                core.Add(i);
        }

        var fans = OrganicSubstructures.Fans(n, hubOf, inCore, outgoing, incoming, constrained, SizeOf, Span, columnGap, rowGap, spring);
        (float W, float H) Footprint(int i) => fans[i] is { } fan ? (2f * fan.Extent, 2f * fan.Extent) : SizeOf(i);

        var loops = OrganicSubstructures.StronglyConnected(core, outgoing).Where(l => l.Count > 1).ToList();
        var condensed = OrganicSubstructures.Condense(core, loops, outgoing);
        var condensedIds = Enumerable.Range(0, condensed.Count).ToList();
        var depthC = OrganicSubstructures.Depths(condensedIds, condensed.Outgoing, condensed.Rank);

        Dictionary<int, (float X, float Y)> placed;
        if (depthC.Values.Max() <= Options.FoldDepth)
        {
            (float W, float H) FootprintC(int node) =>
                condensed.Members[node].Count == 1
                    ? Footprint(condensed.Members[node][0])
                    : OrganicSimulation.RingBox(OrganicSubstructures.RingOrder(condensed.Members[node], outgoing), Footprint, columnGap, rowGap, spring);
            var pinnedC = condensedIds.Where(node => condensed.Members[node].Any(m => constrained[m])).ToHashSet();
            float channels = Options.EdgeStyle == LayoutEdgeStyle.Orthogonal ? Options.EdgeSpacing : 0f;
            var placedC = OrganicCascade.Place(condensedIds, condensed.Outgoing, condensed.Incoming, condensed.Rank, depthC, FootprintC, columnGap, rowGap, channels, pinnedC, Options.FoldColumns, Options.MinimumGap);
            placed = new Dictionary<int, (float X, float Y)>(core.Count);
            foreach (int node in condensedIds)
            {
                var members = condensed.Members[node];
                if (members.Count == 1)
                {
                    placed[members[0]] = placedC[node];
                    continue;
                }

                var order = OrganicSubstructures.RingOrder(members, outgoing);
                var (bw, bh) = FootprintC(node);
                OrganicSimulation.LayRing(placed, order, placedC[node].X + (bw / 2f), placedC[node].Y + (bh / 2f), OrganicSimulation.RingRadius(order, Footprint, columnGap, spring), Footprint);
            }
        }
        else
        {
            var depth = OrganicSubstructures.Depths(core, outgoing, rank);
            float rowStep = core.Max(i => Footprint(i).H) + (rowGap * 2f);
            placed = OrganicSimulation.Simulate(core, outgoing, rank, spring, repulsion, depth, rowStep, Options.FoldColumns);
            OrganicSimulation.Separate(placed, rank, Footprint, columnGap, rowGap);
            OrganicSimulation.Compact(placed, rank, Footprint, columnGap, rowGap);

            // Rings go on after the shrink-wrap: it packs whatever it is given, and a circle packed is a blob.
            foreach (var loop in loops)
            {
                var order = OrganicSubstructures.RingOrder(loop, outgoing);
                float cx = order.Average(i => placed[i].X + (Footprint(i).W / 2f));
                float cy = order.Average(i => placed[i].Y + (Footprint(i).H / 2f));
                OrganicSimulation.LayRing(placed, order, cx, cy, OrganicSimulation.RingRadius(order, Footprint, columnGap, spring), Footprint);
            }
        }

        // A hub was placed as its fan's box; the card sits at the box's centre.
        for (int hub = 0; hub < n; hub++)
        {
            if (fans[hub] is null || !placed.ContainsKey(hub))
                continue;
            var (fw, fh) = Footprint(hub);
            var (hw, hh) = SizeOf(hub);
            placed[hub] = (placed[hub].X + ((fw - hw) / 2f), placed[hub].Y + ((fh - hh) / 2f));
        }

        OrganicSimulation.PlaceSpokes(placed, hubOf, fans, outgoing, incoming, constrained, rank, SizeOf, Span);
        OrganicSimulation.Separate(placed, rank, SizeOf, columnGap, rowGap);
        var clusters = new List<List<int>>(loops);
        for (int hub = 0; hub < n; hub++)
        {
            if (fans[hub] is null)
                continue;
            var group = Enumerable.Range(0, n).Where(i => hubOf[i] == hub).ToList();
            group.Add(hub);
            clusters.Add(group);
        }

        // The fans were reserved as squares; take the slack out between the units before the
        // tightening pass, which only nudges.
        OrganicGather.Run(placed, SizeOf, outgoing, pairs, rank, columnGap, rowGap, clusters);
        float minX = placed.Values.Min(p => p.X);
        float minY = placed.Values.Min(p => p.Y);
        foreach (int i in Enumerable.Range(0, n))
            placed[i] = (placed[i].X - minX, placed[i].Y - minY);

        OrganicTighten.Run(placed, SizeOf, outgoing, pairs, rank, columnGap, rowGap, clusters, Options.TightenRounds);

        for (int i = 0; i < n; i++)
            positions[anchors[i].Id] = new GraphPoint(placed[i].X - boxX[i], placed[i].Y - boxY[i]);

        if (Options.EdgeStyle != LayoutEdgeStyle.Orthogonal)
            StraightOcclusionPass.Run(graph, positions, true, Options.NodeSpacing, Options.EdgeStyle == LayoutEdgeStyle.Curved ? Options.NodeSpacing : 0f, StraightOcclusionPass.DefaultPasses);

        // The repair drops a violator onto the row below its predecessor, where it may land on a
        // card; the separation then pushes the later-ranked card of every overlapping pair down —
        // always down, by a reference ordered by rank, so pushes never ping-pong and every order
        // holds — and the repair runs again in case a push carried a card above a predecessor.
        var rankIds = anchors.Select(a => a.Id).ToList();
        float RowStep(string id) => h[index[id]] + rowGap;
        var downward = Enumerable.Range(0, n).ToDictionary(i => i, i => (0f, (float)rank[i]));
        int repaired = 0;
        for (int round = 0; ; round++)
        {
            if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rankIds, 1f, out int moved, RowStep))
                return LayoutResult.Refused("The order constraints could not be satisfied by the organic layout.");
            repaired += moved;
                if (moved == 0 || round == RepairRounds)
                break;
            for (int i = 0; i < n; i++)
                placed[i] = (positions[anchors[i].Id].X + boxX[i], positions[anchors[i].Id].Y + boxY[i]);
            OrganicSimulation.Separate(placed, rank, SizeOf, columnGap, rowGap, alongX: (_, _) => false, reference: downward);
            for (int i = 0; i < n; i++)
                positions[anchors[i].Id] = new GraphPoint(placed[i].X - boxX[i], placed[i].Y - boxY[i]);
            }

        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired, true, Options.EdgeStyle));
    }
}
