namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;

public class OrganicDecomposerTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    [Fact]
    public void DecomposeRecognizesBodiesQuotientEdgesAndIslandsInStableOrder()
    {
        var graph = new LayoutGraph(
            [
                Node("c0"),
                Node("c1"),
                Node("c2"),
                Node("r1"),
                Node("r2"),
                Node("r3"),
                Node("fan"),
                Node("s1"),
                Node("s2"),
                Node("s3"),
                Node("p"),
                Node("q"),
                Node("shared"),
                Node("d0"),
                Node("d1"),
            ],
            [
                new("c0", "c1"),
                new("c1", "c2"),
                new("c2", "r1"),
                new("r1", "r2"),
                new("r2", "r3"),
                new("r3", "r1"),
                new("r3", "fan"),
                new("fan", "s1"),
                new("fan", "s2"),
                new("fan", "s3"),
                new("c2", "p"),
                new("p", "shared"),
                new("q", "shared"),
                new("d0", "d1"),
            ]
        );
        var hints = new Dictionary<string, OrganicLayoutHint> { ["fan"] = OrganicLayoutHint.FanFull };

        foreach (var node in graph.Nodes)
            hints.TryAdd(node.Id, OrganicLayoutHint.Cascade);

        var result = OrganicDecomposer.Decompose(graph, id => hints.GetValueOrDefault(id));

        Assert.Collection(
            result.Bodies,
            body => AssertBody(graph, body, OrganicBodyKind.Cascade, "c0", "c1", "c2", "p"),
            body => AssertBody(graph, body, OrganicBodyKind.Ring, "r1", "r2", "r3"),
            body => AssertBody(graph, body, OrganicBodyKind.FanFull, "fan", "s1", "s2", "s3"),
            body => AssertBody(graph, body, OrganicBodyKind.Lone, "q"),
            body => AssertBody(graph, body, OrganicBodyKind.Residual, "shared"),
            body => AssertBody(graph, body, OrganicBodyKind.Cascade, "d0", "d1")
        );

        Assert.Collection(
            result.BodyEdges,
            edge => AssertEdge(result, edge, 0, 1, 2),
            edge => AssertEdge(result, edge, 0, 4, 11),
            edge => AssertEdge(result, edge, 1, 2, 6),
            edge => AssertEdge(result, edge, 3, 4, 12)
        );
        Assert.Collection(
            result.Islands,
            island => Assert.Equal(new[] { 0, 1, 2, 3, 4 }, island.Bodies),
            island => Assert.Equal(new[] { 5 }, island.Bodies)
        );
        Assert.Equal(new[] { 0, 0, 0, 1, 1, 1, 2, 2, 2, 2, 0, 3, 4, 5, 5 }, result.BodyOfNode);

        Assert.Equal(result, OrganicDecomposer.Decompose(graph, id => hints.GetValueOrDefault(id)));
    }

    [Fact]
    public void DefaultAutoStarOwnsItsSpokesAsOneFullFan()
    {
        var graph = new LayoutGraph(
            [Node("hub"), Node("s0"), Node("s1"), Node("s2")],
            [new("hub", "s0"), new("hub", "s1"), new("hub", "s2")]
        );

        var result = OrganicDecomposer.Decompose(graph, _ => OrganicLayoutHint.Auto);

        var body = Assert.Single(result.Bodies);
        AssertBody(graph, body, OrganicBodyKind.FanFull, "hub", "s0", "s1", "s2");
    }

    [Fact]
    public void EastFanHintReturnsSpokesToTheCascade()
    {
        var graph = new LayoutGraph(
            [Node("hub"), Node("s0"), Node("s1"), Node("s2")],
            [new("hub", "s0"), new("hub", "s1"), new("hub", "s2")]
        );

        var result = OrganicDecomposer.Decompose(graph, _ => OrganicLayoutHint.FanEast);

        var body = Assert.Single(result.Bodies);
        AssertBody(graph, body, OrganicBodyKind.Cascade, "hub", "s0", "s1", "s2");
    }

    [Fact]
    public void HintedLinkedPairIsNotPromotedToAFan()
    {
        var graph = new LayoutGraph([Node("left"), Node("right")], [new("left", "right")]);

        var result = OrganicDecomposer.Decompose(graph, _ => OrganicLayoutHint.FanFull);

        var body = Assert.Single(result.Bodies);
        AssertBody(graph, body, OrganicBodyKind.Cascade, "left", "right");
    }

    [Fact]
    public void OnlyOrderConnectedStructuralTwinsShareAPreCompactionBody()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("x"), Node("y"), Node("z")],
            [new("a", "x"), new("b", "y"), new("a", "y"), new("b", "x"), new("a", "z"), new("b", "z")],
            [new("x", "y")]
        );

        var result = OrganicDecomposer.Decompose(graph, _ => OrganicLayoutHint.Cascade);

        var orderedBody = Assert.Single(
            result.Bodies,
            body => body.NodeIndices.Select(index => graph.Nodes[index].Id).Contains("x")
        );
        AssertBody(graph, orderedBody, OrganicBodyKind.OrderedShared, "x", "y");
        Assert.DoesNotContain("z", orderedBody.NodeIndices.Select(index => graph.Nodes[index].Id));
        Assert.Equal(result, OrganicDecomposer.Decompose(graph, _ => OrganicLayoutHint.Cascade));
    }

    [Fact]
    public void AttachmentBeforeAnchorUsesAnchorRankForBodiesEdgesIslandsAndRigidGroups()
    {
        var graph = new LayoutGraph(
            [new LayoutNode("a-label", new GraphSize(20f, 10f), "a"), Node("x"), Node("a"), Node("shared")],
            [new("a-label", "shared"), new("x", "shared")]
        );

        var result = OrganicDecomposer.Decompose(graph, _ => OrganicLayoutHint.FanEast);

        Assert.Collection(
            result.Bodies,
            body => AssertBody(graph, body, OrganicBodyKind.Lone, "x"),
            body => AssertBody(graph, body, OrganicBodyKind.Lone, "a-label", "a"),
            body => AssertBody(graph, body, OrganicBodyKind.Residual, "shared")
        );
        Assert.Collection(result.BodyEdges, edge => AssertEdge(result, edge, 0, 2, 1), edge => AssertEdge(result, edge, 1, 2, 0));
        var island = Assert.Single(result.Islands);
        Assert.Equal(new[] { 0, 1, 2 }, island.Bodies);

        var layout = new OrganicLayout { Options = new() { FanOf = _ => FanSpan.East } }.Compute(graph);
        Assert.Collection(
            layout.RigidGroups,
            group => Assert.Equal(new[] { "x" }, group.NodeIds),
            group => Assert.Equal(new[] { "a-label", "a" }, group.NodeIds),
            group => Assert.Equal(new[] { "shared" }, group.NodeIds)
        );
    }

    [Fact]
    public void LargeEdgelessGraphKeepsEveryNodeInOneStableLoneBody()
    {
        var graph = new LayoutGraph(Enumerable.Range(0, 2048).Select(index => Node($"n{index:D4}")).ToArray(), []);

        var result = OrganicDecomposer.Decompose(graph, _ => OrganicLayoutHint.Auto);

        Assert.Equal(2048, result.Bodies.Count);
        Assert.Equal(2048, result.Islands.Count);
        Assert.Equal(Enumerable.Range(0, 2048), result.BodyOfNode);
        Assert.All(result.Placement!.SpokesOf, spokes => Assert.Empty(spokes));
        Assert.Equal(result, OrganicDecomposer.Decompose(graph, _ => OrganicLayoutHint.Auto));
    }

    [Fact]
    public void PlacementProjectionMapsCascadeRingAndFanToThePublicBodyPartition()
    {
        var graph = new LayoutGraph(
            [Node("c0"), Node("c1"), Node("r1"), Node("r2"), Node("r3"), Node("fan"), Node("s0"), Node("s1"), Node("s2")],
            [
                new("c0", "c1"),
                new("c1", "r1"),
                new("r1", "r2"),
                new("r2", "r3"),
                new("r3", "r1"),
                new("r3", "fan"),
                new("fan", "s0"),
                new("fan", "s1"),
                new("fan", "s2"),
            ]
        );
        var hints = graph.Nodes.ToDictionary(node => node.Id, _ => OrganicLayoutHint.Cascade);
        hints["fan"] = OrganicLayoutHint.FanFull;

        var decomposition = OrganicDecomposer.Decompose(graph, id => hints[id]);
        var placement = decomposition.Placement!;

        Assert.Equal(new[] { 6, 7, 8 }, placement.SpokesOf[5]);
        Assert.Collection(
            decomposition.Bodies,
            body => AssertBody(graph, body, OrganicBodyKind.Cascade, "c0", "c1"),
            body => AssertBody(graph, body, OrganicBodyKind.Ring, "r1", "r2", "r3"),
            body => AssertBody(graph, body, OrganicBodyKind.FanFull, "fan", "s0", "s1", "s2")
        );
        foreach (int condensed in Enumerable.Range(0, placement.Condensed.Count))
        {
            int publicBody = Assert.Single(
                placement.Condensed.Members[condensed].Select(anchor => decomposition.BodyOfNode[anchor]).Distinct()
            );
            Assert.Equal(publicBody, placement.PublicBodyOfCondensed[condensed]);
        }
        var flow = Assert.Single(placement.FlowGroups);
        Assert.Equal(new[] { 1, 0, 2 }, flow.BodyIds);
        var flowMembers = flow.BodyIds.SelectMany(body => placement.PlacementAnchorsByBody[body]).ToArray();
        Assert.Equal(new[] { 0, 1, 2, 3 }, flowMembers);
        Assert.Equal(
            flow.BodyIds.SelectMany(body =>
                Enumerable.Range(0, placement.Condensed.Count).Where(node => placement.PublicBodyOfCondensed[node] == body)
            ),
            flowMembers
        );

        var layout = new OrganicLayout
        {
            Options = new() { FanOf = id => hints[id] == OrganicLayoutHint.FanFull ? FanSpan.Full : FanSpan.East },
        }.Compute(graph);
        Assert.Equal(decomposition.Bodies.Select(body => body.Id), layout.RigidGroups.Select(group => group.BodyId));
        Assert.Equal(
            decomposition.Bodies.Select(body => body.NodeIndices.Select(index => graph.Nodes[index].Id)),
            layout.RigidGroups.Select(group => group.NodeIds)
        );
        AssertClusteredProjectionIsAPublicBodyPartition();
    }

    private static void AssertClusteredProjectionIsAPublicBodyPartition()
    {
        var graph = LayoutTestGraphs.Clustered(42, 60, 21, 25, 3);

        var decomposition = OrganicDecomposer.Decompose(graph, _ => OrganicLayoutHint.Auto);
        var placement = decomposition.Placement!;
        var bodyIds = placement.FlowGroups.SelectMany(flow => flow.BodyIds).ToArray();
        var placementAnchors = bodyIds.SelectMany(body => placement.PlacementAnchorsByBody[body]).ToArray();

        Assert.Equal(decomposition.Bodies.Select(body => body.Id), bodyIds.OrderBy(body => body));
        Assert.Equal(placement.Condensed.Count, placementAnchors.Length);
        Assert.Equal(Enumerable.Range(0, placement.Condensed.Count), placementAnchors.OrderBy(anchor => anchor));
    }

    private static void AssertBody(LayoutGraph graph, OrganicBody body, OrganicBodyKind kind, params string[] ids)
    {
        Assert.Equal(kind, body.Kind);
        Assert.Equal(ids, body.NodeIndices.Select(index => graph.Nodes[index].Id));
    }

    private static void AssertEdge(
        OrganicDecomposition decomposition,
        OrganicBodyEdge edge,
        int source,
        int target,
        params int[] originalEdges
    )
    {
        Assert.Equal(source, edge.SourceBody);
        Assert.Equal(target, edge.TargetBody);
        Assert.Equal(originalEdges, edge.OriginalEdges);
    }
}
