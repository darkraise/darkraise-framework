namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>Consumer classification used to reserve a node for a specific organic body.</summary>
public enum OrganicLayoutHint
{
    Auto,
    Cascade,
    Ring,
    FanEast,
    FanFull,
    Residual,
}

/// <summary>
/// Structural ownership only. Body-local coordinates are emitted later by
/// <see cref="OrganicBodyTemplateFactory"/> after dedicated placement has produced them.
/// </summary>
internal enum OrganicBodyKind
{
    Declaration,
    Cascade,
    Ring,
    FanEast,
    FanFull,
    OrderedShared,
    Residual,
    Lone,
}

internal sealed record OrganicBody(int Id, OrganicBodyKind Kind, IReadOnlyList<int> NodeIndices, int Rank);

internal sealed record OrganicBodyEdge(int Id, int SourceBody, int TargetBody, IReadOnlyList<int> OriginalEdges, bool PreferredFlow);

internal sealed record OrganicIsland(int Id, IReadOnlyList<int> Bodies, IReadOnlyList<int> BodyEdges, int Rank);

internal sealed record OrganicDecomposition(
    IReadOnlyList<OrganicBody> Bodies,
    IReadOnlyList<OrganicBodyEdge> BodyEdges,
    IReadOnlyList<OrganicIsland> Islands,
    IReadOnlyList<int> BodyOfNode)
{
    /// <summary>The existing Organic placement projection, derived once with the public bodies.</summary>
    internal OrganicPlacementProjection? Placement { get; init; }

    /// <summary>
    /// Projects public node ownership onto the anchor-only physical graph. Attached presentation
    /// nodes remain owned by the body but never become duplicate physical vertices.
    /// </summary>
    internal OrganicPhysicalBodyProjection ProjectPhysical(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var byBody = Bodies.ToDictionary(body => body.Id, _ => new List<int>());
        var bodyOfPhysicalNode = new Dictionary<int, int>(graph.Anchors.Count);
        for (int physicalNode = 0; physicalNode < graph.Anchors.Count; physicalNode++)
        {
            int body = BodyOfNode[graph.IndexOf(graph.Anchors[physicalNode].Id)];
            byBody[body].Add(physicalNode);
            bodyOfPhysicalNode.Add(physicalNode, body);
        }
        return new OrganicPhysicalBodyProjection(
            byBody.OrderBy(pair => pair.Key).ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<int>)pair.Value.ToArray()),
            bodyOfPhysicalNode);
    }

    public bool Equals(OrganicDecomposition? other) => other is not null
        && Bodies.SequenceEqual(other.Bodies)
        && BodyEdges.SequenceEqual(other.BodyEdges)
        && Islands.SequenceEqual(other.Islands)
        && BodyOfNode.SequenceEqual(other.BodyOfNode);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var body in Bodies)
            hash.Add(body);
        foreach (var edge in BodyEdges)
            hash.Add(edge);
        foreach (var island in Islands)
            hash.Add(island);
        foreach (var body in BodyOfNode)
            hash.Add(body);
        return hash.ToHashCode();
    }
}

internal sealed record OrganicPhysicalBodyProjection(
    IReadOnlyDictionary<int, IReadOnlyList<int>> NodeIndicesByBody,
    IReadOnlyDictionary<int, int> BodyOfNode);

/// <summary>A body and its link-connected island as a group that later placement stages move rigidly.</summary>
public sealed record LayoutRigidGroup(int BodyId, int IslandId, IReadOnlyList<string> NodeIds);

internal sealed record OrganicPlacementProjection(
    List<int>[] Outgoing,
    List<int>[] Incoming,
    int[] HubOf,
    FanSpan[] SpanOf,
    IReadOnlyList<IReadOnlyList<int>> SpokesOf,
    IReadOnlyList<int> SpokeHubs,
    OrganicSubstructures.Condensation Condensed,
    IReadOnlyList<int> PublicBodyOfCondensed,
    IReadOnlyList<IReadOnlyList<int>> PlacementAnchorsByBody,
    IReadOnlyList<OrganicFlowGroup> FlowGroups);

/// <summary>Legacy cascade flow metadata expressed exclusively through public body ids.</summary>
internal sealed record OrganicFlowGroup(IReadOnlyList<int> BodyIds);

