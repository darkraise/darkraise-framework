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
