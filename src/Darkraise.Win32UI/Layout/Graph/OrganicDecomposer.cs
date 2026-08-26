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

internal enum OrganicBodyKind
{
    Declaration,
    Cascade,
    Ring,
    FanEast,
    FanFull,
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
    IReadOnlyList<int> BodyOfNode);

/// <summary>A body and its link-connected island as a group that later placement stages move rigidly.</summary>
public sealed record LayoutRigidGroup(int BodyId, int IslandId, IReadOnlyList<string> NodeIds);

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

        var assigned = new bool[count];
        var candidates = new List<Candidate>();

        // Rings own their strongly connected members before any fan or cascade can claim them.
        foreach (var ring in OrganicSubstructures.StronglyConnected(Enumerable.Range(0, count).ToList(), outgoing)
                     .Where(component => component.Count > 1)
                     .OrderBy(component => component.Min())
                     .ThenBy(component => anchors[component.Min()].Id, StringComparer.Ordinal))
        {
            AddCandidate(candidates, assigned, ring, OrganicBodyKind.Ring);
        }

        // A requested fan owns its hub and its unclaimed leaf neighbours. Hints are deliberately
        // generic: consumer semantics decide whether the fan is full or flow-facing.
        for (int hub = 0; hub < count; hub++)
        {
            OrganicLayoutHint hint = hintOf(anchors[hub].Id);
            if (assigned[hub] || hint is not (OrganicLayoutHint.FanEast or OrganicLayoutHint.FanFull))
                continue;

            var leaves = outgoing[hub].Concat(incoming[hub])
                .Distinct()
                .Where(node => !assigned[node] && Degree(node, outgoing, incoming) == 1)
                .OrderBy(node => node)
                .ToList();
            if (leaves.Count == 0)
                continue;

            leaves.Insert(0, hub);
            AddCandidate(candidates, assigned, leaves, hint == OrganicLayoutHint.FanEast ? OrganicBodyKind.FanEast : OrganicBodyKind.FanFull);
        }

        // Remaining nodes retain the original layout's ownership semantics: a node reached from
        // exactly one remaining source stays with that source; a shared node becomes residual.
        var remaining = Enumerable.Range(0, count).Where(node => !assigned[node]).ToList();
        var sources = remaining.Where(node => incoming[node].All(parent => assigned[parent])).OrderBy(node => node).ToList();
        var owners = new int[count];
        var ownerOf = Enumerable.Repeat(-1, count).ToArray();
        foreach (int source in sources)
        {
            var seen = new bool[count];
            var stack = new Stack<int>();
            stack.Push(source);
            while (stack.Count > 0)
            {
                int node = stack.Pop();
                if (assigned[node] || seen[node])
                    continue;
                seen[node] = true;
                owners[node]++;
                ownerOf[node] = source;
                foreach (int next in outgoing[node].OrderByDescending(node => node))
                    if (!assigned[next])
                        stack.Push(next);
            }
        }

        foreach (int source in sources)
        {
            var members = remaining.Where(node => owners[node] == 1 && ownerOf[node] == source).OrderBy(node => node).ToList();
            if (members.Count == 0)
                continue;
            AddCandidate(candidates, assigned, members, members.Count == 1 ? OrganicBodyKind.Lone : OrganicBodyKind.Cascade);
        }

        foreach (int node in Enumerable.Range(0, count).Where(node => !assigned[node]).OrderBy(node => node))
            AddCandidate(candidates, assigned, [node], OrganicBodyKind.Residual);

        var nodeIndex = graph.Nodes.Select((node, index) => (node.Id, index))
            .ToDictionary(value => value.Id, value => value.index, StringComparer.Ordinal);
        var ordered = candidates
            .Select(candidate => candidate.Expand(graph, anchors, nodeIndex))
            .OrderBy(candidate => candidate.Rank)
            .ThenBy(candidate => candidate.StableId, StringComparer.Ordinal)
            .ToList();
        var bodyOfAnchor = new int[count];
        var bodies = new List<OrganicBody>(ordered.Count);
        for (int id = 0; id < ordered.Count; id++)
        {
            var candidate = ordered[id];
            foreach (int anchor in candidate.Anchors)
                bodyOfAnchor[anchor] = id;
            bodies.Add(new OrganicBody(id, candidate.Kind, new OrganicList<int>(candidate.NodeIndices), candidate.Rank));
        }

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
            .ThenBy(edge => bodies[edge.Source].NodeIndices.Select(index => graph.Nodes[index].Id).First(), StringComparer.Ordinal)
            .ThenBy(edge => bodies[edge.Target].Rank)
            .ThenBy(edge => bodies[edge.Target].NodeIndices.Select(index => graph.Nodes[index].Id).First(), StringComparer.Ordinal)
            .ThenBy(edge => edge.OriginalEdges[0])
            .Select((edge, id) => new OrganicBodyEdge(
                id,
                edge.Source,
                edge.Target,
                new OrganicList<int>(edge.OriginalEdges),
                hintOf(anchors[bodyOfAnchor.FirstIndexOf(edge.Source)].Id) == OrganicLayoutHint.FanEast))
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
        var visited = new bool[bodies.Count];
        for (int root = 0; root < bodies.Count; root++)
        {
            if (visited[root])
                continue;
            var members = new List<int>();
            var queue = new Queue<int>();
            queue.Enqueue(root);
            visited[root] = true;
            while (queue.Count > 0)
            {
                int body = queue.Dequeue();
                members.Add(body);
                foreach (int next in islandMembers[body].OrderBy(body => bodies[body].Rank).ThenBy(body => body))
                    if (!visited[next])
                    {
                        visited[next] = true;
                        queue.Enqueue(next);
                    }
            }

            members.Sort((left, right) => CompareBodies(bodies[left], bodies[right], graph));
            islandCandidates.Add(members);
        }

        var islands = islandCandidates
            .OrderBy(members => bodies[members[0]].Rank)
            .ThenBy(members => bodies[members[0]].NodeIndices.Select(index => graph.Nodes[index].Id).First(), StringComparer.Ordinal)
            .Select((members, id) => new OrganicIsland(
                id,
                new OrganicList<int>(members),
                new OrganicList<int>(bodyEdges.Where(edge => members.Contains(edge.SourceBody) && members.Contains(edge.TargetBody)).Select(edge => edge.Id).ToList()),
                bodies[members[0]].Rank))
            .ToList();

        var bodyOfNode = new int[graph.Nodes.Count];
        for (int index = 0; index < graph.Nodes.Count; index++)
            bodyOfNode[index] = bodyOfAnchor[anchorIndex[graph.AnchorOf(graph.Nodes[index].Id)]];

        return new OrganicDecomposition(
            new OrganicList<OrganicBody>(bodies),
            new OrganicList<OrganicBodyEdge>(bodyEdges),
            new OrganicList<OrganicIsland>(islands),
            new OrganicList<int>(bodyOfNode));
    }

    private static List<int>[] NewAdjacency(int count) => Enumerable.Range(0, count).Select(_ => new List<int>()).ToArray();

    private static void Add(List<int> list, int value)
    {
        if (!list.Contains(value))
            list.Add(value);
    }

    private static int Degree(int node, IReadOnlyList<List<int>> outgoing, IReadOnlyList<List<int>> incoming) => outgoing[node].Concat(incoming[node]).Distinct().Count();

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

    private sealed record Candidate(OrganicBodyKind Kind, IReadOnlyList<int> Anchors)
    {
        public int Rank { get; private init; }

        public string StableId { get; private init; } = string.Empty;

        public IReadOnlyList<int> NodeIndices { get; private init; } = [];

        public Candidate Expand(LayoutGraph graph, IReadOnlyList<LayoutNode> anchors, IReadOnlyDictionary<string, int> nodeIndex)
        {
            var nodeIndices = graph.Nodes
                .Select((node, index) => (node, index))
                .Where(value => Anchors.Contains(nodeIndex[graph.AnchorOf(value.node.Id)]))
                .Select(value => value.index)
                .OrderBy(index => index)
                .ToList();
            return this with
            {
                Rank = NodeIndices.Count == 0 ? nodeIndices[0] : Anchors.Min(),
                StableId = nodeIndices.Select(index => graph.Nodes[index].Id).First(),
                NodeIndices = nodeIndices,
            };
        }
    }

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

    private static int FirstIndexOf(this IReadOnlyList<int> bodyOfAnchor, int body) => bodyOfAnchor.Select((value, index) => (value, index)).First(value => value.value == body).index;
}
