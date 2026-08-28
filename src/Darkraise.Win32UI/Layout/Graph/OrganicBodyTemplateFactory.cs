namespace Darkraise.Win32UI.Layout.Graph;

using System.Collections;
using System.Collections.ObjectModel;
using Darkraise.Win32UI.Controls;

/// <summary>Freezes dedicated local geometry without placing a body.</summary>
internal static class OrganicBodyTemplateFactory
{
    internal static IReadOnlyList<OrganicBodyTemplate> Build(
        LayoutGraph graph,
        OrganicDecomposition decomposition,
        IReadOnlyDictionary<int, GraphPoint> dedicatedLocalPositions,
        OrganicPhysicalEmbeddingResult embedding)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(decomposition);
        ArgumentNullException.ThrowIfNull(dedicatedLocalPositions);
        ArgumentNullException.ThrowIfNull(embedding);

        PlanarEdge[] physical = embedding.AcceptedEdges.Concat(embedding.ResidualEdges)
            .OrderBy(edge => edge.Id).ToArray();
        HashSet<int> acceptedIds = embedding.InternalAcceptedEdgeIds.ToHashSet();
        HashSet<int> residualIds = embedding.InternalResidualEdgeIds.ToHashSet();
        OrganicPhysicalBodyProjection projection = decomposition.ProjectPhysical(graph);
        var anchorIndex = graph.Anchors.Select((anchor, index) => (anchor.Id, index))
            .ToDictionary(item => item.Id, item => item.index, StringComparer.Ordinal);
        var templates = new List<OrganicBodyTemplate>(decomposition.Bodies.Count);

