namespace Darkraise.Win32UI.Layout.Graph;

using System.Collections.ObjectModel;
using System.Globalization;
using Darkraise.Win32UI.Controls;

internal sealed record OrganicPhysicalEmbeddingCounters(
    int PlanarityCalls,
    long PlanarityVertexInputs,
    long PlanarityEdgeInputs,
    int SeedVertices,
    int SeedEdges
);

internal sealed record OrganicRejectedEdgeCertificate(int EdgeId, int AcceptedPrefixCount);

internal sealed record OrganicPhysicalEmbeddingResult(
    IReadOnlyList<PlanarEdge> AcceptedEdges,
    IReadOnlyList<PlanarEdge> ResidualEdges,
    IReadOnlyDictionary<int, IReadOnlyList<int>> Rotation,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces,
    IReadOnlyDictionary<int, GraphPoint> SeedPositions,
    IReadOnlyDictionary<int, int> BodyOfNode,
    IReadOnlyList<int> InternalAcceptedEdgeIds,
    IReadOnlyList<int> InternalResidualEdgeIds,
    IReadOnlyDictionary<int, IReadOnlyList<int>> ParallelEdgeIds,
    IReadOnlyList<int> SelfLoopEdgeIds,
    OrganicPhysicalEmbeddingCounters Counters,
    IReadOnlyList<OrganicRejectedEdgeCertificate> RejectionCertificates
);

internal static class OrganicPhysicalEmbedding
{
    internal static OrganicPhysicalEmbeddingResult Build(
        int nodeCount,
        IReadOnlyList<PlanarEdge> physicalEdges,
        IReadOnlyList<int> stableNodeRank,
        IReadOnlyDictionary<int, int> bodyOfNode
    )
    {
        ValidateInputs(nodeCount, physicalEdges, stableNodeRank, bodyOfNode);

        var orderedInput = physicalEdges
            .OrderBy(edge => edge.Id)
            .ThenBy(edge => Math.Min(edge.A, edge.B))
            .ThenBy(edge => Math.Max(edge.A, edge.B))
            .ToArray();
        var selfLoopIds = orderedInput.Where(edge => edge.A == edge.B).Select(edge => edge.Id).ToArray();
        var parallel = new SortedDictionary<int, IReadOnlyList<int>>();
        var representatives = new List<PlanarEdge>();
        foreach (
            var group in orderedInput
                .Where(edge => edge.A != edge.B)
                .GroupBy(edge => (A: Math.Min(edge.A, edge.B), B: Math.Max(edge.A, edge.B)))
                .OrderBy(group => group.Key.A)
                .ThenBy(group => group.Key.B)
        )
        {
            var copies = group.OrderBy(edge => edge.Id).ToArray();
            var representative = copies[0] with { A = group.Key.A, B = group.Key.B };
            representatives.Add(representative);
            if (copies.Length > 1)
                parallel.Add(representative.Id, FreezeList(copies.Select(edge => edge.Id)));
        }

        var decisionOrder = representatives
            .OrderBy(edge => edge.ReferencePriority)
            .ThenBy(edge => edge.FlowRank)
            .ThenBy(edge => edge.Id)
            .ThenBy(edge => Math.Min(edge.A, edge.B))
            .ThenBy(edge => Math.Max(edge.A, edge.B))
            .ToArray();

        int planarityCalls = 0;
        long planarityVertexInputs = 0;
        long planarityEdgeInputs = 0;
        IReadOnlyDictionary<int, IReadOnlyList<int>>? Exact(IReadOnlyList<PlanarEdge> edges)
        {
            planarityCalls++;
            planarityVertexInputs += nodeCount;
            planarityEdgeInputs += edges.Count;
            return PlanarEmbedding.TryComputeExactSimple(nodeCount, edges);
        }

        var fullRotation = Exact(decisionOrder);
        PlanarEdge[] accepted;
        PlanarEdge[] residual;
        OrganicRejectedEdgeCertificate[] certificates;
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation;
        if (fullRotation is not null)
        {
            accepted = decisionOrder;
            residual = [];
            certificates = [];
            rotation = fullRotation;
        }
        else
        {
            var acceptedBuilder = new List<PlanarEdge>();
            var residualBuilder = new List<PlanarEdge>();
            var certificateBuilder = new List<OrganicRejectedEdgeCertificate>();
            foreach (var edge in decisionOrder)
            {
                var trial = acceptedBuilder.Append(edge).ToArray();
                if (Exact(trial) is not null)
                {
                    acceptedBuilder.Add(edge);
                }
                else
                {
                    residualBuilder.Add(edge);
                    certificateBuilder.Add(new(edge.Id, acceptedBuilder.Count));
                }
            }

            accepted = acceptedBuilder.ToArray();
            residual = residualBuilder.ToArray();
            certificates = certificateBuilder.ToArray();
            rotation =
                Exact(accepted)
                ?? throw BackboneFailure(
                    bodyOfNode.Values,
                    Enumerable.Range(0, nodeCount),
                    accepted.Select(edge => edge.Id),
                    "The accepted physical edge set has no exact planar embedding."
                );
        }

        var frozenRotation = FreezeRotation(nodeCount, accepted, rotation, bodyOfNode);
        var seed = PlanarGridSeed.Place(nodeCount, accepted, frozenRotation, stableNodeRank);
        ValidateSeed(nodeCount, accepted, bodyOfNode, seed);

        var internalAccepted = accepted.Where(edge => bodyOfNode[edge.A] == bodyOfNode[edge.B]).Select(edge => edge.Id).ToArray();
        var internalResidual = residual.Where(edge => bodyOfNode[edge.A] == bodyOfNode[edge.B]).Select(edge => edge.Id).ToArray();
        var counters = new OrganicPhysicalEmbeddingCounters(
            planarityCalls,
            planarityVertexInputs,
            planarityEdgeInputs,
            nodeCount,
            accepted.Length
        );

        return new(
            FreezeList(accepted),
            FreezeList(residual),
            frozenRotation,
            FreezeList(seed.ProtectedFaces.Select(face => (IReadOnlyList<int>)FreezeList(face))),
            FreezeDictionary(seed.Positions.OrderBy(pair => pair.Key)),
            FreezeDictionary(bodyOfNode.OrderBy(pair => pair.Key)),
            FreezeList(internalAccepted),
            FreezeList(internalResidual),
            FreezeDictionary(parallel),
            FreezeList(selfLoopIds),
            counters,
            FreezeList(certificates)
        );
    }

