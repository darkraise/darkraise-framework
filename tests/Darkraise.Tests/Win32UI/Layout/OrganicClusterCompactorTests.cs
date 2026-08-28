namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;
using Xunit.Abstractions;

public class OrganicClusterCompactorTests(ITestOutputHelper output)
{
    [Fact]
    public void NearCollinearClusterCompactsNoWorseThanIndependentWitness()
    {
        OrganicClusterPlacementInput input = Input(
            content: Rectangles(3, -1f, -1f, 2f, 2f),
            clearance: Rectangles(3, -2f, -2f, 4f, 4f),
            bodyOfNode: Bodies(0, 1, 2),
            seed: Positions((0, 0f, 0f), (1, 2048f, 1f / 32f), (2, 4096f, 0f)),
            accepted: [new PlanarEdge(0, 0, 1), new PlanarEdge(1, 1, 2)],
            rotation: Rotation(RotationEntry(0, 0), RotationEntry(1, 0, 1), RotationEntry(2, 1)));
        IReadOnlyDictionary<int, GraphPoint> witness = Positions(
            (0, 0f, 0f), (1, 8f, 1f / 16f), (2, 16f, 0f));

        OrganicClusterValidationDiagnostics witnessDiagnostics = OrganicClusterCompactor.Validate(input, witness);
        Assert.True(witnessDiagnostics.IsValid, witnessDiagnostics.Failure);
        Assert.True(BoundingArea(input, input.SeedPositions) > BoundingArea(input, witness));
        Assert.True(AcceptedLength(input, input.SeedPositions) > AcceptedLength(input, witness));

        OrganicClusterPlacementResult actual = OrganicClusterCompactor.Compact(input);

        Assert.True(OrganicClusterCompactor.Validate(input, actual.NodePositions).IsValid);
        Assert.True(BoundingArea(input, actual.NodePositions) <= BoundingArea(input, witness),
            $"actual area {BoundingArea(input, actual.NodePositions)}, witness {BoundingArea(input, witness)}; "
            + string.Join(';', actual.NodePositions.OrderBy(pair => pair.Key)));
        Assert.True(AcceptedLength(input, actual.NodePositions) <= AcceptedLength(input, witness),
            $"actual length {AcceptedLength(input, actual.NodePositions)}, witness {AcceptedLength(input, witness)}");
    }

    [Fact]
    public void ValidationSeparatelySortsContentAndFootprintPairs()
    {
        OrganicClusterPlacementInput input = Input(
            content:
            [
                new GraphRect(-1f, -1f, 2f, 2f),
                new GraphRect(-1f, -1f, 2f, 2f),
                new GraphRect(10f, 10f, 1f, 1f),
            ],
            clearance: Rectangles(3, -2f, -2f, 4f, 4f),
            bodyOfNode: Bodies(0, 1, 2),
            seed: Positions((0, 0f, 0f), (1, 1f, 0f), (2, 2f, 0f)));

        OrganicClusterValidationDiagnostics result = OrganicClusterCompactor.Validate(input, input.SeedPositions);

        Assert.False(result.IsValid);
        Assert.Equal([(0, 1)], result.ContentNodePairs);
        Assert.Equal([(0, 1), (0, 2), (1, 2)], result.FootprintPairs);
        Assert.Empty(result.EdgeNodePairs);
        Assert.Empty(result.EdgePairs);
    }

    [Fact]
    public void AcceptedAndResidualDirectSegmentsBothReportForeignNodeContacts()
    {
        OrganicClusterPlacementInput input = Input(
            content: Rectangles(5, -0.5f, -0.5f, 1f, 1f),
            clearance: Rectangles(5, -0.5f, -0.5f, 1f, 1f),
            bodyOfNode: Bodies(0, 1, 2, 3, 4),
            seed: Positions((0, -10f, 0f), (1, 10f, 0f), (2, 0f, 0f), (3, 0f, -10f), (4, 0f, 10f)),
            accepted: [new PlanarEdge(9, 0, 1)],
            residual: [new PlanarEdge(4, 3, 4)],
            rotation: Rotation(
                RotationEntry(0, 9), RotationEntry(1, 9), RotationEntry(2),
                RotationEntry(3), RotationEntry(4)));

        OrganicClusterValidationDiagnostics result = OrganicClusterCompactor.Validate(input, input.SeedPositions);

        Assert.False(result.IsValid);
        Assert.Equal([(4, 2), (9, 2)], result.EdgeNodePairs);
        Assert.Empty(result.EdgePairs);
    }