        foreach (OrganicBody body in decomposition.Bodies.OrderBy(body => body.Id))
        {
            bool fixedReference = body.Kind is OrganicBodyKind.Declaration
                or OrganicBodyKind.Cascade or OrganicBodyKind.Ring
                or OrganicBodyKind.FanEast or OrganicBodyKind.FanFull;
            int[] nodes = fixedReference
                ? projection.NodeIndicesByBody[body.Id].ToArray()
                : projection.NodeIndicesByBody[body.Id]
                    .OrderBy(node => embedding.SeedPositions[node].Y)
                    .ThenBy(node => embedding.SeedPositions[node].X)
                    .ThenBy(node => node)
                    .ToArray();
            HashSet<int> members = nodes.ToHashSet();
            IReadOnlyDictionary<int, GraphPoint> local = LocalPositions(
                body, nodes, fixedReference, dedicatedLocalPositions);
            var incidents = physical
                .Where(edge => members.Contains(edge.A) != members.Contains(edge.B))
                .SelectMany(edge =>
                {
                    int member = members.Contains(edge.A) ? edge.A : edge.B;
                    IReadOnlyList<int> copies = embedding.ParallelEdgeIds.TryGetValue(edge.Id, out var ids)
                        ? ids
                        : [edge.Id];
                    return copies.Select(edgeId => new OrganicIncidentPreference(
                        edgeId,
                        member,
                        FreezeList(fixedReference
                            ? BoundarySides(member, nodes, local)
                            : [OrganicTemplateSide.Any])));
                })
                .OrderBy(item => item.EdgeId)
                .ThenBy(item => item.MemberNode)
                .ToArray();
            var precedence = graph.OrderConstraints
                .Select(constraint => new OrganicPhysicalPrecedence(
                    anchorIndex[graph.AnchorOf(constraint.BeforeId)],
                    anchorIndex[graph.AnchorOf(constraint.AfterId)]))
                .Where(item => members.Contains(item.BeforeNode) && members.Contains(item.AfterNode))
                .OrderBy(item => item.BeforeNode)
                .ThenBy(item => item.AfterNode)
                .ToArray();

            templates.Add(new OrganicBodyTemplate(
                body.Id,
                body.Kind,
                fixedReference ? OrganicBodyTemplatePolicy.FixedReference : OrganicBodyTemplatePolicy.EmbeddingDerived,
                FreezeList(nodes),
                local,
                FreezeList([new OrganicTemplateOrientation(0, false)]),
                FreezeList(incidents),
                FreezeList(physical.Where(edge => acceptedIds.Contains(edge.Id)
                    && members.Contains(edge.A) && members.Contains(edge.B)).Select(edge => edge.Id)),
                FreezeList(physical.Where(edge => residualIds.Contains(edge.Id)
                    && members.Contains(edge.A) && members.Contains(edge.B)).Select(edge => edge.Id)),
                FreezeList(precedence)));
        }
        return FreezeList(templates);
    }

    private static IReadOnlyDictionary<int, GraphPoint> LocalPositions(
        OrganicBody body,
        IReadOnlyList<int> nodes,
        bool fixedReference,
        IReadOnlyDictionary<int, GraphPoint> dedicated)
    {
        if (!fixedReference)
            return body.Kind == OrganicBodyKind.Lone && nodes.Count == 1
                ? FreezeDictionary([new KeyValuePair<int, GraphPoint>(nodes[0], default)])
                : FreezeDictionary<int, GraphPoint>([]);
        if (nodes.Any(node => !dedicated.ContainsKey(node)))
            throw new ArgumentException(
                $"Dedicated local geometry is missing body {body.Id} members.", nameof(dedicated));
        float minX = nodes.Min(node => dedicated[node].X);
        float minY = nodes.Min(node => dedicated[node].Y);
        return FreezeDictionary(nodes.Select(node => new KeyValuePair<int, GraphPoint>(
            node, new GraphPoint(dedicated[node].X - minX, dedicated[node].Y - minY))));
    }

    private static IReadOnlyList<OrganicTemplateSide> BoundarySides(
        int member,
        IReadOnlyList<int> nodes,
        IReadOnlyDictionary<int, GraphPoint> local)
    {
        float minX = nodes.Min(node => local[node].X);
        float maxX = nodes.Max(node => local[node].X);
        float minY = nodes.Min(node => local[node].Y);
        float maxY = nodes.Max(node => local[node].Y);
        GraphPoint at = local[member];
        var sides = new List<OrganicTemplateSide>(2);
        if (at.Y == minY) sides.Add(OrganicTemplateSide.Top);
        if (at.X == maxX) sides.Add(OrganicTemplateSide.Right);
        if (at.Y == maxY) sides.Add(OrganicTemplateSide.Bottom);
        if (at.X == minX) sides.Add(OrganicTemplateSide.Left);
        return sides.Count == 0 ? [OrganicTemplateSide.Any] : sides;
    }

    internal static IReadOnlyList<T> FreezeList<T>(IEnumerable<T> values) => new StructuralList<T>(values);
    internal static IReadOnlyDictionary<TKey, TValue> FreezeDictionary<TKey, TValue>(
        IEnumerable<KeyValuePair<TKey, TValue>> values) where TKey : notnull =>
        new StructuralDictionary<TKey, TValue>(values);

    private sealed class StructuralList<T>(IEnumerable<T> values) : IReadOnlyList<T>
    {
        private readonly T[] _values = values.ToArray();
        public int Count => _values.Length;
        public T this[int index] => _values[index];
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_values).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public override bool Equals(object? obj) => obj is IEnumerable<T> other && _values.SequenceEqual(other);
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (T value in _values) hash.Add(value);
            return hash.ToHashCode();
        }
    }

    private sealed class StructuralDictionary<TKey, TValue>(IEnumerable<KeyValuePair<TKey, TValue>> values)
        : IReadOnlyDictionary<TKey, TValue> where TKey : notnull
    {
        private readonly KeyValuePair<TKey, TValue>[] _ordered = values.ToArray();
        private readonly ReadOnlyDictionary<TKey, TValue> _map = new(values.ToDictionary());
        public int Count => _ordered.Length;
        public IEnumerable<TKey> Keys => _ordered.Select(pair => pair.Key);
        public IEnumerable<TValue> Values => _ordered.Select(pair => pair.Value);
        public TValue this[TKey key] => _map[key];
        public bool ContainsKey(TKey key) => _map.ContainsKey(key);
        public bool TryGetValue(TKey key, out TValue value) => _map.TryGetValue(key, out value!);
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() =>
            ((IEnumerable<KeyValuePair<TKey, TValue>>)_ordered).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public override bool Equals(object? obj) => obj is IReadOnlyDictionary<TKey, TValue> other
            && _ordered.Length == other.Count
            && _ordered.All(pair => other.TryGetValue(pair.Key, out TValue? value)
                && EqualityComparer<TValue>.Default.Equals(pair.Value, value));
        public override int GetHashCode()
        {
            int hash = 0;
            foreach (var pair in _ordered)
                hash ^= HashCode.Combine(pair.Key, pair.Value);
            return hash;
        }
    }
}
