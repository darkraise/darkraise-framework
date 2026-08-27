namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The organic layout of one island. Spokes sit out the placement and go on a circle round their
/// hub afterwards; every loop is condensed to one node; what is left is cut into rigid bodies —
/// each source's private descendants as one tree body drawn by the cascade, every card that two
/// sources reach standing alone — and a single body is the whole drawing while several use the
/// planar quotient seed and projected body compactor. Inside a body, loops open as
/// rings in the slot the cascade gave them, spokes go on their hubs' fans and the slack between
/// the fans is gathered before the body is measured; the float order repair runs last and reports through
/// <see cref="LayoutMetrics.Repaired"/>. Run it
/// inside a <see cref="ComponentLayout"/> for a graph of many islands. Deterministic: no
/// randomness, ids always in list order.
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

        var hintById = new Dictionary<string, OrganicLayoutHint>(n, StringComparer.Ordinal);
        for (int i = 0; i < n; i++)
        {
            string id = anchors[i].Id;
            hintById[id] = Options.FanOf?.Invoke(id) == FanSpan.East
                ? OrganicLayoutHint.FanEast
                : Options.FanOf is null ? OrganicLayoutHint.Auto : OrganicLayoutHint.FanFull;
        }

        var decomposition = OrganicDecomposer.Decompose(graph, id => hintById[id]);
        if (graph.Edges.Count == 0 && graph.OrderConstraints.Count == 0)
        {
            float y = 0f;
            foreach (var anchor in anchors)
            {
                positions[anchor.Id] = new GraphPoint(0f, y);
                y += graph.Footprint(anchor.Id).Height + Options.NodeSpacing;
            }

            return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, 0, true, Options.EdgeStyle))
            {
                RigidGroups = CreateRigidGroups(decomposition, graph),
            };
        }

        var placement = decomposition.Placement!;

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

        var outgoing = placement.Outgoing;
        var incoming = placement.Incoming;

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
        (float W, float H) SizeOf(int i) => (w[i], h[i]);

        // Classification, fan ownership, condensation and body ownership all come from the
        // decomposition. The remaining code is the unchanged coordinate placer projection.
        var hubOf = placement.HubOf;
        var spanOf = placement.SpanOf;
        FanSpan Span(int i) => spanOf[i];

        var inCore = new bool[n];
        for (int i = 0; i < n; i++)
            inCore[i] = hubOf[i] < 0;

        var fans = OrganicSubstructures.Fans(n, hubOf, inCore, outgoing, incoming, constrained, SizeOf, Span, columnGap, rowGap, spring);
        (float W, float H) Footprint(int i) => fans[i] is { } fan ? (2f * fan.Extent, 2f * fan.Extent) : SizeOf(i);

        var condensed = placement.Condensed;
        (float W, float H) FootprintC(int node) =>
            condensed.Members[node].Count == 1
                ? Footprint(condensed.Members[node][0])
                : OrganicSimulation.RingBox(OrganicSubstructures.RingOrder(condensed.Members[node], outgoing), Footprint, columnGap, rowGap, spring);
        var pinnedC = Enumerable.Range(0, condensed.Count)
            .Where(node => condensed.Members[node].Any(member => constrained[member]))
            .ToHashSet();
        float channels = Options.EdgeStyle == LayoutEdgeStyle.Orthogonal ? Options.EdgeSpacing : 0f;

        // Simulation preserves the legacy cascade flow grouping, but every member is a public
        // decomposition body id; there is no second body partition in the projection.
        var flowGroups = placement.FlowGroups;
        var flowMembers = new List<List<int>>(flowGroups.Count);
        for (int flow = 0; flow < flowGroups.Count; flow++)
        {
            var members = flowGroups[flow].BodyIds
                .SelectMany(body => placement.PlacementAnchorsByBody[body])
                .ToList();
            flowMembers.Add(members);
        }

        // Each legacy flow group is laid on its own: the cascade over its condensed nodes, its
        // rings opened, its hubs' spokes placed, and the slack between its fans gathered. These
        // coordinates are auxiliary placement metadata: public ownership remains decomposition.
        var relative = new Dictionary<int, (float X, float Y)>(n);
        for (int flow = 0; flow < flowMembers.Count; flow++)
        {
            var members = flowMembers[flow];
            var depthB = OrganicSubstructures.Depths(members, condensed.Outgoing, condensed.Rank);
            var placedB = OrganicCascade.Place(members, condensed.Outgoing, condensed.Incoming, condensed.Rank, depthB, FootprintC, columnGap, rowGap, channels, pinnedC, Options.FoldColumns, Options.MinimumGap);
            var local = new Dictionary<int, (float X, float Y)>();
            var units = new List<List<int>>();
            foreach (int node in members)
            {
                var cards = condensed.Members[node];
                if (cards.Count == 1)
                {
                    local[cards[0]] = placedB[node];
                    continue;
                }

                var order = OrganicSubstructures.RingOrder(cards, outgoing);
                var (bw, bh) = FootprintC(node);
                OrganicSimulation.LayRing(local, order, placedB[node].X + (bw / 2f), placedB[node].Y + (bh / 2f), OrganicSimulation.RingRadius(order, Footprint, columnGap, spring), Footprint);
                units.Add(new List<int>(cards));
            }

            // A hub was placed as its fan's box; the card sits at the box's centre, and only this
            // flow's hubs take their precomputed spokes here.
            foreach (int hub in local.Keys.ToList())
            {
                if (fans[hub] is null)
                    continue;
                var (fw, fh) = Footprint(hub);
                var (hw, hh) = SizeOf(hub);
                local[hub] = (local[hub].X + ((fw - hw) / 2f), local[hub].Y + ((fh - hh) / 2f));
                var group = new List<int> { hub };
                group.AddRange(placement.SpokesOf[hub]);
                units.Add(group);
            }

            OrganicSimulation.PlaceSpokes(local, hubOf, placement.SpokesOf, placement.SpokeHubs, fans, outgoing, incoming, constrained, rank, SizeOf, Span);
            OrganicSimulation.Separate(local, rank, SizeOf, columnGap, rowGap);

            // The gather closes the slack the fans' square boxes left; the cascade's own cards are
            // one rigid unit through it, or it would pull them off their rows.
            var inUnit = units.SelectMany(unit => unit).ToHashSet();
            var cascadeCards = local.Keys.Where(card => !inUnit.Contains(card)).OrderBy(card => card).ToList();
            if (cascadeCards.Count > 0)
                units.Add(cascadeCards);
            OrganicGather.Run(local, SizeOf, outgoing, pairs, rank, columnGap, rowGap, units);

            float minX = local.Min(p => p.Value.X);
            float minY = local.Min(p => p.Value.Y);
            foreach (var (card, at) in local)
                relative[card] = (at.X - minX, at.Y - minY);
        }

        // The dedicated helpers above determine each public body's rigid internal geometry. Body
        // bounds are unions of those relative presentation footprints (including attachments),
        // never raw card sizes. The body origin is the bounds centre, matching quotient vertices.
        var bodyCards = Enumerable.Range(0, decomposition.Bodies.Count)
            .Select(_ => new List<int>()).ToArray();
        for (int card = 0; card < n; card++)
            bodyCards[decomposition.BodyOfNode[graph.IndexOf(anchors[card].Id)]].Add(card);

        var bodyBoxes = new GraphRect[decomposition.Bodies.Count];
        var bodyRelative = new Dictionary<int, (float X, float Y)>(n);
        for (int body = 0; body < decomposition.Bodies.Count; body++)
        {
            var cards = bodyCards[body];
            float left = cards.Min(card => relative[card].X);
            float top = cards.Min(card => relative[card].Y);
            float right = cards.Max(card => relative[card].X + SizeOf(card).W);
            float bottom = cards.Max(card => relative[card].Y + SizeOf(card).H);
            float width = right - left;
            float height = bottom - top;
            bodyBoxes[body] = new GraphRect(-width / 2f, -height / 2f, width, height);
            foreach (int card in cards)
                bodyRelative[card] = (
                    relative[card].X - left - (width / 2f),
                    relative[card].Y - top - (height / 2f));
        }

        var bodyAt = new Dictionary<int, GraphPoint>(decomposition.Bodies.Count);
        float islandCursor = 0f;
        foreach (var island in decomposition.Islands)
        {
            var bodies = island.Bodies.ToArray();
            var localOfBody = bodies
                .Select((body, local) => (body, local))
                .ToDictionary(value => value.body, value => value.local);
            IReadOnlyDictionary<int, GraphPoint> localAt;
            if (bodies.Length == 1)
            {
                // Dedicated card geometry is already complete; no topology or compaction work.
                localAt = new Dictionary<int, GraphPoint> { [0] = default };
            }
            else
            {
                var topology = island.BodyEdges
                    .Select(edgeId => decomposition.BodyEdges[edgeId])
                    .Select(edge => new PlanarEdge(
                        edge.Id,
                        localOfBody[edge.SourceBody],
                        localOfBody[edge.TargetBody],
                        edge.PreferredFlow ? 0 : 2,
                        edge.Id))
                    .ToArray();
                var embedding = PlanarEmbedding.Compute(bodies.Length, topology);
                var seed = PlanarGridSeed.Place(
                    bodies.Length,
                    embedding.AcceptedEdges,
                    embedding.Rotation,
                    bodies.Select(body => decomposition.Bodies[body].Rank).ToArray());
                var acceptedIds = embedding.AcceptedEdges.Select(edge => edge.Id).ToHashSet();
                var acceptedEdges = island.BodyEdges
                    .Select(edgeId => decomposition.BodyEdges[edgeId])
                    .Where(edge => acceptedIds.Contains(edge.Id))
                    .Select(edge => edge with
                    {
                        SourceBody = localOfBody[edge.SourceBody],
                        TargetBody = localOfBody[edge.TargetBody],
                    })
                    .ToArray();
                try
                {
                    localAt = OrganicBodyCompactor.Compact(new OrganicBodyPlacementInput(
                        bodies.Select(body => bodyBoxes[body]).ToArray(),
                        acceptedEdges,
                        seed.Positions,
                        seed.ProtectedFaces,
                        rowGap,
                        Math.Min(160, 24 + (4 * bodies.Length))));
                }
                catch (InvalidOperationException error)
                {
                    return LayoutResult.Refused($"The organic body embedding could not satisfy exact clearance: {error.Message}");
                }
            }

            float minX = bodies.Select((body, local) => localAt[local].X + bodyBoxes[body].X).Min();
            float minY = bodies.Select((body, local) => localAt[local].Y + bodyBoxes[body].Y).Min();
            float maxX = bodies.Select((body, local) => localAt[local].X + bodyBoxes[body].Right).Max();
            for (int local = 0; local < bodies.Length; local++)
            {
                var at = localAt[local];
                bodyAt[bodies[local]] = new GraphPoint(
                    at.X + islandCursor - minX,
                    at.Y - minY);
            }
            islandCursor += maxX - minX + (2f * columnGap);
        }

        var placed = new Dictionary<int, (float X, float Y)>(n);
        for (int body = 0; body < decomposition.Bodies.Count; body++)
        {
            var at = bodyAt[body];
            foreach (int card in bodyCards[body])
                placed[card] = (at.X + bodyRelative[card].X, at.Y + bodyRelative[card].Y);
        }

        float minXAll = placed.Values.Min(p => p.X);
        float minYAll = placed.Values.Min(p => p.Y);
        foreach (int i in Enumerable.Range(0, n))
            placed[i] = (placed[i].X - minXAll, placed[i].Y - minYAll);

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

        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired, true, Options.EdgeStyle))
        {
            RigidGroups = CreateRigidGroups(decomposition, graph),
        };
    }

    private static IReadOnlyList<LayoutRigidGroup> CreateRigidGroups(OrganicDecomposition decomposition, LayoutGraph graph)
    {
        var islandOfBody = decomposition.Islands
            .SelectMany(island => island.Bodies.Select(body => (Body: body, Island: island.Id)))
            .ToDictionary(value => value.Body, value => value.Island);
        return decomposition.Bodies
            .Select(body => new LayoutRigidGroup(
                body.Id,
                islandOfBody[body.Id],
                body.NodeIndices.Select(index => graph.Nodes[index].Id).ToArray()))
            .ToArray();
    }
}
