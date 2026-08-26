namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class OrganicLayoutTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static GraphPoint Centre(LayoutResult r, string id) => new(r.Positions[id].X + 20f, r.Positions[id].Y + 10f);

    private static float Distance(GraphPoint a, GraphPoint b) => MathF.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    [Fact]
    public void AChainCascadesIntoARow()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var result = new OrganicLayout().Compute(graph);
        Assert.True(result.Applied);
        Assert.Equal(result.Positions["a"].Y, result.Positions["b"].Y);
        Assert.Equal(result.Positions["b"].Y, result.Positions["c"].Y);
        Assert.True(result.Positions["a"].X < result.Positions["b"].X && result.Positions["b"].X < result.Positions["c"].X);
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void TighteningKeepsTheCascadesColumns()
    {
        // A root, three children, each with two chains of two: before the flow rule the tightening
        // pass slid every chain into its parent's column.
        var nodes = new List<LayoutNode>();
        var edges = new List<LayoutEdge>();
        int n = 0;
        string Add()
        {
            var id = $"n{n++:00}";
            nodes.Add(new(id, new GraphSize(120f, 40f)));
            return id;
        }

        var root = Add();
        for (int i = 0; i < 3; i++)
        {
            var child = Add();
            edges.Add(new(root, child));
            for (int j = 0; j < 2; j++)
            {
                var grandchild = Add();
                edges.Add(new(child, grandchild));
                edges.Add(new(grandchild, Add()));
            }
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.True(result.Applied);
        foreach (var edge in edges)
        {
            float source = result.Positions[edge.SourceId].X, target = result.Positions[edge.TargetId].X;
            Assert.True(target >= source + 120f + 40f - 0.01f, $"{edge.TargetId} at {target} is not a column right of {edge.SourceId} at {source}");
        }
    }

    [Fact]
    public void TwoLinkedHubsSitAGapApartNotTwoRadii()
    {
        var nodes = new List<LayoutNode> { Node("a"), Node("b") };
        var edges = new List<LayoutEdge> { new("a", "b") };
        for (int i = 0; i < 5; i++)
        {
            nodes.Add(Node($"a{i}"));
            edges.Add(new("a", $"a{i}"));
            nodes.Add(Node($"b{i}"));
            edges.Add(new("b", $"b{i}"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.True(result.Applied);
        var left = new[] { "a", "a0", "a1", "a2", "a3", "a4" };
        var right = new[] { "b", "b0", "b1", "b2", "b3", "b4" };
        float nearest = float.PositiveInfinity;
        foreach (var l in left)
            foreach (var r in right)
            {
                var pl = result.Positions[l];
                var pr = result.Positions[r];
                if (pl.Y < pr.Y + 20f + 16f && pr.Y < pl.Y + 20f + 16f)
                    nearest = MathF.Min(nearest, MathF.Abs(pr.X - pl.X) - 40f);
            }

        Assert.True(nearest <= 80f + 1f, $"nearest horizontal gap between the fans is {nearest}");
    }

    [Fact]
    public void AStarPutsItsLeavesOnACircleRoundTheHub()
    {
        var nodes = new List<LayoutNode> { Node("h") };
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 6; i++)
        {
            nodes.Add(Node($"l{i}"));
            edges.Add(new("h", $"l{i}"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        var hub = Centre(result, "h");
        var radii = Enumerable.Range(0, 6).Select(i => Distance(hub, Centre(result, $"l{i}"))).ToList();
        Assert.True(radii.Max() - radii.Min() < 3f, string.Join(", ", radii));
        Assert.True(radii.Min() >= 60f);
        // All round: leaves on both sides of the hub.
        Assert.Contains(Enumerable.Range(0, 6), i => Centre(result, $"l{i}").X < hub.X);
        Assert.Contains(Enumerable.Range(0, 6), i => Centre(result, $"l{i}").X > hub.X);
    }

    [Fact]
    public void AnEastHubKeepsItsLeavesToTheRight()
    {
        var nodes = new List<LayoutNode> { Node("h") };
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 4; i++)
        {
            nodes.Add(Node($"l{i}"));
            edges.Add(new("h", $"l{i}"));
        }

        var result = new OrganicLayout { Options = new() { FanOf = id => id == "h" ? FanSpan.East : FanSpan.Full } }.Compute(new LayoutGraph(nodes, edges));
        var hub = Centre(result, "h");
        for (int i = 0; i < 4; i++)
            Assert.True(Centre(result, $"l{i}").X > hub.X);
    }

    [Fact]
    public void ACycleOpensAsARing()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("b", "c"), new("c", "d"), new("d", "a")]);
        var result = new OrganicLayout().Compute(graph);
        var centre = new GraphPoint(
            new[] { "a", "b", "c", "d" }.Average(id => Centre(result, id).X),
            new[] { "a", "b", "c", "d" }.Average(id => Centre(result, id).Y));
        var radii = new[] { "a", "b", "c", "d" }.Select(id => Distance(centre, Centre(result, id))).ToList();
        Assert.True(radii.Max() - radii.Min() < 3f, string.Join(", ", radii));
        Assert.True(radii.Min() > 40f);
    }

    [Fact]
    public void ConstrainedSpokesSortInRankOrder()
    {
        var nodes = new List<LayoutNode> { Node("h"), Node("s0"), Node("s1"), Node("s2") };
        var edges = new List<LayoutEdge> { new("h", "s0"), new("h", "s1"), new("h", "s2") };
        var constraints = new List<LayoutOrderConstraint> { new("s0", "s1"), new("s1", "s2") };
        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges, constraints));
        Assert.True(result.Applied);
        Assert.True(HierarchicalLayoutTests.Holds(new LayoutGraph(nodes, edges, constraints), result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void ADeepChainFoldsInsteadOfRunningOff()
    {
        var nodes = new List<LayoutNode>();
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 40; i++)
        {
            nodes.Add(Node($"n{i}"));
            if (i > 0)
                edges.Add(new($"n{i - 1}", $"n{i}"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.True(result.Applied);
        Assert.True(result.Metrics.Width < 40 * 80f, $"width {result.Metrics.Width}");
        Assert.True(result.Metrics.Height > 20f);
    }

    [Fact]
    public void AttachedNodesRideAlongAndCountAsFootprint()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), new LayoutNode("tag", new GraphSize(30f, 16f), "a", new GraphPoint(48f, 0f))],
            [new("a", "b")]);
        var result = new OrganicLayout().Compute(graph);
        Assert.False(result.Positions.ContainsKey("tag"));
        Assert.True(result.Positions["b"].X >= result.Positions["a"].X + 78f + 40f - 0.01f);
    }

    [Fact]
    public void StraightStyleLeavesNoCardOnALine()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        var result = new OrganicLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(graph);
        Assert.Equal(0, result.Metrics.Occlusions);
    }
}
