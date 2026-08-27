namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class LayoutGraphTests
{
    internal static LayoutNode Node(string id, float w = 40f, float h = 20f, string? parent = null, float ox = 0f, float oy = 0f) =>
        new(id, new GraphSize(w, h), parent, new GraphPoint(ox, oy));

    [Fact]
    public void RejectsDuplicateIds()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a"), Node("a")], []));
        Assert.Contains("'a'", ex.Message);
    }

    [Fact]
    public void RejectsEmptyId() =>
        Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("")], []));

    [Fact]
    public void RejectsDanglingParent()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a", parent: "ghost")], []));
        Assert.Contains("'ghost'", ex.Message);
    }

    [Fact]
    public void RejectsAttachmentCycle() =>
        Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a", parent: "b"), Node("b", parent: "a")], []));

    [Fact]
    public void RejectsDanglingEdgeEndpoint()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a")], [new LayoutEdge("a", "ghost")]));
        Assert.Contains("'ghost'", ex.Message);
    }

    [Fact]
    public void RejectsDuplicateNonEmptyEdgeIds()
    {
        // Production mutation caught: last-writer-wins metadata dictionaries silently collapse two authored edges.
        var edges = new[]
        {
            new LayoutEdge("a", "b") { Id = "same" },
            new LayoutEdge("b", "a") { Id = "same" },
        };

        var exception = Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a"), Node("b")], edges));

        Assert.Contains("Duplicate edge id 'same'", exception.Message);
    }

    [Fact]
    public void RejectsExplicitEmptyEdgeId()
    {
        // Production mutation caught: treating empty as legacy missing identity publishes an unusable metadata key.
        var edge = new LayoutEdge("a", "b") { Id = string.Empty };

        var exception = Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a"), Node("b")], [edge]));

        Assert.Contains("empty id", exception.Message);
    }

    [Fact]
    public void RepeatedMissingEdgeIdsRemainSourceCompatible()
    {
        // Production mutation caught: applying uniqueness to null/default ids breaks legacy layout-only consumers.
        var graph = new LayoutGraph(
            [Node("a"), Node("b")],
            [new LayoutEdge("a", "b"), new LayoutEdge("b", "a")]);

        Assert.Equal(2, graph.Edges.Count);
        Assert.All(graph.Edges, edge => Assert.Null(edge.Id));
    }

    [Fact]
    public void RejectsConstraintOnAttachedNode()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a"), Node("b", parent: "a")], [], [new LayoutOrderConstraint("a", "b")]));
        Assert.Contains("attached", ex.Message);
    }

    [Fact]
    public void RejectsConstraintOnUnknownNode() =>
        Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a")], [], [new LayoutOrderConstraint("a", "ghost")]));

    [Fact]
    public void RejectsSelfConstraint() =>
        Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a")], [], [new LayoutOrderConstraint("a", "a")]));

    [Fact]
    public void RejectsConstraintCycle()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LayoutGraph(
            [Node("a"), Node("b"), Node("c")],
            [],
            [new("a", "b"), new("b", "c"), new("c", "a")]));
        Assert.Contains("cycle", ex.Message);
    }

    [Fact]
    public void AnchorsKeepListOrderAndExcludeAttached()
    {
        var graph = new LayoutGraph([Node("b"), Node("x", parent: "b"), Node("a")], []);
        Assert.Equal(["b", "a"], graph.Anchors.Select(n => n.Id));
        Assert.Equal(1, graph.IndexOf("x"));
        Assert.True(graph.Contains("x"));
        Assert.False(graph.Contains("ghost"));
        Assert.Equal("a", graph["a"].Id);
    }

    [Fact]
    public void FootprintUnionsAttachedDescendants()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b", parent: "a", ox: 48f), Node("c", 20f, 10f, parent: "b", oy: 28f)],
            []);
        Assert.Equal(new GraphRect(0f, 0f, 88f, 38f), graph.Footprint("a"));
        Assert.Equal(new GraphRect(0f, 0f, 40f, 38f), graph.Footprint("b"));
        Assert.Equal(new GraphRect(0f, 0f, 20f, 10f), graph.Footprint("c"));
    }

    [Fact]
    public void FootprintCanExtendLeftAndUp()
    {
        var graph = new LayoutGraph([Node("a"), Node("b", 10f, 10f, parent: "a", ox: -30f, oy: -5f)], []);
        Assert.Equal(new GraphRect(-30f, -5f, 70f, 25f), graph.Footprint("a"));
    }

    [Fact]
    public void FootprintUsesClearanceRelativeToCardTopLeft()
    {
        var graph = new LayoutGraph(
            [new LayoutNode("a", new(36, 36), Clearance: new GraphRect(-12, 0, 60, 55))], []);
        Assert.Equal(new GraphRect(-12, 0, 60, 55), graph.ClearanceOf("a"));
        Assert.Equal(new GraphRect(-12, 0, 60, 55), graph.Footprint("a"));
    }

    [Fact]
    public void AttachedClearancesUnionAtTheirStoredOffsets()
    {
        var graph = new LayoutGraph([
            new LayoutNode("a", new(40, 20)),
            new LayoutNode("label", new(10, 10), "a", new(-15, 25), new(-2, -1, 14, 12)),
        ], []);
        Assert.Equal(new GraphRect(-17, 0, 57, 36), graph.Footprint("a"));
    }

    [Fact]
    public void AnchorOfWalksTheChainAndChildrenOfListsDirectChildren()
    {
        var graph = new LayoutGraph([Node("a"), Node("b", parent: "a"), Node("c", parent: "b"), Node("d", parent: "a")], []);
        Assert.Equal("a", graph.AnchorOf("c"));
        Assert.Equal("a", graph.AnchorOf("a"));
        Assert.Equal(["b", "d"], graph.ChildrenOf("a"));
        Assert.Empty(graph.ChildrenOf("c"));
    }

    [Fact]
    public void RectUnionCoversBoth()
    {
        var union = new GraphRect(0f, 0f, 10f, 10f).Union(new GraphRect(5f, -5f, 10f, 10f));
        Assert.Equal(new GraphRect(0f, -5f, 15f, 15f), union);
        Assert.Equal(15f, union.Right);
        Assert.Equal(10f, union.Bottom);
    }
}