    private static void ValidateInputs(
        int nodeCount,
        IReadOnlyList<PlanarEdge> physicalEdges,
        IReadOnlyList<int> stableNodeRank,
        IReadOnlyDictionary<int, int> bodyOfNode
    )
    {
        if (nodeCount < 0)
            throw new ArgumentOutOfRangeException(nameof(nodeCount), nodeCount, "Node count cannot be negative.");
        ArgumentNullException.ThrowIfNull(physicalEdges);
        ArgumentNullException.ThrowIfNull(stableNodeRank);
        ArgumentNullException.ThrowIfNull(bodyOfNode);
        if (stableNodeRank.Count != nodeCount)
            throw new ArgumentException($"Rank must contain exactly {nodeCount} entries.", nameof(stableNodeRank));
        if (bodyOfNode.Count != nodeCount || Enumerable.Range(0, nodeCount).Any(node => !bodyOfNode.ContainsKey(node)))
            throw new ArgumentException("Body membership must contain exactly one entry for every node.", nameof(bodyOfNode));

        var duplicateIds = physicalEdges
            .GroupBy(edge => edge.Id)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .OrderBy(id => id)
            .ToArray();
        if (duplicateIds.Length > 0)
            throw new ArgumentException(
                $"Edge ids must be unique. Duplicate ids: {string.Join(", ", duplicateIds)}.",
                nameof(physicalEdges)
            );
        foreach (var edge in physicalEdges)
            if ((uint)edge.A >= (uint)nodeCount || (uint)edge.B >= (uint)nodeCount)
                throw new ArgumentOutOfRangeException(
                    nameof(physicalEdges),
                    $"Edge {edge.Id} has endpoint ({edge.A}, {edge.B}) outside [0, {nodeCount})."
                );
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<int>> FreezeRotation(
        int nodeCount,
        IReadOnlyList<PlanarEdge> accepted,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation,
        IReadOnlyDictionary<int, int> bodyOfNode
    )
    {
        var byNode = new SortedDictionary<int, IReadOnlyList<int>>();
        var acceptedById = accepted.ToDictionary(edge => edge.Id);
        for (int node = 0; node < nodeCount; node++)
        {
            if (!rotation.TryGetValue(node, out var around) || around is null)
                throw BackboneFailure([bodyOfNode[node]], [node], [], $"Physical rotation is missing node {node}.");
            var ids = around.ToArray();
            RotateToSmallest(ids);
            byNode.Add(node, FreezeList(ids));
        }

        foreach (var edge in accepted)
        {
            bool sourceOnce = byNode[edge.A].Count(id => id == edge.Id) == 1;
            bool targetOnce = byNode[edge.B].Count(id => id == edge.Id) == 1;
            if (!sourceOnce || !targetOnce)
                throw BackboneFailure(
                    [bodyOfNode[edge.A], bodyOfNode[edge.B]],
                    [edge.A, edge.B],
                    [edge.Id],
                    $"Physical rotation does not contain edge {edge.Id} exactly once at both endpoints."
                );
        }
        foreach (var pair in byNode)
        foreach (int edgeId in pair.Value)
            if (!acceptedById.TryGetValue(edgeId, out var edge) || (edge.A != pair.Key && edge.B != pair.Key))
                throw BackboneFailure(
                    [bodyOfNode[pair.Key]],
                    [pair.Key],
                    [edgeId],
                    $"Physical rotation at node {pair.Key} contains invalid edge {edgeId}."
                );

        return FreezeDictionary(byNode);
    }

    private static void ValidateSeed(
        int nodeCount,
        IReadOnlyList<PlanarEdge> accepted,
        IReadOnlyDictionary<int, int> bodyOfNode,
        PlanarSeedResult seed
    )
    {
        for (int node = 0; node < nodeCount; node++)
        {
            if (!seed.Positions.TryGetValue(node, out var point) || !float.IsFinite(point.X) || !float.IsFinite(point.Y))
                throw BackboneFailure(
                    [bodyOfNode[node]],
                    [node],
                    accepted.Where(edge => edge.A == node || edge.B == node).Select(edge => edge.Id),
                    $"Physical seed is missing a finite position for node {node}."
                );
        }
    }

    private static OrganicPlacementException BackboneFailure(
        IEnumerable<int> bodyIds,
        IEnumerable<int> nodeIds,
        IEnumerable<int> edgeIds,
        string message
    ) =>
        new(
            OrganicPlacementStage.PhysicalBackbone,
            bodyIds.Select(Invariant),
            nodeIds.Select(Invariant),
            edgeIds.Select(Invariant),
            message
        );

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void RotateToSmallest(int[] values)
    {
        if (values.Length < 2)
            return;
        int start = 0;
        for (int index = 1; index < values.Length; index++)
            if (values[index] < values[start])
                start = index;
        if (start == 0)
            return;
        var rotated = values.Skip(start).Concat(values.Take(start)).ToArray();
        rotated.CopyTo(values, 0);
    }

    private static IReadOnlyList<T> FreezeList<T>(IEnumerable<T> values) => Array.AsReadOnly(values.ToArray());

    private static IReadOnlyDictionary<TKey, TValue> FreezeDictionary<TKey, TValue>(
        IEnumerable<KeyValuePair<TKey, TValue>> values
    )
        where TKey : notnull => new ReadOnlyDictionary<TKey, TValue>(values.ToDictionary(pair => pair.Key, pair => pair.Value));
}
