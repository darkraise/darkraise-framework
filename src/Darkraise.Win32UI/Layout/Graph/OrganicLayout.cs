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
/// and Tree callers. Deterministic: no randomness, ids always in list order.
/// </summary>
public sealed class OrganicLayout : IGraphLayout
{
    public OrganicLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        try
        {
            return ComputeCore(graph);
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
        if (graph.OrderConstraints.Count > 0)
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
                    int beforeBody = decomposition.BodyOfNode[graph.IndexOf(constraint.BeforeId)];
                    int afterBody = decomposition.BodyOfNode[graph.IndexOf(constraint.AfterId)];
                    float required = potential[beforeBody]
                        + provisional[constraint.BeforeId].Y - provisional[constraint.AfterId].Y
                        + (1f / 16f);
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
                        int afterCard = index[constraint.AfterId];
                        var before = provisional[constraint.BeforeId];
                        var after = provisional[constraint.AfterId];
                        float requiredY = before.Y + (1f / 16f);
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
                return after.Y > before.Y || (after.Y == before.Y && after.X > before.X);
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
            return LayoutResult.Refused($"Rigid order correction violates the organic embedding: {finalFailure}");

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
            EdgeRouting = CreateEdgeRoutingMetadata(graph, decomposition, embeddingByIsland),
        };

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

    private static IReadOnlyDictionary<string, LayoutEdgeRoutingMetadata> CreateEdgeRoutingMetadata(
        LayoutGraph graph,
        OrganicDecomposition decomposition,
        IReadOnlyDictionary<int, PlanarEmbeddingResult> embeddingByIsland)
    {
        var metadata = new SortedDictionary<string, LayoutEdgeRoutingMetadata>(StringComparer.Ordinal);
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
                SemanticPriority: graph.Edges.Count - edgeIndex);
        }

        foreach (var island in decomposition.Islands)
        {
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

        return metadata;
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