    [Fact]
    public void AcceptedCrossingAndCollinearOverlapAreSortedByStableEdgeId()
    {
        OrganicClusterPlacementInput input = Input(
            content: Rectangles(6, 100f, 100f, 0f, 0f),
            clearance: Rectangles(6, 100f, 100f, 0f, 0f),
            bodyOfNode: Bodies(0, 1, 2, 3, 4, 5),
            seed: Positions(
                (0, -10f, 0f), (1, 10f, 0f),
                (2, 0f, -10f), (3, 0f, 10f),
                (4, -5f, 0f), (5, 15f, 0f)),
            accepted: [new PlanarEdge(20, 0, 1), new PlanarEdge(3, 2, 3), new PlanarEdge(11, 4, 5)],
            rotation: Rotation(
                RotationEntry(0, 20), RotationEntry(1, 20), RotationEntry(2, 3),
                RotationEntry(3, 3), RotationEntry(4, 11), RotationEntry(5, 11)));

        OrganicClusterValidationDiagnostics result = OrganicClusterCompactor.Validate(input, input.SeedPositions);

        Assert.False(result.IsValid);
        Assert.Equal([(3, 11), (3, 20), (11, 20)], result.EdgePairs);
    }

    [Fact]
    public void ValidationRejectsProtectedFaceReversal()
    {
        OrganicClusterPlacementInput input = TriangleInput();
        var reversed = Positions((0, 0f, 0f), (1, 0f, 10f), (2, 10f, 0f));

        OrganicClusterValidationDiagnostics result = OrganicClusterCompactor.Validate(input, reversed);

        Assert.False(result.IsValid);
        Assert.Contains("face", result.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidationRejectsSemanticPrecedenceInversion()
    {
        OrganicClusterPlacementInput input = TriangleInput();
        var inverted = Positions((0, 10f, 10f), (1, 0f, 10f), (2, 0f, 20f));

        OrganicClusterValidationDiagnostics result = OrganicClusterCompactor.Validate(input, inverted);

        Assert.False(result.IsValid);
        Assert.Contains("precedence", result.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidationRejectsCyclicRotationReversal()
    {
        OrganicClusterPlacementInput input = Input(
            content: Rectangles(4, 0f, 0f, 0f, 0f),
            clearance: Rectangles(4, 0f, 0f, 0f, 0f),
            bodyOfNode: Bodies(0, 1, 2, 3),
            seed: Positions((0, 0f, 0f), (1, 10f, 0f), (2, 0f, -10f), (3, -10f, 0f)),
            accepted: [new PlanarEdge(1, 0, 1), new PlanarEdge(2, 0, 2), new PlanarEdge(3, 0, 3)],
            rotation: Rotation(
                RotationEntry(0, 2, 1, 3), RotationEntry(1, 1),
                RotationEntry(2, 2), RotationEntry(3, 3)));
        var reversed = Positions((0, 0f, 0f), (1, 10f, 0f), (2, 0f, 10f), (3, -10f, 0f));

        OrganicClusterValidationDiagnostics result = OrganicClusterCompactor.Validate(input, reversed);

        Assert.False(result.IsValid);
        Assert.Contains("rotation", result.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidationRejectsSplitRigidTemplateAndClosedBodyBlock()
    {
        OrganicClusterPlacementInput input = Input(
            content: Rectangles(4, 0f, 0f, 0f, 0f),
            clearance: Rectangles(4, 0f, 0f, 0f, 0f),
            bodyOfNode: Bodies(10, 10, 20, 30),
            seed: Positions((0, 0f, 0f), (1, 2f, 0f), (2, 20f, 0f), (3, 30f, 0f)),
            closedBlocks: [[10, 20]]);
        var split = Positions((0, 1f, 0f), (1, 4f, 0f), (2, 22f, 0f), (3, 30f, 0f));

        OrganicClusterValidationDiagnostics result = OrganicClusterCompactor.Validate(input, split);

        Assert.False(result.IsValid);
        Assert.Contains("rigid body 10", result.Failure, StringComparison.Ordinal);
        Assert.Contains("closed block 10,20", result.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public void ExtremeBinary32CandidateRejectsSplitRigidTranslation()
    {
        IReadOnlyDictionary<int, GraphPoint> current =
            Positions((0, 0f, 0f), (1, 16777216f, 0f));

        bool accepted = OrganicClusterCompactor.TryMovedPositions(
            current, [0, 1], 1f / 16f, 0f, out Dictionary<int, GraphPoint> moved);

        Assert.False(accepted);
        Assert.Empty(moved);
    }

    [Fact]
    public void CompactNeverAcceptsAcceptedOrResidualEdgeNodeContacts()
    {
        OrganicClusterPlacementInput input = Input(
            content: Rectangles(5, -1f, -1f, 2f, 2f),
            clearance: Rectangles(5, -2f, -2f, 4f, 4f),
            bodyOfNode: Bodies(0, 1, 2, 3, 4),
            seed: Positions((0, -64f, -16f), (1, 64f, -16f), (2, 0f, 24f), (3, -64f, 64f), (4, 64f, 64f)),
            accepted: [new PlanarEdge(0, 0, 1)],
            residual: [new PlanarEdge(1, 3, 4)],
            rotation: Rotation(
                RotationEntry(0, 0), RotationEntry(1, 0), RotationEntry(2),
                RotationEntry(3), RotationEntry(4)));

        OrganicClusterPlacementResult result = OrganicClusterCompactor.Compact(input);
        OrganicClusterValidationDiagnostics diagnostics = OrganicClusterCompactor.Validate(input, result.NodePositions);

        Assert.True(diagnostics.IsValid, diagnostics.Failure);
        Assert.Empty(diagnostics.EdgeNodePairs);
    }

    [Fact]
    public void ReversedInputHistoryProducesBitIdenticalPositionsAndCounters()
    {
        OrganicClusterPlacementInput forward = TriangleInput();
        OrganicClusterPlacementInput reversed = forward with
        {
            BodyOfNode = forward.BodyOfNode.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value),
            SeedPositions = forward.SeedPositions.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value),
            AcceptedEdges = forward.AcceptedEdges.Reverse().Select(edge => edge with { A = edge.B, B = edge.A }).ToArray(),
            Rotation = forward.Rotation.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value),
            ProtectedFaces = forward.ProtectedFaces.Reverse().Select(face => (IReadOnlyList<int>)face.ToArray()).ToArray(),
            Precedence = forward.Precedence.Reverse().ToArray(),
            ClosedBodyBlocks = forward.ClosedBodyBlocks.Reverse().ToArray(),
        };

        OrganicClusterPlacementResult first = OrganicClusterCompactor.Compact(forward);
        OrganicClusterPlacementResult second = OrganicClusterCompactor.Compact(reversed);

        Assert.Equal(first.Counters, second.Counters);
        Assert.Equal(
            first.NodePositions.OrderBy(pair => pair.Key).Select(Bits),
            second.NodePositions.OrderBy(pair => pair.Key).Select(Bits));
    }

    [Fact]
    public void DeterministicAabbIndexUpdatesMovedEntriesWithoutLeavingStaleBounds()
    {
        var index = new DeterministicAabbIndex<int>(
        [
            new(0, 0, new(0d, 0d, 1d, 1d)),
            new(1, 1, new(100d, 100d, 101d, 101d)),
        ]);

        index.Update([new(0, 0, new(200d, 200d, 201d, 201d))]);

        Assert.Empty(index.Query(new(0d, 0d, 1d, 1d)));
        Assert.Equal([0], index.Query(new(200d, 200d, 201d, 201d)).Select(entry => entry.Value));
        Assert.Equal([1], index.Query(new(100d, 100d, 101d, 101d)).Select(entry => entry.Value));
    }

    [Theory]
    [InlineData(256)]
    [InlineData(512)]
    [InlineData(1024)]
    public void IndexedSparseGrowthIsBoundedByReportedLocalCandidates(int count)
    {
        OrganicClusterPlacementInput input = SparseChain(count);

        OrganicClusterPlacementResult result = OrganicClusterCompactor.Compact(input);

        output.WriteLine(
            $"nodes={count} scales={result.Counters.Scales} candidates={result.Counters.CandidateMoves} "
            + $"spatial={result.Counters.SpatialCandidates} exact={result.Counters.ExactProbes}");

        Assert.True(OrganicClusterCompactor.Validate(input, result.NodePositions).IsValid);
        Assert.InRange(result.Counters.Scales, 1, 278);
        Assert.True(result.Counters.SpatialCandidates <= count * 96,
            $"spatial candidates {result.Counters.SpatialCandidates} for {count} nodes");
        Assert.True(result.Counters.ExactProbes <= count * 192,
            $"exact probes {result.Counters.ExactProbes} for {count} nodes");
    }

    [Fact]
    public void InvalidSeedRefusesClusteredCompactionWithSortedOffenders()
    {
        OrganicClusterPlacementInput input = Input(
            content: Rectangles(2, -2f, -2f, 4f, 4f),
            clearance: Rectangles(2, -2f, -2f, 4f, 4f),
            bodyOfNode: Bodies(8, 3),
            seed: Positions((0, 0f, 0f), (1, 0f, 0f)));

        OrganicPlacementException error = Assert.Throws<OrganicPlacementException>(
            () => OrganicClusterCompactor.Compact(input));

        Assert.Equal(OrganicPlacementStage.ClusteredCompaction, error.Stage);
        Assert.Equal(["3", "8"], error.BodyIds);
        Assert.Equal(["0", "1"], error.NodeIds);
    }

    private static OrganicClusterPlacementInput TriangleInput()
    {
        IReadOnlyDictionary<int, GraphPoint> seed = Positions((0, 0f, 0f), (1, 10f, 0f), (2, 0f, 10f));
        return Input(
            content: Rectangles(3, -0.5f, -0.5f, 1f, 1f),
            clearance: Rectangles(3, -0.5f, -0.5f, 1f, 1f),
            bodyOfNode: Bodies(0, 1, 2),
            seed: seed,
            accepted: [new PlanarEdge(0, 0, 1), new PlanarEdge(1, 1, 2), new PlanarEdge(2, 2, 0)],
            rotation: Rotation(
                RotationEntry(0, 0, 2), RotationEntry(1, 1, 0), RotationEntry(2, 2, 1)),
            protectedFaces: [[0, 1, 2]],
            precedence: [new OrganicPhysicalPrecedence(0, 1)]);
    }

    private static OrganicClusterPlacementInput SparseChain(int count)
    {
        var positions = Enumerable.Range(0, count)
            .ToDictionary(node => node, node => new GraphPoint(node * 16f, (node & 1) * 8f));
        PlanarEdge[] edges = Enumerable.Range(0, count - 1)
            .Select(id => new PlanarEdge(id, id, id + 1)).ToArray();
        var rotation = Enumerable.Range(0, count).ToDictionary(
            node => node,
            node => (IReadOnlyList<int>)edges.Where(edge => edge.A == node || edge.B == node)
                .Select(edge => edge.Id).ToArray());
        return Input(
            content: Rectangles(count, -1f, -1f, 2f, 2f),
            clearance: Rectangles(count, -2f, -2f, 4f, 4f),
            bodyOfNode: Enumerable.Range(0, count)
                .ToDictionary(node => node, node => node < count / 2 ? 0 : 1),
            seed: positions,
            accepted: edges,
            rotation: rotation);
    }

    private static OrganicClusterPlacementInput Input(
        IReadOnlyList<GraphRect> content,
        IReadOnlyList<GraphRect> clearance,
        IReadOnlyDictionary<int, int> bodyOfNode,
        IReadOnlyDictionary<int, GraphPoint> seed,
        IReadOnlyList<PlanarEdge>? accepted = null,
        IReadOnlyList<PlanarEdge>? residual = null,
        IReadOnlyDictionary<int, IReadOnlyList<int>>? rotation = null,
        IReadOnlyList<IReadOnlyList<int>>? protectedFaces = null,
        IReadOnlyList<OrganicPhysicalPrecedence>? precedence = null,
        IReadOnlyList<IReadOnlyList<int>>? closedBlocks = null) => new(
            content,
            clearance,
            bodyOfNode,
            seed,
            accepted ?? [],
            residual ?? [],
            rotation ?? Enumerable.Range(0, content.Count)
                .ToDictionary(node => node, _ => (IReadOnlyList<int>)[]),
            protectedFaces ?? [],
            precedence ?? [],
            closedBlocks ?? [],
            0f);

    private static GraphRect[] Rectangles(int count, float x, float y, float width, float height) =>
        Enumerable.Repeat(new GraphRect(x, y, width, height), count).ToArray();

    private static IReadOnlyDictionary<int, int> Bodies(params int[] bodyIds) =>
        bodyIds.Select((body, node) => (node, body)).ToDictionary(pair => pair.node, pair => pair.body);

    private static IReadOnlyDictionary<int, GraphPoint> Positions(params (int Node, float X, float Y)[] values) =>
        values.ToDictionary(value => value.Node, value => new GraphPoint(value.X, value.Y));

    private static IReadOnlyDictionary<int, IReadOnlyList<int>> Rotation(
        params (int Node, int[] Edges)[] entries) =>
        entries.ToDictionary(entry => entry.Node, entry => (IReadOnlyList<int>)entry.Edges);

    private static (int Node, int[] Edges) RotationEntry(int node, params int[] edges) => (node, edges);

    private static double BoundingArea(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        double left = double.PositiveInfinity;
        double top = double.PositiveInfinity;
        double right = double.NegativeInfinity;
        double bottom = double.NegativeInfinity;
        for (int node = 0; node < input.NodeClearance.Count; node++)
        {
            GraphRect rect = input.NodeClearance[node];
            GraphPoint point = positions[node];
            double x = (double)rect.X + point.X;
            double y = (double)rect.Y + point.Y;
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x + rect.Width);
            bottom = Math.Max(bottom, y + rect.Height);
        }
        return (right - left) * (bottom - top);
    }

    private static double AcceptedLength(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions) => input.AcceptedEdges.Sum(edge =>
    {
        GraphPoint a = Centre(input.NodeContent[edge.A], positions[edge.A]);
        GraphPoint b = Centre(input.NodeContent[edge.B], positions[edge.B]);
        return Math.Sqrt(((double)b.X - a.X) * ((double)b.X - a.X)
            + (((double)b.Y - a.Y) * ((double)b.Y - a.Y)));
    });

    private static GraphPoint Centre(GraphRect rect, GraphPoint position)
    {
        float left = rect.X + position.X;
        float top = rect.Y + position.Y;
        return new GraphPoint(left + (rect.Width / 2f), top + (rect.Height / 2f));
    }

    private static (int Key, int X, int Y) Bits(KeyValuePair<int, GraphPoint> pair) =>
        (pair.Key, BitConverter.SingleToInt32Bits(pair.Value.X), BitConverter.SingleToInt32Bits(pair.Value.Y));
}
