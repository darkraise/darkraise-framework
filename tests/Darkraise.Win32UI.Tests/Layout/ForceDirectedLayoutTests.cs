namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class ForceDirectedLayoutTests
{
    private static LayoutNode Node(string id, float w = 40f, float h = 20f) => new(id, new GraphSize(w, h));

    private static LayoutGraph Mesh(int count)
    {
        var nodes = new List<LayoutNode>();
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < count; i++)
            nodes.Add(Node($"n{i}"));
        for (int i = 1; i < count; i++)
        {
            edges.Add(new($"n{i - 1}", $"n{i}"));
            if (i >= 3)
                edges.Add(new($"n{i - 3}", $"n{i}"));
        }

        return new LayoutGraph(nodes, edges);
    }

    private static void AssertNoOverlap(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> at)
    {
        var ids = graph.Anchors.Select(anchor => anchor.Id).ToList();
        foreach (string a in ids)
        {
            foreach (string b in ids)
            {
                if (StringComparer.Ordinal.Compare(a, b) >= 0)
                    continue;
                var ra = graph.Footprint(a);
                var rb = graph.Footprint(b);
                var pa = at[a];
                var pb = at[b];
                bool apart =
                    pa.X + ra.X + ra.Width <= pb.X + rb.X
                    || pb.X + rb.X + rb.Width <= pa.X + ra.X
                    || pa.Y + ra.Y + ra.Height <= pb.Y + rb.Y
                    || pb.Y + rb.Y + rb.Height <= pa.Y + ra.Y;
                Assert.True(apart, $"{a} and {b} overlap at {pa} / {pb}");
            }
        }
    }

    [Fact]
    public void AnEmptyGraphLaysNothing()
    {
        var result = new ForceDirectedLayout().Compute(new LayoutGraph([], []));

        Assert.Empty(result.Positions);
        Assert.Null(result.Refusal);
    }

    /// <summary>The springs act on centres and never see the boxes, so this is the pass that has to
    /// hold: every consumer's gate treats a node overlap as a hard failure.</summary>
    [Fact]
    public void NoTwoNodesOverlapHoweverCrowdedTheRelaxationLeavesThem()
    {
        var graph = Mesh(40);

        var result = new ForceDirectedLayout().Compute(graph);

        Assert.Null(result.Refusal);
        AssertNoOverlap(graph, result.Positions);
    }

    /// <summary>A node far wider than the spring rest length cannot be settled by local pushes
    /// alone, so the fallback that grows the gaps has to carry it.</summary>
    [Fact]
    public void NodesFarLargerThanTheSpringRestLengthStillSeparate()
    {
        var nodes = Enumerable.Range(0, 12).Select(i => Node($"n{i}", 900f, 400f)).ToList();
        var edges = Enumerable.Range(1, 11).Select(i => new LayoutEdge($"n{i - 1}", $"n{i}")).ToList();
        var graph = new LayoutGraph(nodes, edges);

        var result = new ForceDirectedLayout { Options = new() { PreferredEdgeLength = 30f } }.Compute(graph);

        Assert.Null(result.Refusal);
        AssertNoOverlap(graph, result.Positions);
    }

    [Fact]
    public void TheSameGraphRelaxesToTheSameDrawingEveryTime()
    {
        var graph = Mesh(24);
        var layout = new ForceDirectedLayout();

        var first = layout.Compute(graph);
        var second = layout.Compute(graph);

        Assert.Equal(first.Positions.OrderBy(pair => pair.Key), second.Positions.OrderBy(pair => pair.Key));
    }

    /// <summary>Disconnected nodes have only repulsion and gravity acting on them; neither may send
    /// a coordinate to infinity or to NaN.</summary>
    [Fact]
    public void ADrawingWithNoEdgesStaysFiniteAndBounded()
    {
        var nodes = Enumerable.Range(0, 16).Select(i => Node($"n{i}")).ToList();
        var graph = new LayoutGraph(nodes, []);

        var result = new ForceDirectedLayout().Compute(graph);

        Assert.All(
            result.Positions.Values,
            point =>
            {
                Assert.True(float.IsFinite(point.X), $"X is {point.X}");
                Assert.True(float.IsFinite(point.Y), $"Y is {point.Y}");
            }
        );
        AssertNoOverlap(graph, result.Positions);
    }

    /// <summary>Gravity is the only thing holding a sparse drawing together; without it the leaves
    /// drift until the drawing is mostly empty.</summary>
    [Fact]
    public void GravityDrawsTheGraphInTighterThanNoGravityDoes()
    {
        var graph = Mesh(30);

        var loose = new ForceDirectedLayout { Options = new() { Compactness = 0f } }.Compute(graph);
        var tight = new ForceDirectedLayout { Options = new() { Compactness = 0.6f } }.Compute(graph);

        Assert.True(Area(tight) < Area(loose), $"gravity did not close the drawing: {Area(tight):0} vs {Area(loose):0}");

        static double Area(LayoutResult result)
        {
            float minX = result.Positions.Values.Min(point => point.X);
            float maxX = result.Positions.Values.Max(point => point.X);
            float minY = result.Positions.Values.Min(point => point.Y);
            float maxY = result.Positions.Values.Max(point => point.Y);
            return (double)(maxX - minX) * (maxY - minY);
        }
    }
}
