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
    public void DedicatedBodiesFreezeExistingShapeAndStableIncidentPreferences(string kindName)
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

    [Theory]
    [MemberData(nameof(FixedKinds))]
    public void EachDedicatedKindFreezesItsOwnMultiMemberGeometry(string kindName)
    {
        OrganicBodyKind kind = Enum.Parse<OrganicBodyKind>(kindName);
        GraphPoint[] profile = kind switch
        {
            OrganicBodyKind.Declaration => [new(0f, 0f), new(48f, 0f), new(0f, 26f), new(48f, 26f)],
            OrganicBodyKind.Ring => [new(24f, 0f), new(48f, 24f), new(24f, 48f), new(0f, 24f)],
            OrganicBodyKind.FanEast => [new(0f, 24f), new(48f, 0f), new(48f, 24f), new(48f, 48f)],
            OrganicBodyKind.FanFull => [new(0f, 24f), new(0f, 0f), new(24f, 24f), new(0f, 48f)],
            OrganicBodyKind.Cascade => [new(0f, 0f), new(0f, 26f), new(48f, 26f), new(48f, 52f)],
            _ => throw new InvalidOperationException(),
        };
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d"), Node("outside")],
            [new("a", "b"), new("b", "c"), new("c", "d"), new("d", "outside")]);
        var decomposition = new OrganicDecomposition(
            [new OrganicBody(2, kind, [0, 1, 2, 3], 0), new OrganicBody(8, OrganicBodyKind.Lone, [4], 1)],
            [], [], [2, 2, 2, 2, 8]);
        var embedding = OrganicPhysicalEmbedding.Build(
            5,
            [new PlanarEdge(0, 0, 1), new PlanarEdge(1, 1, 2), new PlanarEdge(2, 2, 3), new PlanarEdge(3, 3, 4)],
            [0, 1, 2, 3, 4],
            new Dictionary<int, int> { [0] = 2, [1] = 2, [2] = 2, [3] = 2, [4] = 8 });
        var dedicated = profile.Select((point, node) => new KeyValuePair<int, GraphPoint>(
            node, new GraphPoint(point.X + 100f, point.Y + 70f))).Append(new(4, default)).ToDictionary();

        OrganicBodyTemplate template = OrganicBodyTemplateFactory.Build(graph, decomposition, dedicated, embedding)[0];

        Assert.Equal(profile, template.NodeIndices.Select(node => template.LocalPositions[node]));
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

    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));
}
