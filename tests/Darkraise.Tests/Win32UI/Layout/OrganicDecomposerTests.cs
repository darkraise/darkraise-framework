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
            Node("c0"), Node("c1"), Node("c2"),
            Node("r1"), Node("r2"), Node("r3"),
            Node("fan"), Node("s1"), Node("s2"), Node("s3"),
            Node("p"), Node("q"), Node("shared"),
            Node("d0"), Node("d1"),
        ],
        [
            new("c0", "c1"), new("c1", "c2"), new("c2", "r1"),
            new("r1", "r2"), new("r2", "r3"), new("r3", "r1"), new("r3", "fan"),
            new("fan", "s1"), new("fan", "s2"), new("fan", "s3"),
            new("c2", "p"), new("p", "shared"), new("q", "shared"),
            new("d0", "d1"),
        ]);
        var hints = new Dictionary<string, OrganicLayoutHint>
        {
            ["fan"] = OrganicLayoutHint.FanFull,
        };

        var result = OrganicDecomposer.Decompose(graph, id => hints.GetValueOrDefault(id));

        Assert.Collection(result.Bodies,
            body => AssertBody(graph, body, OrganicBodyKind.Cascade, "c0", "c1", "c2", "p"),
            body => AssertBody(graph, body, OrganicBodyKind.Ring, "r1", "r2", "r3"),
            body => AssertBody(graph, body, OrganicBodyKind.FanFull, "fan", "s1", "s2", "s3"),
            body => AssertBody(graph, body, OrganicBodyKind.Lone, "q"),
            body => AssertBody(graph, body, OrganicBodyKind.Residual, "shared"),
            body => AssertBody(graph, body, OrganicBodyKind.Cascade, "d0", "d1"));

        Assert.Collection(result.BodyEdges,
            edge => AssertEdge(result, edge, 0, 1, 2),
            edge => AssertEdge(result, edge, 0, 4, 11),
            edge => AssertEdge(result, edge, 1, 2, 6),
            edge => AssertEdge(result, edge, 3, 4, 12));
        Assert.Collection(result.Islands,
            island => Assert.Equal(new[] { 0, 1, 2, 3, 4 }, island.Bodies),
            island => Assert.Equal(new[] { 5 }, island.Bodies));
        Assert.Equal(new[] { 0, 0, 0, 1, 1, 1, 2, 2, 2, 2, 0, 3, 4, 5, 5 }, result.BodyOfNode);

        Assert.Equal(result, OrganicDecomposer.Decompose(graph, id => hints.GetValueOrDefault(id)));
    }

    private static void AssertBody(LayoutGraph graph, OrganicBody body, OrganicBodyKind kind, params string[] ids)
    {
        Assert.Equal(kind, body.Kind);
        Assert.Equal(ids, body.NodeIndices.Select(index => graph.Nodes[index].Id));
    }

    private static void AssertEdge(OrganicDecomposition decomposition, OrganicBodyEdge edge, int source, int target, params int[] originalEdges)
    {
        Assert.Equal(source, edge.SourceBody);
        Assert.Equal(target, edge.TargetBody);
        Assert.Equal(originalEdges, edge.OriginalEdges);
    }
}
