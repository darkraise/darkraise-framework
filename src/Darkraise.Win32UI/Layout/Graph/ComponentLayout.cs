namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Lays each link-connected component out with <see cref="Inner"/> and packs the results onto
/// shelves. Isolated, unconstrained nodes flow in rows at the top in rank order. Components
/// whose constraints all stay inside them are free bands, packed largest first; components joined
/// by a constraint whose ends lie in different components are ordered by their lowest such rank,
/// and consecutive ones whose cross-constrained rank ranges overlap are merged into one band and
/// laid out together — stacking those would put a later-ranked node above an earlier one; a run
/// of one-node constrained components becomes one row. Bands go left to right on a shelf, each dropped just far enough that its constrained
/// nodes sit no higher than the previous band's (equal rows sort by X, and the band is to the
/// right), and a new shelf starts below everything above; cross-band constraints therefore hold
/// without repair. A final
/// float-space repair is a safety net that reports through <see cref="LayoutMetrics.Repaired"/>.
/// </summary>
public sealed class ComponentLayout : IGraphLayout
{
    private sealed record Band(Dictionary<string, GraphPoint> Placed, float Width, float Height, List<string> Roots);

    public required IGraphLayout Inner { get; init; }

    public ComponentLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (!float.IsFinite(Options.AspectRatio) || Options.AspectRatio <= 0f)
            throw new InvalidOperationException(
                $"ComponentLayoutOptions.AspectRatio must be a positive finite number, not {Options.AspectRatio}."
            );
        var anchors = graph.Anchors;
        var positions = new Dictionary<string, GraphPoint>(anchors.Count);
        if (anchors.Count == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        var index = new Dictionary<string, int>(anchors.Count);
        for (int i = 0; i < anchors.Count; i++)
            index[anchors[i].Id] = i;

        var adjacent = new List<int>[anchors.Count];
        for (int i = 0; i < anchors.Count; i++)
            adjacent[i] = [];
        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u == v)
                continue;
            adjacent[u].Add(v);
            adjacent[v].Add(u);
        }

        // Only a constraint whose ends lie in different components says anything about where two
        // bands go; one inside a component is the inner layout's to hold, and counting it here
        // glued every island of a script into one band.
        var components = Components(anchors.Count, adjacent);
        var componentOf = new int[anchors.Count];
        for (int c = 0; c < components.Count; c++)
            foreach (int i in components[c])
                componentOf[i] = c;
        var constrained = new HashSet<int>();
        foreach (var constraint in graph.OrderConstraints)
        {
            int u = index[constraint.BeforeId];
            int v = index[constraint.AfterId];
            if (componentOf[u] == componentOf[v])
                continue;
            constrained.Add(u);
            constrained.Add(v);
        }
        var flow = new List<int>();
        var sources = new List<List<int>>();
        foreach (var component in components)
        {
            bool isolated = component.Count == 1 && adjacent[component[0]].Count == 0 && !constrained.Contains(component[0]);
            if (isolated && Options.IsolatedNodes == IsolatedNodePlacement.FlowFirst)
                flow.Add(component[0]);
            else
                sources.Add(component);
        }

        // A run of one-node constrained components — a script's lone code roots — is one row,
        // not a column of one-node bands: X orders the row, so it is order-safe and far shorter.
        var runs = new List<(List<int> Members, bool Row)>();
        foreach (var members in MergeBands(sources, constrained))
        {
            bool singleton = members.Count == 1 && adjacent[members[0]].Count == 0 && constrained.Contains(members[0]);
            if (singleton && runs.Count > 0 && runs[^1].Row)
                runs[^1].Members.Add(members[0]);
            else
                runs.Add((new List<int>(members), singleton));
        }

        var bands = new List<Band>();
        var rigidGroups = new List<LayoutRigidGroup>();
        var edgeRouting = new Dictionary<string, LayoutEdgeRoutingMetadata>(StringComparer.Ordinal);
        var partition = Partition(graph, anchors, runs);
        foreach (var (members, row) in runs)
        {
            if (row)
            {
                bands.Add(RowBand(graph, members.Select(i => anchors[i].Id).ToList()));
                continue;
            }

            var result = Inner.Compute(partition[members]);
            if (!result.Applied)
                return result;
            Merge(result, rigidGroups, edgeRouting);

            float minX = float.PositiveInfinity,
                minY = float.PositiveInfinity,
                maxX = float.NegativeInfinity,
                maxY = float.NegativeInfinity;
            foreach (string id in members.Select(i => anchors[i].Id))
            {
                var footprint = graph.Footprint(id);
                var p = result.Positions[id];
                minX = MathF.Min(minX, p.X + footprint.X);
                minY = MathF.Min(minY, p.Y + footprint.Y);
                maxX = MathF.Max(maxX, p.X + footprint.Right);
                maxY = MathF.Max(maxY, p.Y + footprint.Bottom);
            }

            var placed = new Dictionary<string, GraphPoint>(members.Count);
            foreach (string id in members.Select(i => anchors[i].Id))
                placed[id] = new GraphPoint(result.Positions[id].X - minX, result.Positions[id].Y - minY);
            var roots = members.Where(constrained.Contains).Select(i => anchors[i].Id).ToList();
            bands.Add(new Band(placed, maxX - minX, maxY - minY, roots));
        }

        // Free bands lead, the largest island first, so a script's world lands top-left and the
        // small code-root bands gather on the last shelf in their compiled order.
        var free = bands
            .Select((band, i) => (Band: band, Index: i))
            .Where(t => t.Band.Roots.Count == 0)
            .OrderByDescending(t => t.Band.Width * t.Band.Height)
            .ThenBy(t => t.Index)
            .Select(t => t.Band)
            .ToList();
        bands = free.Concat(bands.Where(band => band.Roots.Count > 0)).ToList();
        float shelfWidth = PackShelves(bands, positions);
        if (flow.Count > 0)
        {
            float flowHeight = Flow(graph, flow.Select(i => anchors[i].Id).ToList(), shelfWidth, positions);
            float shift = flowHeight + Options.BandGapY;
            foreach (var band in bands)
            foreach (string id in band.Placed.Keys)
                positions[id] = new GraphPoint(positions[id].X, positions[id].Y + shift);
        }

        var rank = anchors.Select(a => a.Id).ToList();
        if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rank, 1f, out int repaired))
            return LayoutResult.Refused("The order constraints could not be satisfied after packing the components.");
        repaired += LayoutOrderRepair.SeparateAcross(graph, positions, MathF.Min(Options.FlowGapX, Options.FlowGapY));
        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired))
        {
            RigidGroups = rigidGroups,
            EdgeRouting = edgeRouting,
        };
    }

    private static List<List<int>> Components(int count, List<int>[] adjacent)
    {
        var componentOf = new int[count];
        Array.Fill(componentOf, -1);
        var components = new List<List<int>>();
        for (int seed = 0; seed < count; seed++)
        {
            if (componentOf[seed] >= 0)
                continue;
            var members = new List<int>();
            var queue = new Queue<int>();
            componentOf[seed] = components.Count;
            queue.Enqueue(seed);
            while (queue.Count > 0)
            {
                int node = queue.Dequeue();
                members.Add(node);
                foreach (int next in adjacent[node])
                {
                    if (componentOf[next] >= 0)
                        continue;
                    componentOf[next] = components.Count;
                    queue.Enqueue(next);
                }
            }

            members.Sort();
            components.Add(members);
        }

        return components;
    }

    /// <summary>Unconstrained components first, in order; then the constrained ones by lowest
    /// constrained rank, merged while their constrained-rank ranges overlap.</summary>
    internal static List<List<int>> MergeBands(List<List<int>> components, HashSet<int> constrained)
    {
        var bands = new List<List<int>>();
        foreach (var component in components)
            if (!component.Any(constrained.Contains))
                bands.Add(component);

        var rooted = components
            .Where(c => c.Any(constrained.Contains))
            .Select(c => (Ids: c, Min: c.Where(constrained.Contains).Min(), Max: c.Where(constrained.Contains).Max()))
            .OrderBy(c => c.Min)
            .ToList();

        List<int>? current = null;
        int currentMax = -1;
        foreach (var component in rooted)
        {
            if (current is not null && component.Min < currentMax)
            {
                current.AddRange(component.Ids);
                currentMax = Math.Max(currentMax, component.Max);
                continue;
            }

            current = new List<int>(component.Ids);
            currentMax = component.Max;
            bands.Add(current);
        }

        return bands;
    }

    /// <summary>
    /// Every non-row band's subgraph in one sweep over the nodes, edges and constraints: the band's
    /// anchors plus their attached descendants in the graph's own list order so rank is preserved,
    /// and the edges and constraints with both ends inside. An edge or constraint that spans two
    /// bands belongs to neither.
    /// </summary>
    private static Dictionary<List<int>, LayoutGraph> Partition(
        LayoutGraph graph,
        IReadOnlyList<LayoutNode> anchors,
        List<(List<int> Members, bool Row)> runs
    )
    {
        var bandOf = new Dictionary<string, int>(anchors.Count);
        var nodes = new List<List<LayoutNode>>(runs.Count);
        var edges = new List<List<LayoutEdge>>(runs.Count);
        var constraints = new List<List<LayoutOrderConstraint>>(runs.Count);
        for (int b = 0; b < runs.Count; b++)
        {
            nodes.Add([]);
            edges.Add([]);
            constraints.Add([]);
            if (runs[b].Row)
                continue;
            foreach (int i in runs[b].Members)
                bandOf[anchors[i].Id] = b;
        }

        foreach (var node in graph.Nodes)
            if (bandOf.TryGetValue(graph.AnchorOf(node.Id), out int b))
                nodes[b].Add(node);
        foreach (var edge in graph.Edges)
            if (
                bandOf.TryGetValue(graph.AnchorOf(edge.SourceId), out int b)
                && bandOf.TryGetValue(graph.AnchorOf(edge.TargetId), out int other)
                && b == other
            )
                edges[b].Add(edge);
        foreach (var constraint in graph.OrderConstraints)
            if (
                bandOf.TryGetValue(constraint.BeforeId, out int b)
                && bandOf.TryGetValue(constraint.AfterId, out int other)
                && b == other
            )
                constraints[b].Add(constraint);

        var partition = new Dictionary<List<int>, LayoutGraph>(ReferenceEqualityComparer.Instance);
        for (int b = 0; b < runs.Count; b++)
            if (!runs[b].Row)
                partition[runs[b].Members] = new LayoutGraph(nodes[b], edges[b], constraints[b]);
        return partition;
    }

    /// <summary>Carry an inner result's bodies and route classifications out whole. Body and
    /// island numbers are local to the inner run, so each band's are shifted past the last.</summary>
    private static void Merge(
        LayoutResult result,
        List<LayoutRigidGroup> rigidGroups,
        Dictionary<string, LayoutEdgeRoutingMetadata> edgeRouting
    )
    {
        int bodyBase = rigidGroups.Count == 0 ? 0 : rigidGroups.Max(group => group.BodyId) + 1;
        int islandBase = rigidGroups.Count == 0 ? 0 : rigidGroups.Max(group => group.IslandId) + 1;
        foreach (var group in result.RigidGroups)
            rigidGroups.Add(group with { BodyId = group.BodyId + bodyBase, IslandId = group.IslandId + islandBase });
        foreach (var (id, metadata) in result.EdgeRouting)
            edgeRouting[id] = metadata;
    }

    private float PackShelves(List<Band> bands, Dictionary<string, GraphPoint> positions)
    {
        double area = 0;
        float widest = 0f;
        foreach (var band in bands)
        {
            area += (double)(band.Width + Options.BandGapX) * (band.Height + Options.BandGapY);
            widest = MathF.Max(widest, band.Width);
        }

        float shelfWidth =
            Options.ShelfWidth > 0f
                ? MathF.Max(Options.ShelfWidth, widest)
                : MathF.Max(widest, (float)Math.Sqrt(area * Options.AspectRatio));

        float shelfX = 0f,
            shelfTop = 0f,
            shelfBottom = 0f;
        float? previousRootsBottom = null;
        foreach (var band in bands)
        {
            if (shelfX > 0f && shelfX + (band.Width / 2f) > shelfWidth)
            {
                shelfX = 0f;
                shelfTop = shelfBottom + Options.BandGapY;
                previousRootsBottom = null;
            }

            // No higher than the previous band's lowest constrained node: equal is fine, because
            // this band sits entirely to its right and the comparator falls through to X.
            float y = shelfTop;
            if (previousRootsBottom is float prior && band.Roots.Count > 0)
                y = MathF.Max(y, prior - band.Roots.Min(id => band.Placed[id].Y));

            foreach (var (id, p) in band.Placed)
                positions[id] = new GraphPoint(p.X + shelfX, p.Y + y);
            if (band.Roots.Count > 0)
                previousRootsBottom = band.Roots.Max(id => positions[id].Y);
            shelfBottom = MathF.Max(shelfBottom, y + band.Height);
            shelfX += band.Width + Options.BandGapX;
        }

        return shelfWidth;
    }

    /// <summary>Anchors side by side from (0, 0) with the flow gap; every one is a root. All of
    /// them share ONE anchor Y — sized for the tallest top clearance — because the (Y, then X)
    /// order comparator reads anchors, and a row whose anchors differ in Y is not order-safe.</summary>
    private Band RowBand(LayoutGraph graph, List<string> ids)
    {
        var placed = new Dictionary<string, GraphPoint>(ids.Count);
        float anchorY = ids.Count == 0 ? 0f : ids.Max(id => -graph.Footprint(id).Y);
        float x = 0f,
            height = 0f;
        foreach (string id in ids)
        {
            var footprint = graph.Footprint(id);
            placed[id] = new GraphPoint(x - footprint.X, anchorY);
            x += footprint.Width + Options.FlowGapX;
            height = MathF.Max(height, anchorY + footprint.Y + footprint.Height);
        }

        return new Band(placed, x - Options.FlowGapX, height, ids.ToList());
    }

    private float Flow(LayoutGraph graph, List<string> ids, float shelfWidth, Dictionary<string, GraphPoint> positions)
    {
        double area = 0;
        float widest = 0f;
        foreach (string id in ids)
        {
            var footprint = graph.Footprint(id);
            area += (double)(footprint.Width + Options.FlowGapX) * (footprint.Height + Options.FlowGapY);
            widest = MathF.Max(widest, footprint.Width);
        }

        float flowWidth = MathF.Max(widest, MathF.Max(shelfWidth, (float)Math.Sqrt(area * Options.AspectRatio)));
        float x = 0f,
            y = 0f,
            rowHeight = 0f;
        foreach (string id in ids)
        {
            var footprint = graph.Footprint(id);
            if (x > 0f && x + footprint.Width > flowWidth)
            {
                x = 0f;
                y += rowHeight + Options.FlowGapY;
                rowHeight = 0f;
            }

            positions[id] = new GraphPoint(x - footprint.X, y - footprint.Y);
            x += footprint.Width + Options.FlowGapX;
            rowHeight = MathF.Max(rowHeight, footprint.Height);
        }

        return y + rowHeight;
    }
}
