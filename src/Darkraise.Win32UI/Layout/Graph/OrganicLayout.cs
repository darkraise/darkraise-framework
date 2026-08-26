namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The organic layout of one island. Spokes sit out the placement and go on a circle round their
/// hub afterwards; every loop is condensed to one node; what is left is cut into rigid bodies —
/// each source's private descendants as one tree body drawn by the cascade, every card that two
/// sources reach standing alone — and a single body is the whole drawing while several are placed
/// by the force simulation over their boxes, then separated rigidly. Inside a body, loops open as
/// rings in the slot the cascade gave them, spokes go on their hubs' fans and the slack between
/// the fans is gathered before the body is measured; at the island level the tightening pass
/// moves bodies as units; the float order repair runs last and reports through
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
        (float W, float H) SizeOf(int i) => (w[i], h[i]);

        // Without a consumer's rule, a hub whose spokes all lead the same way is a star and fans
        // all round; a hub with spokes on both sides of the flow — the middle of a chain — has
        // them cascade, or a chain of three would stand on end.
        var hubOf = OrganicSubstructures.Spokes(n, outgoing, incoming);
        var spanOf = new FanSpan[n];
        for (int hub = 0; hub < n; hub++)
        {
            if (Options.FanOf is not null)
            {
                spanOf[hub] = hintById[anchors[hub].Id] == OrganicLayoutHint.FanEast ? FanSpan.East : FanSpan.Full;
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
        (float W, float H) FootprintC(int node) =>
            condensed.Members[node].Count == 1
                ? Footprint(condensed.Members[node][0])
                : OrganicSimulation.RingBox(OrganicSubstructures.RingOrder(condensed.Members[node], outgoing), Footprint, columnGap, rowGap, spring);
        var pinnedC = condensedIds.Where(node => condensed.Members[node].Any(m => constrained[m])).ToHashSet();
        float channels = Options.EdgeStyle == LayoutEdgeStyle.Orthogonal ? Options.EdgeSpacing : 0f;

        // The bodies: every source's private descendants form a tree body; a node two sources
        // reach stands alone. A ring or a hub is a leaf block inside the body that owns it.
        var sources = condensedIds.Where(node => condensed.Incoming[node].Count == 0).ToList();
        var owners = new int[condensed.Count];
        var ownerOf = new int[condensed.Count];
        Array.Fill(ownerOf, -1);
        foreach (int source in sources)
        {
            var seen = new HashSet<int>();
            var stack = new Stack<int>([source]);
            while (stack.Count > 0)
            {
                int node = stack.Pop();
                if (!seen.Add(node))
                    continue;
                owners[node]++;
                ownerOf[node] = source;
                foreach (int next in condensed.Outgoing[node])
                    stack.Push(next);
            }
        }

        var bodyOf = new int[condensed.Count];
        var bodies = new List<List<int>>();
        foreach (int source in sources)
        {
            var members = condensedIds.Where(node => owners[node] == 1 && ownerOf[node] == source).ToList();
            foreach (int node in members)
                bodyOf[node] = bodies.Count;
            bodies.Add(members);
        }

        foreach (int node in condensedIds.Where(node => owners[node] != 1))
        {
            bodyOf[node] = bodies.Count;
            bodies.Add([node]);
        }

        // Each body laid on its own: the cascade over its condensed nodes, its rings opened, its
        // hubs' spokes placed, the slack between its fans gathered — all in the body's own
        // coordinates — then measured. Every card, spokes included, belongs to exactly one body.
        var relative = new Dictionary<int, (float X, float Y)>(n);
        var bodyBox = new (float W, float H)[bodies.Count];
        var bodyCards = new List<int>[bodies.Count];
        for (int b = 0; b < bodies.Count; b++)
        {
            var members = bodies[b];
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
            // body's hubs take their spokes here.
            var hubOfB = new int[n];
            Array.Fill(hubOfB, -1);
            foreach (int hub in local.Keys.ToList())
            {
                if (fans[hub] is null)
                    continue;
                var (fw, fh) = Footprint(hub);
                var (hw, hh) = SizeOf(hub);
                local[hub] = (local[hub].X + ((fw - hw) / 2f), local[hub].Y + ((fh - hh) / 2f));
                var group = new List<int> { hub };
                for (int i = 0; i < n; i++)
                {
                    if (hubOf[i] != hub)
                        continue;
                    hubOfB[i] = hub;
                    group.Add(i);
                }

                units.Add(group);
            }

            OrganicSimulation.PlaceSpokes(local, hubOfB, fans, outgoing, incoming, constrained, rank, SizeOf, Span);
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
            float maxX = local.Max(p => p.Value.X + SizeOf(p.Key).W);
            float maxY = local.Max(p => p.Value.Y + SizeOf(p.Key).H);
            foreach (var (card, at) in local)
                relative[card] = (at.X - minX, at.Y - minY);
            bodyBox[b] = (maxX - minX, maxY - minY);
            bodyCards[b] = local.Keys.OrderBy(card => card).ToList();
        }

        // One body is the drawing; several are placed by the springs between them, then pushed
        // apart rigidly. The springs attach at the linked cards (a ring at its box), resting two
        // gaps apart edge to edge — the clearance the gather keeps. A spring from a flow source
        // keeps its target to the right; one from a world card pulls in any direction.
        // Repulsion is between the bodies' cards, so a planet can sit in the free sector of a
        // star's fan. The spokes were placed before the other bodies existed, so once the bodies
        // are placed they go round their hubs again with every neighbour known, the cards are
        // pushed apart, the bodies are measured again and placed again.
        var bodyIds = Enumerable.Range(0, bodies.Count).ToList();
        var bodyRank = bodies.Select(members => members.Min(m => condensed.Rank[m])).ToArray();
        var placed = new Dictionary<int, (float X, float Y)>(n);
        float restGap = 2f * columnGap;
        float bodyRepulsion = OrganicSimulation.RepulsionPerSpringCubed * restGap * restGap * restGap;

        (float X, float Y, float W, float H) Attach(int node)
        {
            var cards = condensed.Members[node];
            float left = cards.Min(c => relative[c].X);
            float top = cards.Min(c => relative[c].Y);
            float right = cards.Max(c => relative[c].X + SizeOf(c).W);
            float bottom = cards.Max(c => relative[c].Y + SizeOf(c).H);
            var box = bodyBox[bodyOf[node]];
            return (((left + right) / 2f) - (box.W / 2f), ((top + bottom) / 2f) - (box.H / 2f), right - left, bottom - top);
        }

        IReadOnlyList<OrganicSimulation.BodyCard> CardsOf(int b)
        {
            var box = bodyBox[b];
            return bodyCards[b].Select(card => new OrganicSimulation.BodyCard(relative[card].X - (box.W / 2f), relative[card].Y - (box.H / 2f), SizeOf(card).W, SizeOf(card).H)).ToList();
        }

        Dictionary<int, (float X, float Y)>? lastBodyAt = null;
        void PlaceBodies()
        {
            Dictionary<int, (float X, float Y)> bodyAt;
            if (bodies.Count == 1)
            {
                bodyAt = new Dictionary<int, (float X, float Y)> { [0] = (0f, 0f) };
            }
            else
            {
                var springs = new List<OrganicSimulation.BodySpring>();
                foreach (int node in condensedIds)
                {
                    foreach (int target in condensed.Outgoing[node])
                    {
                        if (bodyOf[node] == bodyOf[target])
                            continue;
                        var a = Attach(node);
                        var b = Attach(target);
                        // A flow source — a card of a kind that fans east, at its body's right edge —
                        // keeps its target to its right, so shared operations stack right of the
                        // conditions that share them; a world card (a group to its planet, a planet to
                        // its star) pulls in any direction, as the reference draws those.
                        bool flow = Span(condensed.Members[node][0]) == FanSpan.East && a.X + (a.W / 2f) + columnGap >= bodyBox[bodyOf[node]].W / 2f;
                        springs.Add(new OrganicSimulation.BodySpring(bodyOf[node], bodyOf[target], a.X, a.Y, a.W, a.H, b.X, b.Y, b.W, b.H, flow));
                    }
                }

                bodyAt = OrganicSimulation.SimulateBodies(bodyIds, springs, bodyRank, b => bodyBox[b], restGap, bodyRepulsion, CardsOf, lastBodyAt);
                OrganicSimulation.Separate(bodyAt, bodyRank, b => bodyBox[b], columnGap, rowGap);
            }

            lastBodyAt = bodyAt;
            placed.Clear();
            for (int b = 0; b < bodies.Count; b++)
                foreach (int card in bodyCards[b])
                    placed[card] = (bodyAt[b].X + relative[card].X, bodyAt[b].Y + relative[card].Y);
        }

        // The bodies measured again round their re-placed spokes; the next round starts from
        // where each body now stands, so the sectors the spokes left free keep facing their
        // neighbours.
        void Remeasure()
        {
            var at = new Dictionary<int, (float X, float Y)>(bodies.Count);
            for (int b = 0; b < bodies.Count; b++)
            {
                var cards = bodyCards[b];
                float minX = cards.Min(c => placed[c].X);
                float minY = cards.Min(c => placed[c].Y);
                float maxX = cards.Max(c => placed[c].X + SizeOf(c).W);
                float maxY = cards.Max(c => placed[c].Y + SizeOf(c).H);
                foreach (int c in cards)
                    relative[c] = (placed[c].X - minX, placed[c].Y - minY);
                bodyBox[b] = (maxX - minX, maxY - minY);
                at[b] = (minX, minY);
            }

            lastBodyAt = at;
        }

        PlaceBodies();
        if (bodies.Count > 1)
        {
            OrganicSimulation.PlaceSpokes(placed, hubOf, fans, outgoing, incoming, constrained, rank, SizeOf, Span);
            OrganicSimulation.Separate(placed, rank, SizeOf, columnGap, rowGap);
            Remeasure();
            PlaceBodies();
        }

        // Every body is a unit the tightening pass moves as one.
        var clusters = bodyCards.Select(cards => new List<int>(cards)).ToList();

        // No gather between bodies: its slide to the left would flatten what the springs placed
        // into a row; the tightening pass moves a body only where its links get shorter.
        float minXAll = placed.Values.Min(p => p.X);
        float minYAll = placed.Values.Min(p => p.Y);
        foreach (int i in Enumerable.Range(0, n))
            placed[i] = (placed[i].X - minXAll, placed[i].Y - minYAll);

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

        var islandOfBody = decomposition.Islands
            .SelectMany(island => island.Bodies.Select(body => (Body: body, Island: island.Id)))
            .ToDictionary(value => value.Body, value => value.Island);
        var rigidGroups = decomposition.Bodies
            .Select(body => new LayoutRigidGroup(
                body.Id,
                islandOfBody[body.Id],
                body.NodeIndices.Select(index => graph.Nodes[index].Id).ToArray()))
            .ToArray();
        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired, true, Options.EdgeStyle))
        {
            RigidGroups = rigidGroups,
        };
    }
}
