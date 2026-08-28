namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Controls;

public class OrganicBodyTemplateTests
{
    public static TheoryData<string> FixedKinds => new()
    {
        nameof(OrganicBodyKind.Declaration),
        nameof(OrganicBodyKind.Ring),
        nameof(OrganicBodyKind.FanEast),
        nameof(OrganicBodyKind.FanFull),
        nameof(OrganicBodyKind.Cascade),
    };

    [Theory]
    [MemberData(nameof(FixedKinds))]
    public void FixedKindCompatibilityPolicyFreezesSuppliedGeometryAndIncidentPreferences(string kindName)
    {
        OrganicBodyKind kind = Enum.Parse<OrganicBodyKind>(kindName);
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("outside")],
            [
                new("a", "b") { Id = "internal" },
                new("b", "outside") { Id = "external" },
                new("outside", "b") { Id = "external-copy" },
            ],
            [new LayoutOrderConstraint("a", "b")]);
        var body = new OrganicBody(4, kind, [0, 1], 0);
        var decomposition = new OrganicDecomposition(
            [body, new OrganicBody(9, OrganicBodyKind.Lone, [2], 1)],
            [], [], [4, 4, 9]);
        var embedding = OrganicPhysicalEmbedding.Build(
            3,
            [new PlanarEdge(0, 0, 1), new PlanarEdge(1, 1, 2), new PlanarEdge(2, 2, 1)],
            [0, 1, 2],
            new Dictionary<int, int> { [0] = 4, [1] = 4, [2] = 9 });
        var dedicated = new Dictionary<int, GraphPoint>
        {
            [0] = new(12f, 8f),
            [1] = new(52f, 28f),
            [2] = new(0f, 0f),
        };

        OrganicBodyTemplate template = OrganicBodyTemplateFactory.Build(graph, decomposition, dedicated, embedding)[0];

        Assert.Equal(OrganicBodyTemplatePolicy.FixedReference, template.Policy);
        Assert.Equal([0, 1], template.NodeIndices);
        Assert.Equal(new GraphPoint(0f, 0f), template.LocalPositions[0]);
        Assert.Equal(new GraphPoint(40f, 20f), template.LocalPositions[1]);
        Assert.Equal([new OrganicTemplateOrientation(0, false)], template.AllowedOrientations);
        Assert.Equal([1, 2], template.IncidentPreferences.Select(incident => incident.EdgeId));
        Assert.All(template.IncidentPreferences, incident =>
        {
            Assert.Equal(1, incident.MemberNode);
            Assert.Equal([OrganicTemplateSide.Right, OrganicTemplateSide.Bottom], incident.PreferredSides);
        });
        Assert.Equal([0], template.InternalAcceptedEdgeIds);
        Assert.Empty(template.InternalResidualEdgeIds);
        Assert.Equal([new OrganicPhysicalPrecedence(0, 1)], template.InternalPrecedence);
    }

    [Theory]
    [InlineData(OrganicBodyKind.OrderedShared)]
    [InlineData(OrganicBodyKind.Residual)]
    internal void SharedBodiesAreEmbeddingDerivedWithoutImplicitCoordinates(OrganicBodyKind kind)
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("a", "b")]);
        var decomposition = new OrganicDecomposition([new OrganicBody(0, kind, [0, 1], 0)], [], [], [0, 0]);
        var embedding = OrganicPhysicalEmbedding.Build(
            2, [new PlanarEdge(0, 0, 1)], [0, 1], new Dictionary<int, int> { [0] = 0, [1] = 0 });

        var template = Assert.Single(OrganicBodyTemplateFactory.Build(
            graph,
            decomposition,
            new Dictionary<int, GraphPoint> { [0] = new(0f, 0f), [1] = new(40f, 0f) },
            embedding));

        Assert.Equal(OrganicBodyTemplatePolicy.EmbeddingDerived, template.Policy);
        Assert.Empty(template.LocalPositions);
        Assert.Equal([new OrganicTemplateOrientation(0, false)], template.AllowedOrientations);
    }

    [Fact]
    public void LoneBodyPublishesOnlyItsTrivialOrigin()
    {
        var graph = new LayoutGraph([Node("a")], []);
        var decomposition = new OrganicDecomposition([new OrganicBody(0, OrganicBodyKind.Lone, [0], 0)], [], [], [0]);
        var embedding = OrganicPhysicalEmbedding.Build(1, [], [0], new Dictionary<int, int> { [0] = 0 });

        var template = Assert.Single(OrganicBodyTemplateFactory.Build(
            graph, decomposition, new Dictionary<int, GraphPoint> { [0] = new(51f, 92f) }, embedding));

        Assert.Equal(OrganicBodyTemplatePolicy.EmbeddingDerived, template.Policy);
        Assert.Equal(new GraphPoint(0f, 0f), Assert.Single(template.LocalPositions).Value);
    }

    [Fact]
    public void InvalidOrientationIsRefused()
    {
        var invalid = Template([0], new Dictionary<int, GraphPoint> { [0] = default }) with
        {
            AllowedOrientations = [new OrganicTemplateOrientation(4, false)],
        };
        var embedding = OrganicPhysicalEmbedding.Build(1, [], [0], new Dictionary<int, int> { [0] = 0 });
        var input = SeedInput([invalid], embedding, [Rect()], []);

        var invalidError = Assert.Throws<OrganicPlacementException>(() => PhysicalEmbeddingSeedBuilder.Build(input));

        Assert.Equal(OrganicPlacementStage.PhysicalSeed, invalidError.Stage);
        Assert.Contains("impossible fixed template orientation", invalidError.Message, StringComparison.Ordinal);
        Assert.Equal(["0"], invalidError.BodyIds);
    }

    [Fact]
    public void RecognizedCascadeRingAndFullFanFreezeTheirActualDedicatedLayoutGeometry()
    {
        var graph = new LayoutGraph(
        [
            Node("c0"), Node("c1"), Node("c2"),
            Node("r1"), Node("r2"), Node("r3"),
            Node("fan"), Node("s1"), Node("s2"), Node("s3"),
        ],
        [
            new("c0", "c1"), new("c1", "c2"), new("c2", "r1"),
            new("r1", "r2"), new("r2", "r3"), new("r3", "r1"), new("r3", "fan"),
            new("fan", "s1"), new("fan", "s2"), new("fan", "s3"),
        ]);
        var hints = graph.Nodes.ToDictionary(
            node => node.Id,
            node => node.Id == "fan" ? OrganicLayoutHint.FanFull : OrganicLayoutHint.Cascade,
            StringComparer.Ordinal);
        OrganicDecomposition decomposition = OrganicDecomposer.Decompose(graph, id => hints[id]);
        LayoutResult layout = new OrganicLayout { Options = new() { HintOf = id => hints[id] } }.Compute(graph);
        OrganicPhysicalEmbeddingResult embedding = BuildEmbedding(graph, decomposition);
        var dedicated = Enumerable.Range(0, graph.Nodes.Count)
            .ToDictionary(node => node, node => layout.Positions[graph.Nodes[node].Id]);

        IReadOnlyList<OrganicBodyTemplate> templates = OrganicBodyTemplateFactory.Build(
            graph, decomposition, dedicated, embedding);

        Assert.True(layout.Applied);
        foreach (OrganicBodyKind kind in new[]
        {
            OrganicBodyKind.Cascade, OrganicBodyKind.Ring, OrganicBodyKind.FanFull,
        })
        {
            OrganicBody body = Assert.Single(decomposition.Bodies, body => body.Kind == kind);
            OrganicBodyTemplate template = Assert.Single(templates, template => template.BodyId == body.Id);
            float minX = body.NodeIndices.Min(node => dedicated[node].X);
            float minY = body.NodeIndices.Min(node => dedicated[node].Y);
            Assert.Equal(OrganicBodyTemplatePolicy.FixedReference, template.Policy);
            foreach (int node in body.NodeIndices)
                AssertPointBitsEqual(
                    new GraphPoint(
                        dedicated[node].X - minX,
                        dedicated[node].Y - minY),
                    template.LocalPositions[node]);
        }
    }

    [Fact]
    public void FanEastHintUsesTheActualCascadePathAndFreezesThatOutput()
    {
        var graph = new LayoutGraph(
            [Node("hub"), Node("s0"), Node("s1"), Node("s2")],
            [new("hub", "s0"), new("hub", "s1"), new("hub", "s2")]);
        OrganicDecomposition decomposition = OrganicDecomposer.Decompose(graph, _ => OrganicLayoutHint.FanEast);
        LayoutResult layout = new OrganicLayout
        {
            Options = new() { HintOf = _ => OrganicLayoutHint.FanEast },
        }.Compute(graph);
        OrganicPhysicalEmbeddingResult embedding = BuildEmbedding(graph, decomposition);
        var dedicated = Enumerable.Range(0, graph.Nodes.Count)
            .ToDictionary(node => node, node => layout.Positions[graph.Nodes[node].Id]);

        OrganicBody body = Assert.Single(decomposition.Bodies);
        OrganicBodyTemplate template = Assert.Single(OrganicBodyTemplateFactory.Build(
            graph, decomposition, dedicated, embedding));

        Assert.Equal(OrganicBodyKind.Cascade, body.Kind);
        Assert.Equal(OrganicBodyKind.Cascade, template.Kind);
        float minX = body.NodeIndices.Min(node => dedicated[node].X);
        float minY = body.NodeIndices.Min(node => dedicated[node].Y);
        foreach (int node in body.NodeIndices)
            AssertPointBitsEqual(
                new GraphPoint(
                    dedicated[node].X - minX,
                    dedicated[node].Y - minY),
                template.LocalPositions[node]);
    }

    [Fact]
    public void FixedTemplateEmissionIsStableUnderMemberAndDictionaryReversal()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("outside")],
            [new("a", "b"), new("b", "outside")]);
        var embedding = OrganicPhysicalEmbedding.Build(
            3, [new PlanarEdge(0, 0, 1), new PlanarEdge(1, 1, 2)], [0, 1, 2],
            new Dictionary<int, int> { [0] = 4, [1] = 4, [2] = 9 });
        var forward = new OrganicDecomposition(
            [new OrganicBody(4, OrganicBodyKind.Ring, [0, 1], 0), new OrganicBody(9, OrganicBodyKind.Lone, [2], 1)],
            [], [], [4, 4, 9]);
        var reverse = new OrganicDecomposition(
            [new OrganicBody(9, OrganicBodyKind.Lone, [2], 1), new OrganicBody(4, OrganicBodyKind.Ring, [1, 0], 0)],
            [], [], [4, 4, 9]);
        var dedicated = new Dictionary<int, GraphPoint> { [0] = new(100f, 20f), [1] = new(140f, 44f), [2] = default };

        IReadOnlyList<OrganicBodyTemplate> first = OrganicBodyTemplateFactory.Build(graph, forward, dedicated, embedding);
        IReadOnlyList<OrganicBodyTemplate> second = OrganicBodyTemplateFactory.Build(
            graph, reverse, dedicated.Reverse().ToDictionary(), embedding);

        Assert.True(first.Equals(second));
    }

    [Fact]
    public void FrozenDictionaryHashIsOrderIndependentLikeEquality()
    {
        IReadOnlyDictionary<int, GraphPoint> first = OrganicBodyTemplateFactory.FreezeDictionary(
            new Dictionary<int, GraphPoint> { [0] = new(1f, 2f), [1] = new(3f, 4f) });
        IReadOnlyDictionary<int, GraphPoint> second = OrganicBodyTemplateFactory.FreezeDictionary(
            new Dictionary<int, GraphPoint> { [1] = new(3f, 4f), [0] = new(1f, 2f) });

        Assert.True(first.Equals(second));
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void EmbeddingDerivedMembersKeepTaskOneSeedOrderThroughFittingAndFreezing()
    {
        var graph = new LayoutGraph([Node("zero"), Node("one"), Node("two")], []);
        var forward = new OrganicDecomposition(
            [new OrganicBody(0, OrganicBodyKind.OrderedShared, [0, 1, 2], 0)], [], [], [0, 0, 0]);
        var reverse = new OrganicDecomposition(
            [new OrganicBody(0, OrganicBodyKind.OrderedShared, [2, 1, 0], 0)], [], [], [0, 0, 0]);
        OrganicPhysicalEmbeddingResult original = OrganicPhysicalEmbedding.Build(
            3, [], [0, 1, 2], new Dictionary<int, int> { [0] = 0, [1] = 0, [2] = 0 });
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(new Dictionary<int, GraphPoint>
            {
                [0] = new(3f, 0f), [1] = new(1f, 0f), [2] = new(5f, -1f),
            }),
        };
        var dedicated = new Dictionary<int, GraphPoint>();

        OrganicBodyTemplate first = Assert.Single(OrganicBodyTemplateFactory.Build(
            graph, forward, dedicated, embedding));
        OrganicBodyTemplate second = Assert.Single(OrganicBodyTemplateFactory.Build(
            graph, reverse, dedicated, embedding));
        GraphRect[] rectangles = [Rect(), Rect(), Rect()];
        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(
            SeedInput([first], embedding, rectangles, []));

        Assert.Equal([2, 1, 0], first.NodeIndices);
        Assert.Equal(first, second);
        Assert.Equal([2, 1, 0], Assert.Single(result.FrozenBodies).NodeIndices);
        Assert.Equal([2, 1, 0], result.FrozenBodies[0].NodeIndices
            .OrderBy(node => result.NodePositions[node].Y)
            .ThenBy(node => result.NodePositions[node].X)
            .ThenBy(node => node));
    }

    internal static OrganicBodyTemplate Template(
        IReadOnlyList<int> nodes,
        IReadOnlyDictionary<int, GraphPoint> local,
        int body = 0,
        OrganicBodyKind kind = OrganicBodyKind.Ring,
        OrganicBodyTemplatePolicy policy = OrganicBodyTemplatePolicy.FixedReference,
        IReadOnlyList<OrganicIncidentPreference>? incident = null) =>
        new(body, kind, policy, nodes, local, [new OrganicTemplateOrientation(0, false)], incident ?? [], [], [], []);

    internal static PhysicalEmbeddingSeedInput SeedInput(
        IReadOnlyList<OrganicBodyTemplate> bodies,
        OrganicPhysicalEmbeddingResult embedding,
        IReadOnlyList<GraphRect> rects,
        IReadOnlyList<OrganicPhysicalPrecedence> precedence) =>
        new(rects, rects, bodies, embedding, precedence, 0f);

    internal static GraphRect Rect(float size = 0.25f) => new(-size / 2f, -size / 2f, size, size);

    private static OrganicPhysicalEmbeddingResult BuildEmbedding(
        LayoutGraph graph,
        OrganicDecomposition decomposition) => OrganicPhysicalEmbedding.Build(
            graph.Nodes.Count,
            graph.Edges.Select((edge, id) => new PlanarEdge(
                id, graph.IndexOf(edge.SourceId), graph.IndexOf(edge.TargetId))).ToArray(),
            Enumerable.Range(0, graph.Nodes.Count).ToArray(),
            Enumerable.Range(0, graph.Nodes.Count).ToDictionary(node => node, node => decomposition.BodyOfNode[node]));

    private static void AssertPointBitsEqual(GraphPoint expected, GraphPoint actual)
    {
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.X), BitConverter.SingleToInt32Bits(actual.X));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.Y), BitConverter.SingleToInt32Bits(actual.Y));
    }

    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));
}