/// <summary>
/// Extracts the deterministic, source-independent structure that the organic placer treats as
/// rigid. Anchor order is the graph rank; node ids are only a stable secondary tiebreaker.
/// </summary>
internal static class OrganicDecomposer
{
    public static OrganicDecomposition Decompose(LayoutGraph graph, Func<string, OrganicLayoutHint> hintOf)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(hintOf);

        var anchors = graph.Anchors;
        int count = anchors.Count;
        var anchorIndex = anchors
            .Select((node, index) => (node.Id, index))
            .ToDictionary(value => value.Id, value => value.index, StringComparer.Ordinal);
        var outgoing = NewAdjacency(count);
        var incoming = NewAdjacency(count);

        for (int edgeIndex = 0; edgeIndex < graph.Edges.Count; edgeIndex++)
        {
            var edge = graph.Edges[edgeIndex];
            int source = anchorIndex[graph.AnchorOf(edge.SourceId)];
            int target = anchorIndex[graph.AnchorOf(edge.TargetId)];
            if (source == target)
                continue;
            Add(outgoing[source], target);
            Add(incoming[target], source);
        }

        foreach (var links in outgoing)
            links.Sort();
        foreach (var links in incoming)
            links.Sort();

        var hints = anchors.Select(anchor => hintOf(anchor.Id)).ToArray();
        var hubOf = OrganicSubstructures.Spokes(count, outgoing, incoming);
        var spokesOf = NewAdjacency(count);
        for (int node = 0; node < count; node++)
            if (hubOf[node] >= 0)
                spokesOf[hubOf[node]].Add(node);
        var spans = InferSpans(anchors, outgoing, spokesOf, hints);
        for (int hub = 0; hub < count; hub++)
        {
            if (spans[hub] != FanSpan.East)
                continue;
            foreach (int spoke in spokesOf[hub])
                hubOf[spoke] = -1;
            spokesOf[hub].Clear();
        }
        var spokeHubs = Enumerable.Range(0, count).Where(hub => spokesOf[hub].Count > 0).ToList();
        var core = Enumerable.Range(0, count).Where(node => hubOf[node] < 0).ToList();
        var loops = OrganicSubstructures.StronglyConnected(core, outgoing).Where(loop => loop.Count > 1).ToList();

        var assigned = new bool[count];
        var candidates = new List<Candidate>();

        // Rings own their strongly connected members before any fan or cascade can claim them.
        foreach (var ring in loops
                     .OrderBy(component => component.Min())
                     .ThenBy(component => anchors[component.Min()].Id, StringComparer.Ordinal))
        {
            AddCandidate(candidates, assigned, ring, OrganicBodyKind.Ring);
        }

        // Use the exact existing spoke classifier and span inference. East fans leave their
        // spokes in the cascade/core; only full fans own spokes as a dedicated body.
        for (int hub = 0; hub < count; hub++)
        {
            if (assigned[hub] || spans[hub] != FanSpan.Full)
                continue;

            var leaves = spokesOf[hub]
                .Where(node => !assigned[node])
                .ToList();
            if (leaves.Count == 0)
                continue;

            leaves.Insert(0, hub);
            AddCandidate(candidates, assigned, leaves, OrganicBodyKind.FanFull);
        }

        // Remaining nodes retain the original layout's ownership semantics: a node reached from
        // exactly one remaining source stays with that source; a shared node becomes residual.
        var remaining = Enumerable.Range(0, count).Where(node => !assigned[node]).ToList();
        var ownership = FindOwners(remaining, outgoing, incoming, Enumerable.Range(0, count).ToArray());

