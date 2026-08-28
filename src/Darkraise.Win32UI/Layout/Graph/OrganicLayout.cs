namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The organic layout of one island. Spokes sit out the placement and go on a circle round their
/// hub afterwards; every loop is condensed to one node; what is left is cut into rigid bodies —
/// each source's private descendants as one tree body drawn by the cascade, every card that two
/// sources reach standing alone — and a single body is the whole drawing while several use the
/// planar quotient seed and projected body compactor. Inside a body, loops open as
/// rings in the slot the cascade gave them, spokes go on their hubs' fans and the slack between
/// the fans is gathered before the body is measured; incompatible internal order constraints are
/// resolved before rigid geometry is frozen, while later corrections translate whole bodies and report
/// through <see cref="LayoutMetrics.Repaired"/>. Link-connected islands are packed here as rigid
/// rectangles; generic <see cref="ComponentLayout"/> packing remains unchanged for Hierarchical
/// and Tree callers. Deterministic: no randomness; explicit placement ranks preserve a consumer's
/// physical order while generic graphs use canonical topology and ordinal ids.
/// </summary>
public sealed class OrganicLayout : IGraphLayout
{
    public OrganicLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        try
        {
            LayoutResult result = ComputeCore(Canonicalize(graph));
            return result.Applied
                ? result with { RigidGroups = ConsumerRigidGroupOrder(graph, result.RigidGroups) }
                : result;
        }
        catch (OrganicPlacementException error)
        {
            return LayoutResult.Refused(error);
        }
        catch (OrganicLayoutDerivedGeometryException)
        {
            return RefusedDerivedOrganicGeometry();
        }
    }

    private LayoutResult ComputeCore(LayoutGraph graph)
    {
        var anchors = graph.Anchors;
        int n = anchors.Count;
        var positions = new Dictionary<string, GraphPoint>(n);
        if (n == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        var hintById = new Dictionary<string, OrganicLayoutHint>(n, StringComparer.Ordinal);
        bool referenceGeometry = Options.HintOf is not null || Options.PackingHintOf is not null;
        for (int i = 0; i < n; i++)
        {
            string id = anchors[i].Id;
            hintById[id] = Options.HintOf?.Invoke(id)
                ?? (Options.FanOf?.Invoke(id) == FanSpan.East
                    ? OrganicLayoutHint.FanEast
                    : Options.FanOf is null ? OrganicLayoutHint.Auto : OrganicLayoutHint.FanFull);
        }

        var decomposition = OrganicDecomposer.Decompose(graph, id => hintById[id]);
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
            if (!IsFiniteFootprint(footprint))
            {
                int body = decomposition.BodyOfNode[graph.IndexOf(anchors[i].Id)];
                return RefusedDerivedBodyGeometry(body);
            }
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
        float columnGap = Finite(Options.LayerSpacing);
        float rowGap = Finite(Options.NodeSpacing);
        double averageWidth = w.Aggregate(0d, (sum, value) => sum + value) / n;
        float spring = Finite((float)(averageWidth + columnGap));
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
        (float W, float H) Footprint(int i) => FiniteSize(
            fans[i] is { } fan ? (2f * fan.Extent, 2f * fan.Extent) : SizeOf(i));

        var condensed = placement.Condensed;
        (float W, float H) FootprintC(int node) => FiniteSize(
            condensed.Members[node].Count == 1
                ? Footprint(condensed.Members[node][0])
                : OrganicSimulation.RingBox(
                    OrganicSubstructures.RingOrder(condensed.Members[node], outgoing),
                    Footprint, columnGap, rowGap, spring));
        var pinnedC = Enumerable.Range(0, condensed.Count)
            .Where(node => condensed.Members[node].Any(member => constrained[member]))
            .ToHashSet();
        float channels = Finite(referenceGeometry || Options.EdgeStyle == LayoutEdgeStyle.Orthogonal
            ? Options.EdgeSpacing
            : 0f);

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

        // A fan's linked quotient neighbours can belong to another placement flow, so its local
        // anchor adjacency cannot see them. Reserve their directed body sectors explicitly.
        var quotientBlocked = placement.SpokeHubs
            .ToDictionary(hub => hub, _ => new List<float>());
        if (referenceGeometry)
        {
            var hubByBody = placement.SpokeHubs
                .GroupBy(hub => decomposition.BodyOfNode[graph.IndexOf(anchors[hub].Id)])
                .ToDictionary(group => group.Key, group => group.OrderBy(hub => hub).ToArray());
            foreach (var island in decomposition.Islands.Where(island => island.Bodies.Count > 1))
            {
                var bodies = island.Bodies.ToArray();
                var localOfBody = bodies.Select((body, local) => (body, local))
                    .ToDictionary(value => value.body, value => value.local);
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
                foreach (int body in bodies.Where(hubByBody.ContainsKey))
                {
                    int local = localOfBody[body];
                    foreach (var edge in island.BodyEdges
                        .Select(edgeId => decomposition.BodyEdges[edgeId])
                        .Where(edge => edge.SourceBody == body || edge.TargetBody == body))
                    {
                        int neighbour = edge.SourceBody == body ? edge.TargetBody : edge.SourceBody;
                        var from = seed.Positions[local];
                        var to = seed.Positions[localOfBody[neighbour]];
                        float angle = MathF.Atan2(to.Y - from.Y, to.X - from.X);
                        foreach (int hub in hubByBody[body])
                            quotientBlocked[hub].Add(angle);
                    }
                }
            }
        }
        var quotientBlockedAngles = quotientBlocked
            .Where(pair => pair.Value.Count > 0)
            .ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<float>)pair.Value.Distinct().OrderBy(angle => angle).ToArray());

        // Each legacy flow group is laid on its own: the cascade over its condensed nodes, its
        // rings opened, its hubs' spokes placed, and the slack between its fans gathered. These
        // coordinates are auxiliary placement metadata: public ownership remains decomposition.
        var relative = new Dictionary<int, (float X, float Y)>(n);
        for (int flow = 0; flow < flowMembers.Count; flow++)
        {
            var members = flowMembers[flow];
            var depthB = OrganicSubstructures.Depths(members, condensed.Outgoing, condensed.Rank);
            var placedB = OrganicCascade.Place(members, condensed.Outgoing, condensed.Incoming, condensed.Rank, depthB, FootprintC, columnGap, rowGap, channels, pinnedC, Options.FoldColumns, Options.MinimumGap);
            EnsureFinite(placedB.Values);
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
            EnsureFinite(local.Values);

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
            EnsureFinite(local.Values);

            OrganicSimulation.PlaceSpokes(local, hubOf, placement.SpokesOf, placement.SpokeHubs, fans, outgoing, incoming, constrained, rank, SizeOf, Span, quotientBlockedAngles);
            EnsureFinite(local.Values);
            if (!referenceGeometry)
            {
                OrganicSimulation.Separate(local, rank, SizeOf, columnGap, rowGap);
                EnsureFinite(local.Values);
            }

            // The gather closes the slack the fans' square boxes left; the cascade's own cards are
            // one rigid unit through it, or it would pull them off their rows.
            var inUnit = units.SelectMany(unit => unit).ToHashSet();
            var cascadeCards = local.Keys.Where(card => !inUnit.Contains(card)).OrderBy(card => card).ToList();
            if (cascadeCards.Count > 0)
                units.Add(cascadeCards);
            OrganicGather.Run(local, SizeOf, outgoing, pairs, rank, columnGap, rowGap, units);
            EnsureFinite(local.Values);

            float minX = local.Min(p => p.Value.X);
            float minY = local.Min(p => p.Value.Y);
            foreach (var (card, at) in local)
                relative[card] = FinitePosition((at.X - minX, at.Y - minY));
        }

        // The dedicated helpers above determine each public body's rigid internal geometry. Body
        // bounds are unions of those relative presentation footprints (including attachments),
        // never raw card sizes. The body origin is the bounds centre, matching quotient vertices.
        var bodyCards = Enumerable.Range(0, decomposition.Bodies.Count)
            .Select(_ => new List<int>()).ToArray();
        for (int card = 0; card < n; card++)
            bodyCards[decomposition.BodyOfNode[graph.IndexOf(anchors[card].Id)]].Add(card);
        bool usePhysicalFirst = decomposition.Islands.Any(island => island.Bodies.Count > 1)
            && decomposition.Bodies.All(body => body.Kind is OrganicBodyKind.Lone or OrganicBodyKind.Residual)
            && graph.Nodes.Count == anchors.Count
            && anchors.All(anchor => anchor.Size.Width > 0f && anchor.Size.Height > 0f);

        // Straight-line card occlusion is an internal-geometry concern. Run it on each public
        // body before its rigid rectangle is measured; no card may move after this point.
        if (!referenceGeometry && Options.EdgeStyle != LayoutEdgeStyle.Orthogonal)
        {
            foreach (var cards in bodyCards)
            {
                var ids = cards.Select(card => anchors[card].Id).ToHashSet(StringComparer.Ordinal);
                if (ids.Count < 2)
                    continue;
                var internalNodes = graph.Nodes.Where(node => ids.Contains(graph.AnchorOf(node.Id))).ToArray();
                var internalEdges = graph.Edges.Where(edge =>
                    ids.Contains(graph.AnchorOf(edge.SourceId)) && ids.Contains(graph.AnchorOf(edge.TargetId))).ToArray();
                var internalConstraints = graph.OrderConstraints.Where(constraint =>
                    ids.Contains(constraint.BeforeId) && ids.Contains(constraint.AfterId)).ToArray();
                var internalGraph = new LayoutGraph(internalNodes, internalEdges, internalConstraints);
                var internalPositions = cards.ToDictionary(
                    card => anchors[card].Id,
                    card => FinitePoint(new GraphPoint(
                        relative[card].X - boxX[card], relative[card].Y - boxY[card])));
                StraightOcclusionPass.Run(
                    internalGraph,
                    internalPositions,
                    true,
                    Options.NodeSpacing,
                    Options.EdgeStyle == LayoutEdgeStyle.Curved ? Options.NodeSpacing : 0f,
                    StraightOcclusionPass.DefaultPasses);
                foreach (int card in cards)
                {
                    var at = FinitePoint(internalPositions[anchors[card].Id]);
                    relative[card] = FinitePosition((at.X + boxX[card], at.Y + boxY[card]));
                }
            }
        }

        // Some acyclic card constraints collapse to a positive cycle between rigid public bodies
        // (for example p/body-A < q/body-B < ... < d/body-A). Resolve that incompatibility now,
        // while card geometry is still mutable, so the resulting offsets become part of the final
        // rigid body. Feasible body-only constraints are left untouched for rigid translation.
        var internallyRepaired = new HashSet<int>();
        if (!usePhysicalFirst && graph.OrderConstraints.Count > 0)
        {
            var provisional = Enumerable.Range(0, n).ToDictionary(
                card => anchors[card].Id,
                card => FinitePoint(new GraphPoint(
                    relative[card].X - boxX[card], relative[card].Y - boxY[card])));
            var potential = new float[decomposition.Bodies.Count];
            bool positiveBodyCycle = false;
            for (int pass = 0; pass < decomposition.Bodies.Count; pass++)
            {
                bool changed = false;
                foreach (var constraint in graph.OrderConstraints)
                {
                    int beforeCard = index[constraint.BeforeId];
                    int afterCard = index[constraint.AfterId];
                    int beforeBody = decomposition.BodyOfNode[graph.IndexOf(constraint.BeforeId)];
                    int afterBody = decomposition.BodyOfNode[graph.IndexOf(constraint.AfterId)];
                    var before = provisional[constraint.BeforeId];
                    var after = provisional[constraint.AfterId];
                    float separation = 1f / 16f;
                    if (beforeBody == afterBody)
                    {
                        var beforeBox = new GraphRect(
                            before.X + boxX[beforeCard],
                            before.Y + boxY[beforeCard],
                            w[beforeCard],
                            h[beforeCard]);
                        var afterBox = new GraphRect(
                            after.X + boxX[afterCard],
                            after.Y + boxY[afterCard],
                            w[afterCard],
                            h[afterCard]);
                        bool orderHolds = graph.SortsBefore(
                            constraint.BeforeId, before, constraint.AfterId, after);
                        bool footprintsOverlap = beforeBox.X < afterBox.Right
                            && beforeBox.Right > afterBox.X
                            && beforeBox.Y < afterBox.Bottom
                            && beforeBox.Bottom > afterBox.Y;
                        if (orderHolds && !footprintsOverlap)
                            continue;
                        if (footprintsOverlap)
                            separation = MathF.Max(
                                separation,
                                boxY[beforeCard] + h[beforeCard] + rowGap - boxY[afterCard]);
                    }
                    else if (graph.SortsBefore(
                        constraint.BeforeId, before, constraint.AfterId, after))
                    {
                        continue;
                    }
                    float required = potential[beforeBody]
                        + before.Y - after.Y
                        + separation;
                    required = Finite(required);
                    if (potential[afterBody] >= required)
                        continue;
                    potential[afterBody] = required;
                    changed = true;
                    if (pass == decomposition.Bodies.Count - 1)
                        positiveBodyCycle = true;
                }
                if (!changed)
                    break;
            }

            if (positiveBodyCycle)
            {
                for (int pass = 0; pass < n; pass++)
                {
                    bool changed = false;
                    foreach (var constraint in graph.OrderConstraints)
                    {
                        int beforeCard = index[constraint.BeforeId];
                        int afterCard = index[constraint.AfterId];
                        int beforeBody = decomposition.BodyOfNode[graph.IndexOf(constraint.BeforeId)];
                        int afterBody = decomposition.BodyOfNode[graph.IndexOf(constraint.AfterId)];
                        var before = provisional[constraint.BeforeId];
                        var after = provisional[constraint.AfterId];
                        var beforeBox = new GraphRect(
                            before.X + boxX[beforeCard],
                            before.Y + boxY[beforeCard],
                            w[beforeCard],
                            h[beforeCard]);
                        var afterBox = new GraphRect(
                            after.X + boxX[afterCard],
                            after.Y + boxY[afterCard],
                            w[afterCard],
                            h[afterCard]);
                        bool sameBody = beforeBody == afterBody;
                        bool orderHolds = graph.SortsBefore(
                            constraint.BeforeId, before, constraint.AfterId, after);
                        bool footprintsOverlap = sameBody
                            && beforeBox.X < afterBox.Right
                            && beforeBox.Right > afterBox.X
                            && beforeBox.Y < afterBox.Bottom
                            && beforeBox.Bottom > afterBox.Y;
                        if (orderHolds && !footprintsOverlap)
                            continue;
                        float requiredY = footprintsOverlap
                            ? before.Y + boxY[beforeCard] + h[beforeCard] + rowGap - boxY[afterCard]
                            : before.Y + (1f / 16f);
                        requiredY = MathF.Max(requiredY, before.Y + (1f / 16f));
                        if (sameBody)
                            requiredY = ClearSameBodyFootprints(afterCard, afterBody, requiredY);
                        requiredY = Finite(requiredY);
                        if (after.Y >= requiredY)
                            continue;
                        provisional[constraint.AfterId] = new GraphPoint(after.X, requiredY);
                        internallyRepaired.Add(afterCard);
                        changed = true;
                    }
                    if (!changed)
                        break;
                }
                foreach (int card in Enumerable.Range(0, n))
                {
                    var at = provisional[anchors[card].Id];
                    relative[card] = FinitePosition((at.X + boxX[card], at.Y + boxY[card]));
                }

                float ClearSameBodyFootprints(int movingCard, int body, float candidateY)
                {
                    float left = provisional[anchors[movingCard].Id].X + boxX[movingCard];
                    float right = left + w[movingCard];
                    for (int pass = 0; pass < bodyCards[body].Count; pass++)
                    {
                        float top = candidateY + boxY[movingCard];
                        float bottom = top + h[movingCard];
                        int blocker = -1;
                        foreach (int card in bodyCards[body])
                        {
                            if (card == movingCard)
                                continue;
                            GraphPoint at = provisional[anchors[card].Id];
                            float otherLeft = at.X + boxX[card];
                            float otherRight = otherLeft + w[card];
                            float otherTop = at.Y + boxY[card];
                            float otherBottom = otherTop + h[card];
                            bool horizontalContact = left <= otherRight + GraphGeometry.Epsilon
                                && otherLeft <= right + GraphGeometry.Epsilon;
                            bool verticalContact = top <= otherBottom + GraphGeometry.Epsilon
                                && otherTop <= bottom + GraphGeometry.Epsilon;
                            if (horizontalContact && verticalContact)
                            {
                                blocker = card;
                                break;
                            }
                        }
                        if (blocker < 0)
                            return candidateY;

                        GraphPoint blockerAt = provisional[anchors[blocker].Id];
                        float clear = blockerAt.Y + boxY[blocker] + h[blocker]
                            + rowGap + GraphGeometry.Epsilon - boxY[movingCard];
                        candidateY = MathF.BitIncrement(MathF.Max(candidateY, clear));
                    }
                    return candidateY;
                }
            }
        }

        var bodyBoxes = new GraphRect[decomposition.Bodies.Count];
        var bodyRelative = new Dictionary<int, (float X, float Y)>(n);
        for (int body = 0; body < decomposition.Bodies.Count; body++)
        {
            var cards = bodyCards[body];
            if (cards.Any(card =>
                !float.IsFinite(relative[card].X)
                || !float.IsFinite(relative[card].Y)
                || !float.IsFinite(relative[card].X + SizeOf(card).W)
                || !float.IsFinite(relative[card].Y + SizeOf(card).H)))
                return RefusedDerivedBodyGeometry(body);
            float left = cards.Min(card => relative[card].X);
            float top = cards.Min(card => relative[card].Y);
            float right = cards.Max(card => relative[card].X + SizeOf(card).W);
            float bottom = cards.Max(card => relative[card].Y + SizeOf(card).H);
            float width = right - left;
            float height = bottom - top;
            if (!float.IsFinite(width) || !float.IsFinite(height)
                || width < 0f || height < 0f
                || !float.IsFinite(-width / 2f) || !float.IsFinite(-height / 2f))
                return RefusedDerivedBodyGeometry(body);
            bodyBoxes[body] = FiniteRect(new GraphRect(-width / 2f, -height / 2f, width, height));
            foreach (int card in cards)
            {
                float x = relative[card].X - left - (width / 2f);
                float y = relative[card].Y - top - (height / 2f);
                if (!float.IsFinite(x) || !float.IsFinite(y))
                    return RefusedDerivedBodyGeometry(body);
                bodyRelative[card] = (x, y);
            }
        }

        if (usePhysicalFirst)
            return ComputePhysicalFirstLayout(singletonFallback: false);

        var bodyAt = new Dictionary<int, GraphPoint>(decomposition.Bodies.Count);
        var acceptedBodyEdges = new List<OrganicBodyEdge>();
        var protectedBodyFaces = new List<IReadOnlyList<int>>();
        var bodyRotation = Enumerable.Range(0, decomposition.Bodies.Count)
            .ToDictionary(body => body, _ => (IReadOnlyList<int>)Array.Empty<int>());
        var embeddingByIsland = new Dictionary<int, PlanarEmbeddingResult>();
        var islandLocalBodyAt = new Dictionary<int, IReadOnlyDictionary<int, GraphPoint>>(decomposition.Islands.Count);
        var packingItems = new List<OrganicIslandPackingItem>(decomposition.Islands.Count);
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
                embeddingByIsland[island.Id] = embedding;
                var seed = PlanarGridSeed.Place(
                    bodies.Length,
                    embedding.AcceptedEdges,
                    embedding.Rotation,
                    bodies.Select(body => decomposition.Bodies[body].Rank).ToArray());
                EnsureFinite(seed.Positions.Values);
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
                        embedding.Rotation,
                        rowGap,
                        Math.Min(160, 24 + (4 * bodies.Length))));
                }
                catch (InvalidOperationException error)
                    when (error.InnerException is OrganicBodyGeometryBoundaryException)
                {
                    return LayoutResult.Refused($"The organic body embedding could not satisfy exact clearance: {error.Message}");
                }

                acceptedBodyEdges.AddRange(acceptedEdges.Select(edge => edge with
                {
                    SourceBody = bodies[edge.SourceBody],
                    TargetBody = bodies[edge.TargetBody],
                }));
                protectedBodyFaces.AddRange(seed.ProtectedFaces.Select(face =>
                    (IReadOnlyList<int>)face.Select(local => bodies[local]).ToArray()));
                foreach (int local in Enumerable.Range(0, bodies.Length))
                    bodyRotation[bodies[local]] = embedding.Rotation[local].ToArray();
            }

            EnsureFinite(localAt.Values);
            float minX = bodies.Select((body, local) =>
                Finite(localAt[local].X + bodyBoxes[body].X)).Min();
            float minY = bodies.Select((body, local) =>
                Finite(localAt[local].Y + bodyBoxes[body].Y)).Min();
            float maxX = bodies.Select((body, local) =>
                Finite(localAt[local].X + bodyBoxes[body].Right)).Max();
            float maxY = bodies.Select((body, local) =>
                Finite(localAt[local].Y + bodyBoxes[body].Bottom)).Max();
            var normalized = new Dictionary<int, GraphPoint>(bodies.Length);
            for (int local = 0; local < bodies.Length; local++)
            {
                var at = localAt[local];
                normalized[bodies[local]] = FinitePoint(new GraphPoint(at.X - minX, at.Y - minY));
            }
            islandLocalBodyAt[island.Id] = normalized;

            var anchorIds = bodies
                .SelectMany(body => decomposition.Bodies[body].NodeIndices)
                .Select(node => graph.AnchorOf(graph.Nodes[node].Id))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(id => index[id])
                .ThenBy(id => id, StringComparer.Ordinal)
                .ToArray();
            var packingHints = anchorIds
                .Select(id => Options.PackingHintOf?.Invoke(id)
                    ?? new OrganicIslandPackingHint())
                .ToArray();
            var packingHint = new OrganicIslandPackingHint(
                packingHints.Any(hint => hint.PreferTop),
                packingHints.Any(hint => hint.PreferUpperLeft),
                packingHints.Any(hint => hint.PreferRightOrLower));
            string stableId = anchorIds.Min(StringComparer.Ordinal)!;
            packingItems.Add(new OrganicIslandPackingItem(
                island.Id,
                stableId,
                island.Rank,
                FiniteRect(new GraphRect(0f, 0f, maxX - minX, maxY - minY)),
                packingHint));
        }

        var islandOfBody = decomposition.Islands
            .SelectMany(island => island.Bodies.Select(body => (Body: body, Island: island.Id)))
            .ToDictionary(value => value.Body, value => value.Island);
        var packingPrecedence = graph.OrderConstraints
            .Select(constraint => new OrganicIslandPackingPrecedence(
                islandOfBody[decomposition.BodyOfNode[graph.IndexOf(constraint.BeforeId)]],
                islandOfBody[decomposition.BodyOfNode[graph.IndexOf(constraint.AfterId)]]))
            .Where(constraint => constraint.BeforeIsland != constraint.AfterIsland)
            .Distinct()
            .OrderBy(constraint => constraint.BeforeIsland)
            .ThenBy(constraint => constraint.AfterIsland)
            .ToArray();
        IReadOnlyDictionary<int, GraphPoint> packedIslands;
        var packingMode = Options.PackingHintOf is not null
            ? OrganicIslandPackingMode.Reference
            : graph.Edges.Count == 0 && graph.OrderConstraints.Count == 0
                ? OrganicIslandPackingMode.LegacyEdgelessVertical
                : OrganicIslandPackingMode.LegacyHorizontal;
        try
        {
            packedIslands = OrganicIslandPacker.Pack(
                packingItems,
                packingPrecedence,
                Finite(2f * columnGap),
                Finite(packingMode == OrganicIslandPackingMode.LegacyEdgelessVertical ? rowGap : 2f * rowGap),
                Options.TargetAspect,
                packingMode);
        }
        catch (OrganicIslandPackingPrecedenceException error)
        {
            return LayoutResult.Refused(error.Message);
        }
        catch (ArithmeticException)
        {
            throw new OrganicLayoutDerivedGeometryException();
        }
        foreach (var island in decomposition.Islands)
        {
            var translation = FinitePoint(packedIslands[island.Id]);
            foreach (var (body, at) in islandLocalBodyAt[island.Id])
                bodyAt[body] = FinitePoint(new GraphPoint(at.X + translation.X, at.Y + translation.Y));
        }

        EnsureFinite(bodyAt.Values);
        var validationSeed = bodyAt.ToDictionary(pair => pair.Key, pair => pair.Value);
        var validationInput = new OrganicBodyPlacementInput(
            bodyBoxes,
            acceptedBodyEdges,
            validationSeed,
            protectedBodyFaces,
            bodyRotation,
            rowGap,
            0);

        // Solve order constraints as deterministic vertical difference constraints over public
        // body translations. A remaining positive cycle cannot be satisfied without deforming a
        // body and is refused; no partially translated map is published.
        var initialBodyAt = bodyAt.ToDictionary(pair => pair.Key, pair => pair.Value);
        var translationY = new float[decomposition.Bodies.Count];
        bool impossibleOrder = false;
        for (int pass = 0; pass < decomposition.Bodies.Count; pass++)
        {
            bool changed = false;
            foreach (var constraint in graph.OrderConstraints)
            {
                int beforeCard = index[constraint.BeforeId];
                int afterCard = index[constraint.AfterId];
                int beforeBody = decomposition.BodyOfNode[graph.IndexOf(constraint.BeforeId)];
                int afterBody = decomposition.BodyOfNode[graph.IndexOf(constraint.AfterId)];
                var before = AnchorAt(beforeCard);
                var after = AnchorAt(afterCard);
                if (beforeBody == afterBody)
                {
                    if (graph.SortsBefore(constraint.BeforeId, before, constraint.AfterId, after))
                        continue;
                    impossibleOrder = true;
                    break;
                }
                if (graph.SortsBefore(constraint.BeforeId, before, constraint.AfterId, after))
                    continue;
                float required = translationY[beforeBody]
                    + before.Y - after.Y + (1f / 16f);
                required = Finite(required);
                if (translationY[afterBody] >= required)
                    continue;
                translationY[afterBody] = required;
                changed = true;
                if (pass == decomposition.Bodies.Count - 1)
                    impossibleOrder = true;
            }
            if (!changed)
                break;
        }
        if (impossibleOrder)
            return LayoutResult.Refused("The order constraints could not be satisfied by rigid organic bodies.");
        foreach (int body in Enumerable.Range(0, decomposition.Bodies.Count))
            bodyAt[body] = FinitePoint(new GraphPoint(
                bodyAt[body].X, bodyAt[body].Y + translationY[body]));

        OrganicBodyValidationDiagnostics finalGeometry = null!;
        string finalFailure = "unknown rigid correction failure";
        bool finalAccepted = false;
        for (int expansion = 0; expansion <= 24; expansion++)
        {
            try
            {
                EnsureFinite(bodyAt.Values);
                finalGeometry = OrganicBodyCompactor.ValidateGeometry(validationInput, bodyAt);
            }
            catch (InvalidOperationException error)
                when (error.InnerException is OrganicBodyGeometryBoundaryException)
            {
                return LayoutResult.Refused($"The final organic body geometry is non-finite: {error.Message}");
            }
            bool orderHolds = graph.OrderConstraints.All(constraint =>
            {
                var before = AnchorAt(index[constraint.BeforeId]);
                var after = AnchorAt(index[constraint.AfterId]);
                return graph.SortsBefore(constraint.BeforeId, before, constraint.AfterId, after);
            });
            if (finalGeometry.IsValid && orderHolds)
            {
                finalAccepted = true;
                break;
            }

            finalFailure = finalGeometry.IsValid ? "order constraints" : finalGeometry.Failure;
            if (!orderHolds
                || finalFailure.StartsWith("edges ", StringComparison.Ordinal)
                || finalFailure.StartsWith("protected face ", StringComparison.Ordinal)
                || finalFailure.StartsWith("rotation at body ", StringComparison.Ordinal))
                break;
            foreach (int body in Enumerable.Range(0, decomposition.Bodies.Count))
            {
                float x = MathF.Round(bodyAt[body].X * 32f, MidpointRounding.AwayFromZero) / 16f;
                float y = MathF.Round(bodyAt[body].Y * 32f, MidpointRounding.AwayFromZero) / 16f;
                bodyAt[body] = FinitePoint(new GraphPoint(x, y));
            }
        }
        if (!finalAccepted)
        {
            string refusal = $"Rigid order correction violates the organic embedding: {finalFailure}";
            try
            {
                return ComputeSingletonPhysicalFallback();
            }
            catch (OrganicPlacementException)
            {
                return LayoutResult.Refused(refusal);
            }
            catch (InvalidOperationException error)
                when (error.InnerException is OrganicBodyGeometryBoundaryException)
            {
                return LayoutResult.Refused(refusal);
            }
        }

        var repairedBodies = initialBodyAt
            .Where(pair => pair.Value != bodyAt[pair.Key])
            .Select(pair => pair.Key)
            .ToHashSet();

        float minXAll = Enumerable.Range(0, n).Min(card => Finite(
            bodyAt[decomposition.BodyOfNode[graph.IndexOf(anchors[card].Id)]].X
            + bodyRelative[card].X));
        float minYAll = Enumerable.Range(0, n).Min(card => Finite(
            bodyAt[decomposition.BodyOfNode[graph.IndexOf(anchors[card].Id)]].Y
            + bodyRelative[card].Y));
        foreach (int body in Enumerable.Range(0, decomposition.Bodies.Count))
            bodyAt[body] = FinitePoint(new GraphPoint(
                bodyAt[body].X - minXAll, bodyAt[body].Y - minYAll));

        for (int card = 0; card < n; card++)
        {
            int body = decomposition.BodyOfNode[graph.IndexOf(anchors[card].Id)];
            positions[anchors[card].Id] = FinitePoint(AnchorAt(card));
        }

        // Revalidate the normalized final body map immediately before returning Applied.
        try
        {
            EnsureFinite(bodyAt.Values);
            finalGeometry = OrganicBodyCompactor.ValidateGeometry(validationInput, bodyAt);
        }
        catch (InvalidOperationException error)
            when (error.InnerException is OrganicBodyGeometryBoundaryException)
        {
            return LayoutResult.Refused($"The normalized organic body geometry is non-finite: {error.Message}");
        }
        if (!finalGeometry.IsValid)
            return LayoutResult.Refused($"The final organic body geometry is invalid: {finalGeometry.Failure}");

        var repairedCards = internallyRepaired.ToHashSet();
        foreach (int body in repairedBodies)
            repairedCards.UnionWith(bodyCards[body]);
        int repaired = repairedCards.Count;

        EnsureFiniteResultGeometry(graph, positions);
        var finalMetrics = LayoutMetricsCounter.Count(graph, positions, repaired, true, Options.EdgeStyle);
        EnsureFinite(finalMetrics);
        return new LayoutResult(positions, finalMetrics)
        {
            RigidGroups = CreateRigidGroups(decomposition, graph),
            EdgeRouting = CreateEdgeRoutingMetadata(graph, decomposition, embeddingByIsland, positions),
        };

        LayoutResult ComputePhysicalFirstLayout(bool singletonFallback)
        {
            OrganicPhysicalBodyProjection projection = decomposition.ProjectPhysical(graph);
            IReadOnlyDictionary<int, int> physicalBodyOfNode = singletonFallback
                ? Enumerable.Range(0, n).ToDictionary(node => node, node => node)
                : projection.BodyOfNode;
            var physicalIndex = anchors.Select((anchor, node) => (anchor.Id, node))
                .ToDictionary(pair => pair.Id, pair => pair.node, StringComparer.Ordinal);
            HashSet<int> preferredEdges = decomposition.BodyEdges
                .Where(edge => edge.PreferredFlow)
                .SelectMany(edge => edge.OriginalEdges)
                .ToHashSet();
            PlanarEdge[] physicalEdges = graph.Edges.Select((edge, edgeIndex) => new PlanarEdge(
                edgeIndex,
                physicalIndex[graph.AnchorOf(edge.SourceId)],
                physicalIndex[graph.AnchorOf(edge.TargetId)],
                preferredEdges.Contains(edgeIndex) ? 0 : 2,
                edgeIndex)).ToArray();
            OrganicPhysicalEmbeddingResult embedding = OrganicPhysicalEmbedding.Build(
                n,
                physicalEdges,
                Enumerable.Range(0, n).ToArray(),
                physicalBodyOfNode);
            IReadOnlyDictionary<int, GraphPoint> dedicated = Enumerable.Range(0, n).ToDictionary(
                node => node,
                node => new GraphPoint(
                    bodyRelative[node].X - boxX[node],
                    bodyRelative[node].Y - boxY[node]));
            IReadOnlyList<OrganicBodyTemplate> templates = singletonFallback
                ? SingletonTemplates(embedding)
                : OrganicBodyTemplateFactory.Build(graph, decomposition, dedicated, embedding);
            OrganicPhysicalPrecedence[] precedence = graph.OrderConstraints
                .Select(constraint => new OrganicPhysicalPrecedence(
                    physicalIndex[graph.AnchorOf(constraint.BeforeId)],
                    physicalIndex[graph.AnchorOf(constraint.AfterId)]))
                .Where(constraint => constraint.BeforeNode != constraint.AfterNode)
                .Distinct()
                .OrderBy(constraint => constraint.BeforeNode)
                .ThenBy(constraint => constraint.AfterNode)
                .ToArray();
            GraphRect[] content = anchors.Select(anchor =>
                new GraphRect(0f, 0f, graph[anchor.Id].Size.Width, graph[anchor.Id].Size.Height)).ToArray();
            GraphRect[] clearance = anchors.Select(anchor => graph.Footprint(anchor.Id)).ToArray();
            PhysicalEmbeddingSeedResult seed;
            if (!singletonFallback)
            {
                seed = PhysicalEmbeddingSeedBuilder.Build(new PhysicalEmbeddingSeedInput(
                    content, clearance, templates, embedding, precedence, 0f));
            }
            else
            {
                IReadOnlyDictionary<int, GraphPoint> bodySeed = OrganicBodyCompactor.Compact(
                    new OrganicBodyPlacementInput(
                        clearance,
                        embedding.AcceptedEdges.Select(edge => new OrganicBodyEdge(
                            edge.Id, edge.A, edge.B, [edge.Id], edge.ReferencePriority == 0)).ToArray(),
                        embedding.SeedPositions,
                        embedding.ProtectedFaces,
                        embedding.Rotation,
                        0f,
                        0));
                seed = new PhysicalEmbeddingSeedResult(
                    OrganicBodyTemplateFactory.FreezeDictionary(bodySeed),
                    OrganicBodyTemplateFactory.FreezeDictionary(bodySeed),
                    templates,
                    embedding,
                    new PhysicalEmbeddingSeedCounters(0, 0, 0, 0, 0, 0, 0));
            }
            OrganicClusterPlacementInput ClusterInput(IReadOnlyDictionary<int, GraphPoint> seedPositions) => new(
                content,
                clearance,
                physicalBodyOfNode,
                seedPositions,
                embedding.AcceptedEdges,
                embedding.ResidualEdges,
                embedding.Rotation,
                embedding.ProtectedFaces,
                singletonFallback ? [] : precedence,
                singletonFallback ? [] : ArticulationClosedBlocks(decomposition),
                0f);
            var clusterInput = ClusterInput(seed.NodePositions);
            OrganicClusterPlacementResult compacted = OrganicClusterCompactor.Compact(clusterInput);
            IReadOnlyDictionary<int, GraphPoint> finalizedPositions = singletonFallback
                ? ScaleSingletonPositions(compacted.NodePositions)
                : compacted.NodePositions;
            OrganicClusterValidationDiagnostics validation = OrganicClusterCompactor.Validate(
                clusterInput, finalizedPositions);
            if (singletonFallback && !validation.IsValid)
            {
                finalizedPositions = compacted.NodePositions;
                validation = OrganicClusterCompactor.Validate(clusterInput, finalizedPositions);
            }
            if (!validation.IsValid)
                throw new OrganicPlacementException(
                    OrganicPlacementStage.ClusteredCompaction,
                    [], [], [], validation.Failure);

            var islandOfBody = decomposition.Islands
                .SelectMany(island => island.Bodies.Select(body => (Body: body, Island: island.Id)))
                .ToDictionary(value => value.Body, value => value.Island);
            var normalizedByIsland = new Dictionary<int, IReadOnlyDictionary<int, GraphPoint>>();
            var packingItems = new List<OrganicIslandPackingItem>(decomposition.Islands.Count);
            foreach (OrganicIsland island in decomposition.Islands)
            {
                int[] nodes = island.Bodies.SelectMany(body => projection.NodeIndicesByBody[body])
                    .Order().ToArray();
                float minX = nodes.Min(node => finalizedPositions[node].X + clearance[node].X);
                float minY = nodes.Min(node => finalizedPositions[node].Y + clearance[node].Y);
                float maxX = nodes.Max(node => finalizedPositions[node].X + clearance[node].Right);
                float maxY = nodes.Max(node => finalizedPositions[node].Y + clearance[node].Bottom);
                normalizedByIsland[island.Id] = nodes.ToDictionary(node => node,
                    node => new GraphPoint(finalizedPositions[node].X - minX,
                        finalizedPositions[node].Y - minY));
                string[] anchorIds = nodes.Select(node => anchors[node].Id).ToArray();
                OrganicIslandPackingHint[] hints = anchorIds.Select(id => Options.PackingHintOf?.Invoke(id)
                    ?? new OrganicIslandPackingHint()).ToArray();
                packingItems.Add(new OrganicIslandPackingItem(
                    island.Id,
                    anchorIds.Min(StringComparer.Ordinal)!,
                    island.Rank,
                    new GraphRect(0f, 0f, maxX - minX, maxY - minY),
                    new OrganicIslandPackingHint(
                        hints.Any(hint => hint.PreferTop),
                        hints.Any(hint => hint.PreferUpperLeft),
                        hints.Any(hint => hint.PreferRightOrLower))));
            }
            OrganicIslandPackingPrecedence[] packingPrecedence = graph.OrderConstraints
                .Select(constraint => new OrganicIslandPackingPrecedence(
                    islandOfBody[decomposition.BodyOfNode[graph.IndexOf(constraint.BeforeId)]],
                    islandOfBody[decomposition.BodyOfNode[graph.IndexOf(constraint.AfterId)]]))
                .Where(constraint => constraint.BeforeIsland != constraint.AfterIsland)
                .Distinct()
                .OrderBy(constraint => constraint.BeforeIsland)
                .ThenBy(constraint => constraint.AfterIsland)
                .ToArray();
            OrganicIslandPackingMode packingMode = Options.PackingHintOf is not null
                ? OrganicIslandPackingMode.Reference
                : OrganicIslandPackingMode.LegacyHorizontal;
            IReadOnlyDictionary<int, GraphPoint> packed = OrganicIslandPacker.Pack(
                packingItems, packingPrecedence, 2f * columnGap, 2f * rowGap,
                Options.TargetAspect, packingMode);
            foreach (OrganicIsland island in decomposition.Islands)
            foreach ((int node, GraphPoint local) in normalizedByIsland[island.Id])
            {
                GraphPoint at = packed[island.Id];
                positions[anchors[node].Id] = FinitePoint(new GraphPoint(local.X + at.X, local.Y + at.Y));
            }

            EnsureFiniteResultGeometry(graph, positions);
            LayoutMetrics metrics = LayoutMetricsCounter.Count(graph, positions, 0, true, Options.EdgeStyle);
            EnsureFinite(metrics);
            return new LayoutResult(positions, metrics)
            {
                RigidGroups = singletonFallback ? [] : CreateRigidGroups(decomposition, graph),
                EdgeRouting = CreatePhysicalEdgeRoutingMetadata(graph, embedding),
                PhysicalPlacementDiagnostics = new OrganicPlacementDiagnostics(
                    embedding.Counters, seed.Counters, compacted.Counters, validation),
            };

            IReadOnlyList<OrganicBodyTemplate> SingletonTemplates(OrganicPhysicalEmbeddingResult singletonEmbedding)
            {
                PlanarEdge[] physical = singletonEmbedding.AcceptedEdges.Concat(singletonEmbedding.ResidualEdges)
                    .OrderBy(edge => edge.Id).ToArray();
                return OrganicBodyTemplateFactory.FreezeList(Enumerable.Range(0, n).Select(node =>
                {
                    OrganicIncidentPreference[] incidents = physical
                        .Where(edge => edge.A == node || edge.B == node)
                        .SelectMany(edge => (singletonEmbedding.ParallelEdgeIds.TryGetValue(edge.Id, out var copies)
                            ? copies
                            : [edge.Id]).Select(edgeId => new OrganicIncidentPreference(
                                edgeId, node, OrganicBodyTemplateFactory.FreezeList([OrganicTemplateSide.Any]))))
                        .OrderBy(incident => incident.EdgeId)
                        .ToArray();
                    return new OrganicBodyTemplate(
                        node,
                        OrganicBodyKind.Lone,
                        OrganicBodyTemplatePolicy.EmbeddingDerived,
                        OrganicBodyTemplateFactory.FreezeList([node]),
                        OrganicBodyTemplateFactory.FreezeDictionary(
                            [new KeyValuePair<int, GraphPoint>(node, default)]),
                        OrganicBodyTemplateFactory.FreezeList([new OrganicTemplateOrientation(0, false)]),
                        OrganicBodyTemplateFactory.FreezeList(incidents),
                        OrganicBodyTemplateFactory.FreezeList<int>([]),
                        OrganicBodyTemplateFactory.FreezeList<int>([]),
                        OrganicBodyTemplateFactory.FreezeList<OrganicPhysicalPrecedence>([]));
                }));
            }

            IReadOnlyDictionary<int, GraphPoint> ScaleSingletonPositions(
                IReadOnlyDictionary<int, GraphPoint> source)
            {
                const float scale = 4f;
                var scaled = new Dictionary<int, GraphPoint>(source.Count);
                foreach (OrganicIsland island in decomposition.Islands)
                {
                    int[] nodes = island.Bodies.SelectMany(body => projection.NodeIndicesByBody[body])
                        .Order().ToArray();
                    float minCenterX = nodes.Min(node => ContentCenter(node, source[node]).X);
                    float maxCenterX = nodes.Max(node => ContentCenter(node, source[node]).X);
                    float minCenterY = nodes.Min(node => ContentCenter(node, source[node]).Y);
                    float maxCenterY = nodes.Max(node => ContentCenter(node, source[node]).Y);
                    var origin = new GraphPoint(
                        minCenterX + ((maxCenterX - minCenterX) / 2f),
                        minCenterY + ((maxCenterY - minCenterY) / 2f));
                    foreach (int node in nodes)
                    {
                        GraphPoint center = ContentCenter(node, source[node]);
                        GraphPoint scaledCenter = new(
                            origin.X + ((center.X - origin.X) * scale),
                            origin.Y + ((center.Y - origin.Y) * scale));
                        scaled[node] = FinitePoint(new GraphPoint(
                            scaledCenter.X - content[node].X - (content[node].Width / 2f),
                            scaledCenter.Y - content[node].Y - (content[node].Height / 2f)));
                    }
                }
                return OrganicBodyTemplateFactory.FreezeDictionary(scaled);

                GraphPoint ContentCenter(int node, GraphPoint at) => new(
                    at.X + content[node].X + (content[node].Width / 2f),
                    at.Y + content[node].Y + (content[node].Height / 2f));
            }
        }

        LayoutResult ComputeSingletonPhysicalFallback() => ComputePhysicalFirstLayout(singletonFallback: true);

        GraphPoint AnchorAt(int card)
        {
            int body = decomposition.BodyOfNode[graph.IndexOf(anchors[card].Id)];
            return FinitePoint(new GraphPoint(
                bodyAt[body].X + bodyRelative[card].X - boxX[card],
                bodyAt[body].Y + bodyRelative[card].Y - boxY[card]));
        }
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

    private static LayoutGraph Canonicalize(LayoutGraph graph)
    {
        // Organic topology is a semantic result. Consumer collection order may describe a view's
        // current insertion history, so never let it become a physical-edge id or implicit placement
        // rank. Its generic exact-order fallback is therefore the canonical semantic order below,
        // not caller insertion rank. A consumer that owns a canonical physical order supplies
        // PlacementRank explicitly; it remains separate from OrderTieBreak's exact
        // (Y, X, domain-key) reading-order contract.
        // Explicit edge ids are the primary ordinal. Legacy id-less edges use their complete
        // directed endpoint/handle tuple; occurrences inside an identical tuple are deliberately
        // interchangeable because no observable identity distinguishes them.
        var anchorIds = graph.Anchors.Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        var outgoing = anchorIds.ToDictionary(id => id, _ => new SortedSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        var incoming = anchorIds.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        foreach (LayoutEdge edge in graph.Edges)
        {
            string source = graph.AnchorOf(edge.SourceId);
            string target = graph.AnchorOf(edge.TargetId);
            if (source == target || !outgoing[source].Add(target))
                continue;
            incoming[target]++;
        }
        var depth = anchorIds.ToDictionary(id => id, _ => int.MaxValue, StringComparer.Ordinal);
        var pending = new Queue<string>(anchorIds.Where(id => incoming[id] == 0).Order(StringComparer.Ordinal));
        foreach (string root in pending)
            depth[root] = 0;
        while (pending.Count > 0)
        {
            string source = pending.Dequeue();
            foreach (string target in outgoing[source])
            {
                int candidate = depth[source] == int.MaxValue ? int.MaxValue : depth[source] + 1;
                if (candidate < depth[target])
                {
                    depth[target] = candidate;
                    pending.Enqueue(target);
                }
            }
        }
        bool hasExplicitPlacementRank = anchorIds.All(id => graph[id].PlacementRank.HasValue);
        IEnumerable<LayoutNode> orderedNodes = hasExplicitPlacementRank
            ? graph.Nodes
                .OrderBy(node => graph[graph.AnchorOf(node.Id)].PlacementRank!.Value)
                .ThenBy(node => node.PlacementRank ?? int.MaxValue)
                .ThenBy(node => node.Id, StringComparer.Ordinal)
            : graph.Nodes
                .OrderBy(node => depth[graph.AnchorOf(node.Id)])
                .ThenBy(node => graph.AnchorOf(node.Id), StringComparer.Ordinal)
                .ThenBy(node => node.ParentId is null ? 0 : 1)
                .ThenBy(node => node.Id, StringComparer.Ordinal);
        LayoutNode[] nodes = orderedNodes.ToArray();
        LayoutEdge[] edges = graph.Edges
            .OrderBy(edge => edge.Id is null ? 1 : 0)
            .ThenBy(edge => edge.Id, StringComparer.Ordinal)
            .ThenBy(edge => edge.SourceId, StringComparer.Ordinal)
            .ThenBy(edge => edge.TargetId, StringComparer.Ordinal)
            .ThenBy(edge => edge.SourceSide)
            .ThenBy(edge => edge.TargetSide)
            .ToArray();
        LayoutOrderConstraint[] constraints = graph.OrderConstraints
            .OrderBy(constraint => constraint.BeforeId, StringComparer.Ordinal)
            .ThenBy(constraint => constraint.AfterId, StringComparer.Ordinal)
            .ToArray();
        return new LayoutGraph(nodes, edges, constraints);
    }

    private static IReadOnlyList<LayoutRigidGroup> ConsumerRigidGroupOrder(
        LayoutGraph graph,
        IReadOnlyList<LayoutRigidGroup> groups) => groups
        .Select(group => group with
        {
            NodeIds = group.NodeIds.OrderBy(graph.IndexOf).ToArray(),
        })
        .OrderBy(group => group.NodeIds.Min(id => graph.IndexOf(graph.AnchorOf(id))))
        .ThenBy(group => group.BodyId)
        .ToArray();

    private static IReadOnlyList<IReadOnlyList<int>> ArticulationClosedBlocks(OrganicDecomposition decomposition)
    {
        var blocks = new List<IReadOnlyList<int>>();
        foreach (OrganicIsland island in decomposition.Islands)
        {
            int[] bodies = island.Bodies.Order().ToArray();
            var adjacency = bodies.ToDictionary(body => body, _ => new List<int>());
            foreach (int edgeId in island.BodyEdges)
            {
                OrganicBodyEdge edge = decomposition.BodyEdges[edgeId];
                adjacency[edge.SourceBody].Add(edge.TargetBody);
                adjacency[edge.TargetBody].Add(edge.SourceBody);
            }
            foreach (int cut in bodies)
            {
                var seen = new HashSet<int> { cut };
                var components = new List<int[]>();
                foreach (int root in bodies.Where(body => body != cut && !seen.Contains(body)))
                {
                    var component = new List<int>();
                    var pending = new Queue<int>();
                    pending.Enqueue(root);
                    seen.Add(root);
                    while (pending.Count > 0)
                    {
                        int current = pending.Dequeue();
                        component.Add(current);
                        foreach (int next in adjacency[current].Order())
                            if (seen.Add(next))
                                pending.Enqueue(next);
                    }
                    components.Add(component.Order().ToArray());
                }
                if (components.Count < 2)
                    continue;
                blocks.AddRange(components.Select(component =>
                    (IReadOnlyList<int>)new[] { cut }.Concat(component).Order().ToArray()));
            }
        }
        return blocks.OrderBy(block => block[0]).ThenBy(block => block.Count)
            .ThenBy(block => string.Join(',', block)).ToArray();
    }

    private static IReadOnlyDictionary<string, LayoutEdgeRoutingMetadata> CreatePhysicalEdgeRoutingMetadata(
        LayoutGraph graph,
        OrganicPhysicalEmbeddingResult embedding)
    {
        var metadata = new SortedDictionary<string, LayoutEdgeRoutingMetadata>(StringComparer.Ordinal);
        string[] ids = graph.Edges.Select(edge => edge.Id).Where(id => !string.IsNullOrEmpty(id))
            .Cast<string>().Order(StringComparer.Ordinal).ToArray();
        var priority = ids.Select((id, ordinal) => (id, Value: ids.Length - ordinal))
            .ToDictionary(pair => pair.id, pair => pair.Value, StringComparer.Ordinal);
        var physicalIndex = graph.Anchors.Select((anchor, node) => (anchor.Id, node))
            .ToDictionary(pair => pair.Id, pair => pair.node, StringComparer.Ordinal);
        for (int edgeIndex = 0; edgeIndex < graph.Edges.Count; edgeIndex++)
        {
            LayoutEdge edge = graph.Edges[edgeIndex];
            if (string.IsNullOrEmpty(edge.Id))
                continue;
            bool selfLoop = graph.AnchorOf(edge.SourceId) == graph.AnchorOf(edge.TargetId);
            metadata[edge.Id] = new LayoutEdgeRoutingMetadata(
                edge.Id, false, false, [], selfLoop, priority[edge.Id]);
        }

        Apply(embedding.AcceptedEdges, accepted: true);
        Apply(embedding.ResidualEdges, accepted: false);
        foreach (PlanarEdge edge in embedding.AcceptedEdges)
        foreach (int node in new[] { edge.A, edge.B })
        {
            if (!embedding.Rotation.TryGetValue(node, out IReadOnlyList<int>? around))
                continue;
            // Flattened before numbering, exactly as the classic walk does. The rotation lists
            // representatives, but every parallel copy takes its own place around the node, so
            // counting representatives while numbering copies reports an index past its own count —
            // and a renderer spacing a fan as index/count draws it wrong.
            int[] ordered = around
                .SelectMany(representative => embedding.ParallelEdgeIds.TryGetValue(representative, out var parallel)
                    ? parallel.Order()
                    : Enumerable.Repeat(representative, 1))
                .Where(edgeIndex => graph.Edges[edgeIndex].Id is { Length: > 0 } id && metadata.ContainsKey(id))
                .ToArray();
            for (int order = 0; order < ordered.Length; order++)
            {
                int edgeIndex = ordered[order];
                string edgeId = graph.Edges[edgeIndex].Id!;
                LayoutEdgeRoutingMetadata current = metadata[edgeId];
                bool source = physicalIndex[graph.AnchorOf(graph.Edges[edgeIndex].SourceId)] == node;
                metadata[edgeId] = source
                    ? current with { SourceRotationIndex = order, SourceRotationCount = ordered.Length }
                    : current with { TargetRotationIndex = order, TargetRotationCount = ordered.Length };
            }
        }
        return metadata;

        void Apply(IReadOnlyList<PlanarEdge> representatives, bool accepted)
        {
            foreach (PlanarEdge representative in representatives)
            {
                IReadOnlyList<int> copies = embedding.ParallelEdgeIds.TryGetValue(representative.Id, out var parallel)
                    ? parallel : [representative.Id];
                string[] parallelIds = copies.Select(edgeIndex => graph.Edges[edgeIndex].Id)
                    .Where(id => !string.IsNullOrEmpty(id)).Cast<string>().Order(StringComparer.Ordinal).ToArray();
                foreach (int edgeIndex in copies)
                {
                    string? edgeId = graph.Edges[edgeIndex].Id;
                    if (string.IsNullOrEmpty(edgeId) || !metadata.TryGetValue(edgeId, out var current))
                        continue;
                    metadata[edgeId] = current with
                    {
                        IsPlanarAccepted = accepted,
                        IsResidual = !accepted,
                        ParallelEdgeIds = parallelIds.Length > 1 ? parallelIds : [],
                    };
                }
            }
        }
    }

    private static IReadOnlyDictionary<string, LayoutEdgeRoutingMetadata> CreateEdgeRoutingMetadata(
        LayoutGraph graph,
        OrganicDecomposition decomposition,
        IReadOnlyDictionary<int, PlanarEmbeddingResult> embeddingByIsland,
        IReadOnlyDictionary<string, GraphPoint> positions)
    {
        var metadata = new SortedDictionary<string, LayoutEdgeRoutingMetadata>(StringComparer.Ordinal);
        string[] explicitEdgeIds = graph.Edges
            .Select(edge => edge.Id)
            .Where(id => id is not null)
            .Cast<string>()
            .Order(StringComparer.Ordinal)
            .ToArray();
        var priorityById = explicitEdgeIds
            .Select((id, ordinal) => (id, Priority: explicitEdgeIds.Length - ordinal))
            .ToDictionary(item => item.id, item => item.Priority, StringComparer.Ordinal);
        for (int edgeIndex = 0; edgeIndex < graph.Edges.Count; edgeIndex++)
        {
            LayoutEdge edge = graph.Edges[edgeIndex];
            if (string.IsNullOrEmpty(edge.Id))
                continue;
            metadata[edge.Id] = new LayoutEdgeRoutingMetadata(
                edge.Id,
                IsPlanarAccepted: false,
                IsResidual: false,
                ParallelEdgeIds: [],
                IsSelfLoop: string.Equals(edge.SourceId, edge.TargetId, StringComparison.Ordinal),
                SemanticPriority: priorityById[edge.Id]);
        }

        var islandOfBody = Enumerable.Repeat(-1, decomposition.Bodies.Count).ToArray();
        foreach (OrganicIsland island in decomposition.Islands)
            foreach (int body in island.Bodies)
                islandOfBody[body] = island.Id;
        var physicalEdgesByIsland = decomposition.Islands.ToDictionary(
            island => island.Id,
            _ => new List<int>());
        for (int edgeIndex = 0; edgeIndex < graph.Edges.Count; edgeIndex++)
        {
            LayoutEdge edge = graph.Edges[edgeIndex];
            int sourceBody = decomposition.BodyOfNode[graph.IndexOf(graph.AnchorOf(edge.SourceId))];
            int targetBody = decomposition.BodyOfNode[graph.IndexOf(graph.AnchorOf(edge.TargetId))];
            int island = islandOfBody[sourceBody];
            if (island >= 0 && island == islandOfBody[targetBody])
                physicalEdgesByIsland[island].Add(edgeIndex);
        }
        HashSet<int> preferredPhysicalEdges = decomposition.BodyEdges
            .Where(edge => edge.PreferredFlow)
            .SelectMany(edge => edge.OriginalEdges)
            .ToHashSet();

        foreach (var island in decomposition.Islands)
        {
            // Ordered shared cards are rigid for placement, but they are distinct topological
            // vertices. Expanding their complete physical island here keeps a K3,n boundary from
            // masquerading as n parallel copies of one quotient edge and keeps body-internal
            // physical links in the accepted/residual routing partition.
            if (island.Bodies.Any(body =>
                decomposition.Bodies[body].Kind == OrganicBodyKind.OrderedShared))
            {
                ApplyExpandedIsland(island);
                continue;
            }

            if (!embeddingByIsland.TryGetValue(island.Id, out var embedding))
                continue;
            var bodyEdges = island.BodyEdges
                .Select(edgeId => decomposition.BodyEdges[edgeId])
                .ToDictionary(edge => edge.Id);
            var groupOfBodyEdge = new Dictionary<int, IReadOnlyList<int>>();
            foreach (var pair in embedding.ParallelEdgeIds)
                foreach (int bodyEdgeId in pair.Value)
                    groupOfBodyEdge[bodyEdgeId] = pair.Value;

            Apply(embedding.AcceptedEdges, accepted: true);
            Apply(embedding.ResidualEdges, accepted: false);

            void Apply(IReadOnlyList<PlanarEdge> representatives, bool accepted)
            {
                foreach (var representative in representatives)
                {
                    IReadOnlyList<int> bodyEdgeIds = groupOfBodyEdge.TryGetValue(representative.Id, out var group)
                        ? group
                        : [representative.Id];
                    string[] routeIds = bodyEdgeIds
                        .Where(bodyEdges.ContainsKey)
                        .SelectMany(id => bodyEdges[id].OriginalEdges)
                        .Select(index => graph.Edges[index].Id)
                        .Where(id => !string.IsNullOrEmpty(id))
                        .Cast<string>()
                        .Distinct(StringComparer.Ordinal)
                        .Order(StringComparer.Ordinal)
                        .ToArray();
                    foreach (string routeId in routeIds)
                    {
                        LayoutEdgeRoutingMetadata current = metadata[routeId];
                        metadata[routeId] = current with
                        {
                            IsPlanarAccepted = accepted,
                            IsResidual = !accepted,
                            ParallelEdgeIds = routeIds.Length > 1 ? routeIds : [],
                        };
                    }
                }
            }
        }

        ClassifyBodyInternalEdges();
        KeepAcceptedGeometryCompatible();
        NormalizeExactParallelGroups();
        AssignPhysicalRotations();

        return metadata;

        void ClassifyBodyInternalEdges()
        {
            var edgeIndicesByBody = new Dictionary<int, List<int>>();
            for (int edgeIndex = 0; edgeIndex < graph.Edges.Count; edgeIndex++)
            {
                LayoutEdge edge = graph.Edges[edgeIndex];
                if (string.IsNullOrEmpty(edge.Id)
                    || metadata[edge.Id].IsPlanarAccepted
                    || metadata[edge.Id].IsResidual)
                    continue;
                int source = graph.IndexOf(graph.AnchorOf(edge.SourceId));
                int target = graph.IndexOf(graph.AnchorOf(edge.TargetId));
                int body = decomposition.BodyOfNode[source];
                if (source == target || decomposition.BodyOfNode[target] != body)
                    continue;
                if (!edgeIndicesByBody.TryGetValue(body, out List<int>? edgeIndices))
                    edgeIndicesByBody[body] = edgeIndices = [];
                edgeIndices.Add(edgeIndex);
            }

            foreach (OrganicBody body in decomposition.Bodies)
            {
                if (!edgeIndicesByBody.TryGetValue(body.Id, out List<int>? edgeIndices))
                    continue;

                int[] anchors = edgeIndices
                    .SelectMany(edgeIndex => new[]
                    {
                        graph.IndexOf(graph.AnchorOf(graph.Edges[edgeIndex].SourceId)),
                        graph.IndexOf(graph.AnchorOf(graph.Edges[edgeIndex].TargetId)),
                    })
                    .Distinct()
                    .OrderBy(node => node)
                    .ToArray();
                var local = anchors.Select((node, index) => (node, index))
                    .ToDictionary(value => value.node, value => value.index);
                PlanarEmbeddingResult embedding = PlanarEmbedding.Compute(
                    anchors.Length,
                    edgeIndices.Select(edgeIndex =>
                    {
                        LayoutEdge edge = graph.Edges[edgeIndex];
                        return new PlanarEdge(
                            edgeIndex,
                            local[graph.IndexOf(graph.AnchorOf(edge.SourceId))],
                            local[graph.IndexOf(graph.AnchorOf(edge.TargetId))],
                            2,
                            edgeIndex);
                    }).ToArray());
                ApplyPhysical(embedding.AcceptedEdges, embedding, accepted: true);
                ApplyPhysical(embedding.ResidualEdges, embedding, accepted: false);
            }

            // Every remaining non-loop physical edge is explicit. A neutral entry would bypass
            // both accepted-conflict protection and residual bridge publication in the router.
            foreach (LayoutEdge edge in graph.Edges.Where(edge => !string.IsNullOrEmpty(edge.Id)))
            {
                LayoutEdgeRoutingMetadata current = metadata[edge.Id!];
                if (current.IsSelfLoop || current.IsPlanarAccepted || current.IsResidual)
                    continue;
                metadata[edge.Id!] = current with { IsResidual = true };
            }

            void ApplyPhysical(
                IReadOnlyList<PlanarEdge> representatives,
                PlanarEmbeddingResult embedding,
                bool accepted)
            {
                foreach (PlanarEdge representative in representatives)
                {
                    IReadOnlyList<int> physical = embedding.ParallelEdgeIds.TryGetValue(
                        representative.Id,
                        out var parallels)
                        ? parallels
                        : [representative.Id];
                    foreach (int edgeIndex in physical)
                    {
                        string? edgeId = graph.Edges[edgeIndex].Id;
                        if (string.IsNullOrEmpty(edgeId))
                            continue;
                        LayoutEdgeRoutingMetadata current = metadata[edgeId];
                        metadata[edgeId] = current with
                        {
                            IsPlanarAccepted = accepted,
                            IsResidual = !accepted,
                        };
                    }
                }
            }
        }

        void KeepAcceptedGeometryCompatible()
        {
            var anchorIds = graph.Anchors.Select(anchor => anchor.Id).ToArray();
            var anchorRects = anchorIds.ToDictionary(
                id => id,
                id =>
                {
                    GraphPoint at = positions[id];
                    GraphRect footprint = graph.Footprint(id);
                    return new GraphRect(
                        at.X + footprint.X,
                        at.Y + footprint.Y,
                        footprint.Width,
                        footprint.Height);
                },
                StringComparer.Ordinal);
            const float cellSize = 64f;
            var anchorIndex = new GraphSpatialIndex<(string Id, GraphRect Rect)>(cellSize);
            foreach ((string id, GraphRect rect) in anchorRects.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                anchorIndex.Add((id, rect), rect);
            var acceptedIndex = new GraphSpatialIndex<(string Source, string Target, GraphPoint A, GraphPoint B)>(cellSize);
            var groups = Enumerable.Range(0, graph.Edges.Count)
                .Where(edgeIndex =>
                {
                    string? edgeId = graph.Edges[edgeIndex].Id;
                    return !string.IsNullOrEmpty(edgeId)
                        && metadata[edgeId].IsPlanarAccepted
                        && !metadata[edgeId].IsSelfLoop;
                })
                .GroupBy(edgeIndex => ExactPair(graph.Edges[edgeIndex]))
                .OrderBy(group => group.Min())
                .ToArray();
            foreach (var group in groups)
            {
                int representative = group.Min();
                LayoutEdge edge = graph.Edges[representative];
                string source = edge.SourceId;
                string target = edge.TargetId;
                string sourceAnchor = graph.AnchorOf(source);
                string targetAnchor = graph.AnchorOf(target);
                GraphPoint a = Centre(PhysicalRect(source));
                GraphPoint b = Centre(PhysicalRect(target));
                GraphRect segmentBounds = Bounds(a, b);
                bool blocked = anchorIndex.QuerySparse(segmentBounds)
                    .Any(pair => pair.Id != sourceAnchor
                        && pair.Id != targetAnchor
                        && GraphGeometry.SegmentIntersectsRect(a, b, pair.Rect));
                bool intersects = acceptedIndex.QuerySparse(segmentBounds).Any(previous =>
                    previous.Source != source
                    && previous.Source != target
                    && previous.Target != source
                    && previous.Target != target
                    && GraphGeometry.IntersectSegments(previous.A, previous.B, a, b)
                        is not (SegmentIntersectionKind.None or SegmentIntersectionKind.SharedEndpoint));
                if (blocked || intersects)
                {
                    foreach (int edgeIndex in group)
                    {
                        string edgeId = graph.Edges[edgeIndex].Id!;
                        LayoutEdgeRoutingMetadata current = metadata[edgeId];
                        metadata[edgeId] = current with
                        {
                            IsPlanarAccepted = false,
                            IsResidual = true,
                        };
                    }
                    continue;
                }
                var acceptedSegment = (source, target, a, b);
                acceptedIndex.Add(acceptedSegment, segmentBounds);
            }

            static GraphRect Bounds(GraphPoint a, GraphPoint b) => new(
                MathF.Min(a.X, b.X),
                MathF.Min(a.Y, b.Y),
                MathF.Abs(b.X - a.X),
                MathF.Abs(b.Y - a.Y));
        }

        void NormalizeExactParallelGroups()
        {
            var exact = Enumerable.Range(0, graph.Edges.Count)
                .Where(edgeIndex => !string.IsNullOrEmpty(graph.Edges[edgeIndex].Id))
                .GroupBy(edgeIndex => ExactPair(graph.Edges[edgeIndex]))
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(edgeIndex => graph.Edges[edgeIndex].Id!)
                        .Order(StringComparer.Ordinal)
                        .ToArray());
            foreach (LayoutEdge edge in graph.Edges.Where(edge => !string.IsNullOrEmpty(edge.Id)))
            {
                string[] ids = exact[ExactPair(edge)];
                LayoutEdgeRoutingMetadata current = metadata[edge.Id!];
                metadata[edge.Id!] = current with
                {
                    ParallelEdgeIds = ids.Length > 1 ? ids : [],
                };
            }
        }

        void AssignPhysicalRotations()
        {
            LayoutEdge[] acceptedEdges = graph.Edges
                .Where(edge => !string.IsNullOrEmpty(edge.Id)
                    && metadata[edge.Id!].IsPlanarAccepted
                    && !metadata[edge.Id!].IsSelfLoop)
                .OrderBy(edge => edge.Id, StringComparer.Ordinal)
                .ToArray();
            if (acceptedEdges.Length == 0)
                return;

            string[] nodeIds = acceptedEdges
                .SelectMany(edge => new[] { edge.SourceId, edge.TargetId })
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            var nodeIndex = nodeIds
                .Select((id, index) => (id, index))
                .ToDictionary(item => item.id, item => item.index, StringComparer.Ordinal);
            var edgeByTopologyId = acceptedEdges
                .Select((edge, id) => (edge, id))
                .ToDictionary(item => item.id, item => item.edge);
            PlanarEmbeddingResult embedding = PlanarEmbedding.Compute(
                nodeIds.Length,
                acceptedEdges.Select((edge, id) => new PlanarEdge(
                    id,
                    nodeIndex[edge.SourceId],
                    nodeIndex[edge.TargetId],
                    2,
                    id)).ToArray());

            foreach (PlanarEdge residual in embedding.ResidualEdges)
            {
                IReadOnlyList<int> physical = embedding.ParallelEdgeIds.TryGetValue(residual.Id, out var copies)
                    ? copies
                    : [residual.Id];
                foreach (int topologyId in physical)
                {
                    string edgeId = edgeByTopologyId[topologyId].Id!;
                    LayoutEdgeRoutingMetadata current = metadata[edgeId];
                    metadata[edgeId] = current with
                    {
                        IsPlanarAccepted = false,
                        IsResidual = true,
                    };
                }
            }

            foreach ((int vertex, IReadOnlyList<int> representatives) in embedding.Rotation)
            {
                string node = nodeIds[vertex];
                var ordered = new List<LayoutEdge>();
                foreach (int representative in representatives)
                {
                    IReadOnlyList<int> physical = embedding.ParallelEdgeIds.TryGetValue(representative, out var copies)
                        ? copies
                        : [representative];
                    LayoutEdge[] group = physical
                        .Select(id => edgeByTopologyId[id])
                        .OrderBy(edge => edge.Id, StringComparer.Ordinal)
                        .ToArray();
                    LayoutEdge first = group[0];
                    string other = string.Equals(first.SourceId, node, StringComparison.Ordinal)
                        ? first.TargetId
                        : first.SourceId;
                    if (StringComparer.Ordinal.Compare(node, other) > 0)
                        Array.Reverse(group);
                    ordered.AddRange(group);
                }

                for (int order = 0; order < ordered.Count; order++)
                {
                    LayoutEdge edge = ordered[order];
                    string edgeId = edge.Id!;
                    LayoutEdgeRoutingMetadata current = metadata[edgeId];
                    if (string.Equals(edge.SourceId, node, StringComparison.Ordinal))
                    {
                        metadata[edgeId] = current with
                        {
                            SourceRotationIndex = order,
                            SourceRotationCount = ordered.Count,
                        };
                    }
                    else
                    {
                        metadata[edgeId] = current with
                        {
                            TargetRotationIndex = order,
                            TargetRotationCount = ordered.Count,
                        };
                    }
                }
            }
        }

        (string A, HandleSide? ASide, string B, HandleSide? BSide) ExactPair(LayoutEdge edge)
        {
            int endpointOrder = StringComparer.Ordinal.Compare(edge.SourceId, edge.TargetId);
            if (endpointOrder == 0)
                endpointOrder = Nullable.Compare(edge.SourceSide, edge.TargetSide);
            return endpointOrder <= 0
                ? (edge.SourceId, edge.SourceSide, edge.TargetId, edge.TargetSide)
                : (edge.TargetId, edge.TargetSide, edge.SourceId, edge.SourceSide);
        }

        GraphRect PhysicalRect(string id)
        {
            LayoutNode physical = graph[id];
            GraphPoint offset = default;
            LayoutNode current = physical;
            while (current.ParentId is { } parentId)
            {
                offset = new GraphPoint(offset.X + current.Offset.X, offset.Y + current.Offset.Y);
                current = graph[parentId];
            }
            GraphPoint anchor = positions[current.Id];
            GraphRect own = physical.OwnClearance;
            return new GraphRect(
                anchor.X + offset.X + own.X,
                anchor.Y + offset.Y + own.Y,
                own.Width,
                own.Height);
        }

        static GraphPoint Centre(GraphRect rect) => new(
            rect.X + (rect.Width / 2f),
            rect.Y + (rect.Height / 2f));

        void ApplyExpandedIsland(OrganicIsland island)
        {
            IReadOnlyList<int> edgeIndices = physicalEdgesByIsland[island.Id];
            var anchorIndices = edgeIndices
                .SelectMany(edgeIndex => new[]
                {
                    graph.IndexOf(graph.AnchorOf(graph.Edges[edgeIndex].SourceId)),
                    graph.IndexOf(graph.AnchorOf(graph.Edges[edgeIndex].TargetId)),
                })
                .Distinct()
                .OrderBy(node => node)
                .ToArray();
            var localOfAnchor = anchorIndices
                .Select((node, local) => (node, local))
                .ToDictionary(value => value.node, value => value.local);
            var topology = edgeIndices
                .Select(edgeIndex =>
                {
                    LayoutEdge edge = graph.Edges[edgeIndex];
                    int source = graph.IndexOf(graph.AnchorOf(edge.SourceId));
                    int target = graph.IndexOf(graph.AnchorOf(edge.TargetId));
                    return new PlanarEdge(
                        edgeIndex,
                        localOfAnchor[source],
                        localOfAnchor[target],
                        preferredPhysicalEdges.Contains(edgeIndex) ? 0 : 2,
                        edgeIndex);
                })
                .ToArray();
            var expanded = PlanarEmbedding.Compute(anchorIndices.Length, topology);
            ApplyExpanded(expanded.AcceptedEdges, accepted: true);
            ApplyExpanded(expanded.ResidualEdges, accepted: false);

            void ApplyExpanded(IReadOnlyList<PlanarEdge> representatives, bool accepted)
            {
                foreach (PlanarEdge representative in representatives)
                {
                    IReadOnlyList<int> physicalEdges = expanded.ParallelEdgeIds.TryGetValue(
                        representative.Id,
                        out var parallels)
                        ? parallels
                        : [representative.Id];
                    string[] routeIds = physicalEdges
                        .Select(edgeIndex => graph.Edges[edgeIndex].Id)
                        .Where(id => !string.IsNullOrEmpty(id))
                        .Cast<string>()
                        .Distinct(StringComparer.Ordinal)
                        .Order(StringComparer.Ordinal)
                        .ToArray();
                    foreach (string routeId in routeIds)
                    {
                        LayoutEdgeRoutingMetadata current = metadata[routeId];
                        metadata[routeId] = current with
                        {
                            IsPlanarAccepted = accepted,
                            IsResidual = !accepted,
                            ParallelEdgeIds = routeIds.Length > 1 ? routeIds : [],
                        };
                    }
                }
            }
        }
    }

    private static bool IsFiniteFootprint(GraphRect rect) =>
        float.IsFinite(rect.X)
        && float.IsFinite(rect.Y)
        && float.IsFinite(rect.Width)
        && float.IsFinite(rect.Height)
        && float.IsFinite(rect.Right)
        && float.IsFinite(rect.Bottom)
        && rect.Width >= 0f
        && rect.Height >= 0f;

    private static float Finite(float value)
    {
        if (!float.IsFinite(value))
            throw new OrganicLayoutDerivedGeometryException();
        return value;
    }

    private static GraphPoint FinitePoint(GraphPoint point)
    {
        Finite(point.X);
        Finite(point.Y);
        return point;
    }

    private static GraphRect FiniteRect(GraphRect rect)
    {
        if (!IsFiniteFootprint(rect))
            throw new OrganicLayoutDerivedGeometryException();
        return rect;
    }

    private static (float W, float H) FiniteSize((float W, float H) size)
    {
        if (!float.IsFinite(size.W) || !float.IsFinite(size.H) || size.W < 0f || size.H < 0f)
            throw new OrganicLayoutDerivedGeometryException();
        return size;
    }

    private static (float X, float Y) FinitePosition((float X, float Y) position)
    {
        Finite(position.X);
        Finite(position.Y);
        return position;
    }

    private static void EnsureFinite(IEnumerable<GraphPoint> points)
    {
        foreach (var point in points)
            FinitePoint(point);
    }

    private static void EnsureFinite(IEnumerable<(float X, float Y)> positions)
    {
        foreach (var position in positions)
            FinitePosition(position);
    }

    private static void EnsureFinite(LayoutMetrics metrics)
    {
        Finite(metrics.Width);
        Finite(metrics.Height);
        Finite(metrics.EdgeLength);
    }

    private static void EnsureFiniteResultGeometry(
        LayoutGraph graph,
        IReadOnlyDictionary<string, GraphPoint> positions)
    {
        foreach (var anchor in graph.Anchors)
        {
            if (!positions.TryGetValue(anchor.Id, out var at))
                continue;
            FinitePoint(at);
            var footprint = FiniteRect(graph.Footprint(anchor.Id));
            Finite(at.X + footprint.X);
            Finite(at.Y + footprint.Y);
            Finite(at.X + footprint.Right);
            Finite(at.Y + footprint.Bottom);
        }
    }

    private static LayoutResult RefusedDerivedBodyGeometry(int body) => LayoutResult.Refused(
        $"The organic body embedding could not satisfy exact clearance: "
        + $"body {body} has non-finite derived footprint geometry.");

    private static LayoutResult RefusedDerivedOrganicGeometry() => LayoutResult.Refused(
        "The organic body embedding could not satisfy exact clearance: "
        + "derived organic geometry is non-finite.");

    private sealed class OrganicLayoutDerivedGeometryException : Exception;

}