        // An ordered shared family with identical directed neighbours is one structural unit:
        // separating its members into residual quotient vertices makes a later order translation
        // capable of tearing the planar embedding. Freeze the family only after the cascade has
        // established its internal reading order. Private descendants stay with their source, and
        // constraint connectivity keeps unrelated twins independent.
        var orderedTwins = NewAdjacency(count);
        foreach (var constraint in graph.OrderConstraints)
        {
            int before = anchorIndex[graph.AnchorOf(constraint.BeforeId)];
            int after = anchorIndex[graph.AnchorOf(constraint.AfterId)];
            if (before == after || assigned[before] || assigned[after]
                || ownership.OwnerOf[before] >= 0 || ownership.OwnerOf[after] >= 0
                || !incoming[before].SequenceEqual(incoming[after])
                || !outgoing[before].SequenceEqual(outgoing[after]))
                continue;
            Add(orderedTwins[before], after);
            Add(orderedTwins[after], before);
        }
        var seenOrderedTwins = new bool[count];
        for (int start = 0; start < count; start++)
        {
            if (seenOrderedTwins[start] || orderedTwins[start].Count == 0)
                continue;
            var members = new List<int>();
            var queue = new Queue<int>();
            queue.Enqueue(start);
            seenOrderedTwins[start] = true;
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                members.Add(current);
                foreach (int next in orderedTwins[current])
                {
                    if (seenOrderedTwins[next])
                        continue;
                    seenOrderedTwins[next] = true;
                    queue.Enqueue(next);
                }
            }
            AddCandidate(
                candidates,
                assigned,
                members.OrderBy(node => node).ToArray(),
                OrganicBodyKind.OrderedShared);
        }

        var privateMembers = NewAdjacency(count);
        foreach (int node in remaining)
            if (ownership.OwnerOf[node] >= 0)
                privateMembers[ownership.OwnerOf[node]].Add(node);

        foreach (int source in ownership.Sources)
        {
            var members = privateMembers[source];
            if (members.Count == 0)
                continue;
            AddCandidate(candidates, assigned, members, members.Count == 1 ? OrganicBodyKind.Lone : OrganicBodyKind.Cascade);
        }

        foreach (int node in Enumerable.Range(0, count).Where(node => !assigned[node]).OrderBy(node => node))
            AddCandidate(candidates, assigned, [node], OrganicBodyKind.Residual);

        var ordered = candidates
            .OrderBy(candidate => candidate.Anchors[0])
            .ThenBy(candidate => anchors[candidate.Anchors[0]].Id, StringComparer.Ordinal)
            .ToList();
        var bodyOfAnchor = new int[count];
        var firstAnchorOfBody = new int[ordered.Count];
        var nodeIndices = new List<int>[ordered.Count];
        var bodies = new List<OrganicBody>(ordered.Count);
        for (int id = 0; id < ordered.Count; id++)
        {
            var candidate = ordered[id];
            firstAnchorOfBody[id] = candidate.Anchors[0];
            nodeIndices[id] = [];
            foreach (int anchor in candidate.Anchors)
                bodyOfAnchor[anchor] = id;
        }
        for (int node = 0; node < graph.Nodes.Count; node++)
        {
            int anchor = anchorIndex[graph.AnchorOf(graph.Nodes[node].Id)];
            nodeIndices[bodyOfAnchor[anchor]].Add(node);
        }
        for (int id = 0; id < ordered.Count; id++)
        {
            var candidate = ordered[id];
            bodies.Add(new OrganicBody(id, candidate.Kind, new OrganicList<int>(nodeIndices[id]), candidate.Anchors[0]));
        }

        var placement = BuildPlacementProjection(outgoing, incoming, hubOf, spans, spokesOf, spokeHubs, loops, bodyOfAnchor, ordered.Count);

        var groupedEdges = new Dictionary<(int Source, int Target), List<int>>();
        for (int edgeIndex = 0; edgeIndex < graph.Edges.Count; edgeIndex++)
        {
            var edge = graph.Edges[edgeIndex];
            int source = bodyOfAnchor[anchorIndex[graph.AnchorOf(edge.SourceId)]];
            int target = bodyOfAnchor[anchorIndex[graph.AnchorOf(edge.TargetId)]];
            if (source == target)
                continue;
            if (!groupedEdges.TryGetValue((source, target), out var originals))
                groupedEdges[(source, target)] = originals = [];
            originals.Add(edgeIndex);
        }

        var bodyEdges = groupedEdges
            .Select(pair => (pair.Key.Source, pair.Key.Target, OriginalEdges: pair.Value.OrderBy(index => index).ToList()))
            .OrderBy(edge => bodies[edge.Source].Rank)
            .ThenBy(edge => anchors[firstAnchorOfBody[edge.Source]].Id, StringComparer.Ordinal)
            .ThenBy(edge => bodies[edge.Target].Rank)
            .ThenBy(edge => anchors[firstAnchorOfBody[edge.Target]].Id, StringComparer.Ordinal)
            .ThenBy(edge => edge.OriginalEdges[0])
            .Select((edge, id) => new OrganicBodyEdge(
                id,
                edge.Source,
                edge.Target,
                new OrganicList<int>(edge.OriginalEdges),
                hints[firstAnchorOfBody[edge.Source]] == OrganicLayoutHint.FanEast))
            .ToList();

        var islandMembers = new List<int>[bodies.Count];
        for (int body = 0; body < bodies.Count; body++)
            islandMembers[body] = [];
        foreach (var edge in bodyEdges)
        {
            islandMembers[edge.SourceBody].Add(edge.TargetBody);
            islandMembers[edge.TargetBody].Add(edge.SourceBody);
        }

        var islandCandidates = new List<List<int>>();
        var islandOfBody = Enumerable.Repeat(-1, bodies.Count).ToArray();
        for (int root = 0; root < bodies.Count; root++)
        {
            if (islandOfBody[root] >= 0)
                continue;
            var members = new List<int>();
            var queue = new Queue<int>();
            queue.Enqueue(root);
            islandOfBody[root] = islandCandidates.Count;
            while (queue.Count > 0)
            {
                int body = queue.Dequeue();
                members.Add(body);
                foreach (int next in islandMembers[body].OrderBy(body => bodies[body].Rank).ThenBy(body => body))
                    if (islandOfBody[next] < 0)
                    {
                        islandOfBody[next] = islandCandidates.Count;
                        queue.Enqueue(next);
                    }
            }

            members.Sort((left, right) => CompareBodies(bodies[left], bodies[right], graph));
            islandCandidates.Add(members);
        }

        var orderedIslands = islandCandidates
            .OrderBy(members => bodies[members[0]].Rank)
            .ThenBy(members => bodies[members[0]].NodeIndices.Select(index => graph.Nodes[index].Id).First(), StringComparer.Ordinal)
            .ToList();
        var finalIslandOfBody = new int[bodies.Count];
        var edgesOfIsland = new List<int>[orderedIslands.Count];
        for (int island = 0; island < orderedIslands.Count; island++)
        {
            edgesOfIsland[island] = [];
            foreach (int body in orderedIslands[island])
                finalIslandOfBody[body] = island;
        }
        foreach (var edge in bodyEdges)
            edgesOfIsland[finalIslandOfBody[edge.SourceBody]].Add(edge.Id);
        var islands = orderedIslands
            .Select((members, id) => new OrganicIsland(
                id,
                new OrganicList<int>(members),
                new OrganicList<int>(edgesOfIsland[id]),
                bodies[members[0]].Rank))
            .ToList();

        var bodyOfNode = new int[graph.Nodes.Count];
        for (int index = 0; index < graph.Nodes.Count; index++)
            bodyOfNode[index] = bodyOfAnchor[anchorIndex[graph.AnchorOf(graph.Nodes[index].Id)]];

        return new OrganicDecomposition(
            new OrganicList<OrganicBody>(bodies),
            new OrganicList<OrganicBodyEdge>(bodyEdges),
            new OrganicList<OrganicIsland>(islands),
            new OrganicList<int>(bodyOfNode))
        {
            Placement = placement,
        };
    }

    private static FanSpan[] InferSpans(
        IReadOnlyList<LayoutNode> anchors,
        IReadOnlyList<List<int>> outgoing,
        IReadOnlyList<IReadOnlyList<int>> spokesOf,
        IReadOnlyList<OrganicLayoutHint> hints)
    {
        var spans = new FanSpan[anchors.Count];
        for (int hub = 0; hub < anchors.Count; hub++)
        {
            if (hints[hub] == OrganicLayoutHint.FanEast)
            {
                spans[hub] = FanSpan.East;
                continue;
            }
            if (hints[hub] == OrganicLayoutHint.FanFull)
            {
                spans[hub] = FanSpan.Full;
                continue;
            }
            if (hints[hub] != OrganicLayoutHint.Auto)
            {
                spans[hub] = FanSpan.East;
                continue;
            }

            bool leads = false;
            bool follows = false;
            foreach (int spoke in spokesOf[hub])
            {
                if (outgoing[hub].BinarySearch(spoke) >= 0)
                    leads = true;
                else
                    follows = true;
            }
            spans[hub] = leads && follows ? FanSpan.East : FanSpan.Full;
        }
        return spans;
    }

    private static OrganicPlacementProjection BuildPlacementProjection(
        List<int>[] outgoing,
        List<int>[] incoming,
        int[] hubOf,
        FanSpan[] spans,
        IReadOnlyList<IReadOnlyList<int>> spokesOf,
        IReadOnlyList<int> spokeHubs,
        IReadOnlyList<List<int>> loops,
        IReadOnlyList<int> publicBodyOfAnchor,
        int publicBodyCount)
    {
        var core = Enumerable.Range(0, hubOf.Length).Where(node => hubOf[node] < 0).ToList();
        var condensed = OrganicSubstructures.Condense(core, loops.ToList(), outgoing);
        var condensedIds = Enumerable.Range(0, condensed.Count).ToList();
        var ownership = FindOwners(condensedIds, condensed.Outgoing, condensed.Incoming, condensed.Rank);
        var privateMembers = NewAdjacency(condensed.Count);
        foreach (int node in condensedIds)
            if (ownership.OwnerOf[node] >= 0)
                privateMembers[ownership.OwnerOf[node]].Add(node);

        var publicBodyOfCondensed = new int[condensed.Count];
        var placementAnchorsByBody = NewAdjacency(publicBodyCount);
        for (int condensedNode = 0; condensedNode < condensed.Count; condensedNode++)
        {
            int publicBody = publicBodyOfAnchor[condensed.Members[condensedNode][0]];
            if (condensed.Members[condensedNode].Any(anchor => publicBodyOfAnchor[anchor] != publicBody))
                throw new InvalidOperationException("A condensed organic node spans multiple public bodies.");
            publicBodyOfCondensed[condensedNode] = publicBody;
            placementAnchorsByBody[publicBody].Add(condensedNode);
        }

        var rawFlowBodies = new List<List<int>>();
        foreach (int source in ownership.Sources)
        {
            var condensedNodes = privateMembers[source];
            rawFlowBodies.Add(condensedNodes
                .Select(node => publicBodyOfCondensed[node])
                .Distinct()
                .ToList());
        }
        foreach (int node in condensedIds.Where(node => ownership.OwnerOf[node] < 0))
        {
            rawFlowBodies.Add([publicBodyOfCondensed[node]]);
        }
        var flowGroups = MergeFlowsByPublicBody(rawFlowBodies);

        return new OrganicPlacementProjection(
            outgoing,
            incoming,
            hubOf,
            spans,
            spokesOf,
            new OrganicList<int>(spokeHubs),
            condensed,
            new OrganicList<int>(publicBodyOfCondensed),
            new OrganicList<IReadOnlyList<int>>(placementAnchorsByBody
                .Select(anchors => (IReadOnlyList<int>)new OrganicList<int>(anchors))
                .ToList()),
            new OrganicList<OrganicFlowGroup>(flowGroups));
    }

    /// <summary>
    /// The legacy condensed ownership pass can mention one public body from more than one flow.
    /// A placement flow must own complete public bodies, so join those flows before body expansion.
    /// Components retain their earliest legacy flow and body first-occurrence order.
    /// </summary>
    private static IReadOnlyList<OrganicFlowGroup> MergeFlowsByPublicBody(IReadOnlyList<List<int>> rawFlowBodies)
    {
        var parent = Enumerable.Range(0, rawFlowBodies.Count).ToArray();

        int Find(int flow)
        {
            while (parent[flow] != flow)
            {
                parent[flow] = parent[parent[flow]];
                flow = parent[flow];
            }
            return flow;
        }

        void Join(int left, int right)
        {
            left = Find(left);
            right = Find(right);
            if (left == right)
                return;
            if (left > right)
                (left, right) = (right, left);
            parent[right] = left;
        }

        var firstFlowOfBody = new Dictionary<int, int>();
        for (int flow = 0; flow < rawFlowBodies.Count; flow++)
            foreach (int body in rawFlowBodies[flow])
                if (firstFlowOfBody.TryGetValue(body, out int first))
                    Join(first, flow);
                else
                    firstFlowOfBody.Add(body, flow);

        var components = new Dictionary<int, List<int>>();
        for (int flow = 0; flow < rawFlowBodies.Count; flow++)
        {
            int root = Find(flow);
            if (!components.TryGetValue(root, out var flows))
                components[root] = flows = [];
            flows.Add(flow);
        }

        return components
            .OrderBy(component => component.Value[0])
            .Select(component =>
            {
                var bodies = new List<int>();
                var seen = new HashSet<int>();
                foreach (int flow in component.Value)
                    foreach (int body in rawFlowBodies[flow])
                        if (seen.Add(body))
                            bodies.Add(body);
                return new OrganicFlowGroup(new OrganicList<int>(bodies));
            })
            .ToList();
    }

    private static (int[] OwnerOf, IReadOnlyList<int> Sources) FindOwners(
        IReadOnlyList<int> nodes,
        IReadOnlyList<List<int>> outgoing,
        IReadOnlyList<List<int>> incoming,
        IReadOnlyList<int> rank)
    {
        const int Unseen = -1;
        const int Shared = -2;
        var active = new bool[outgoing.Count];
        foreach (int node in nodes)
            active[node] = true;
        var ownerOf = Enumerable.Repeat(Unseen, outgoing.Count).ToArray();
        var inDegree = new int[outgoing.Count];
        var ready = new SortedSet<(int Rank, int Node)>();
        var sources = new List<int>();
        foreach (int node in nodes)
        {
            inDegree[node] = incoming[node].Count(parent => active[parent]);
            if (inDegree[node] == 0)
            {
                ownerOf[node] = node;
                ready.Add((rank[node], node));
                sources.Add(node);
            }
        }

        while (ready.Count > 0)
        {
            var current = ready.Min;
            ready.Remove(current);
            foreach (int next in outgoing[current.Node])
            {
                if (!active[next])
                    continue;
                ownerOf[next] = ownerOf[next] == Unseen || ownerOf[next] == ownerOf[current.Node]
                    ? ownerOf[current.Node]
                    : Shared;
                if (--inDegree[next] == 0)
                    ready.Add((rank[next], next));
            }
        }

        return (ownerOf, sources);
    }

    private static List<int>[] NewAdjacency(int count) => Enumerable.Range(0, count).Select(_ => new List<int>()).ToArray();

    private static void Add(List<int> list, int value)
    {
        if (!list.Contains(value))
            list.Add(value);
    }

    private static void AddCandidate(List<Candidate> candidates, bool[] assigned, IReadOnlyList<int> anchors, OrganicBodyKind kind)
    {
        var members = anchors.Where(anchor => !assigned[anchor]).Distinct().OrderBy(anchor => anchor).ToList();
        if (members.Count == 0)
            return;
        foreach (int member in members)
            assigned[member] = true;
        candidates.Add(new Candidate(kind, members));
    }

    private static int CompareBodies(OrganicBody left, OrganicBody right, LayoutGraph graph)
    {
        int byRank = left.Rank.CompareTo(right.Rank);
        return byRank != 0
            ? byRank
            : StringComparer.Ordinal.Compare(graph.Nodes[left.NodeIndices[0]].Id, graph.Nodes[right.NodeIndices[0]].Id);
    }

    private sealed record Candidate(OrganicBodyKind Kind, IReadOnlyList<int> Anchors);

    private sealed class OrganicList<T>(IReadOnlyList<T> values) : IReadOnlyList<T>, IEquatable<OrganicList<T>>
    {
        private readonly T[] _values = values.ToArray();

        public int Count => _values.Length;

        public T this[int index] => _values[index];

        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_values).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _values.GetEnumerator();

        public bool Equals(OrganicList<T>? other) => other is not null && _values.SequenceEqual(other._values);

        public override bool Equals(object? obj) => obj is IReadOnlyList<T> values && _values.SequenceEqual(values);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var value in _values)
                hash.Add(value);
            return hash.ToHashCode();
        }
    }

}
