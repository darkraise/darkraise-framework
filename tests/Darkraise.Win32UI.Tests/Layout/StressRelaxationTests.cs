namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StressRelaxationTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static (float[] X, float[] Y, StressStructure S, int Iterations) Relax(
        LayoutGraph graph,
        StressLayoutOptions? options = null
    )
    {
        options ??= new StressLayoutOptions();
        var s = StressStructure.Build(graph);
        var x = new float[s.Count];
        var y = new float[s.Count];
        StressSeed.Place(s, 100f, options.WedgeOf, x, y);
        var pairs = StressConstraintProjection.Pairs(s, graph);
        var carry = StressConstraintProjection.CarryLists(s, pairs);
        Assert.True(StressRelaxation.Run(s, x, y, 100f, options, pairs, carry, out int iterations));
        return (x, y, s, iterations);
    }

    private static float Distance(float[] x, float[] y, int i, int j) =>
        MathF.Sqrt(((x[i] - x[j]) * (x[i] - x[j])) + ((y[i] - y[j]) * (y[i] - y[j])));

    [Fact]
    public void APathSettlesNearItsIdealLengths()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("b", "c"), new("c", "d")]);
        var (x, y, s, iterations) = Relax(graph);

        Assert.True(iterations < 300, $"did not converge: {iterations}");
        Assert.Equal(100f, Distance(x, y, 0, 1), 0);
        Assert.Equal(100f, Distance(x, y, 1, 2), 0);
        Assert.Equal(100f, Distance(x, y, 2, 3), 0);
        Assert.True(Distance(x, y, 0, 3) > 250f, "a path should be nearly straight");
    }

    [Fact]
    public void ConstraintsHoldAfterRelaxation()
    {
        var graph = LayoutTestGraphs.Random(2, 30, 40, 10, 0);
        var (x, y, s, _) = Relax(graph);
        foreach (var c in graph.OrderConstraints)
        {
            int u = s.Index[c.BeforeId],
                v = s.Index[c.AfterId];
            Assert.True(StressConstraintProjection.Satisfied(x, y, u, v, 25f), $"{c.BeforeId} before {c.AfterId}");
        }
    }

    [Fact]
    public void NoTwoPointsCollapseTogether()
    {
        var graph = LayoutTestGraphs.Random(5, 40, 60, 0, 0);
        var (x, y, s, _) = Relax(graph);
        for (int i = 0; i < s.Count; i++)
        for (int j = i + 1; j < s.Count; j++)
            Assert.True(Distance(x, y, i, j) > 10f, $"{i} and {j} collapsed");
    }

    [Fact]
    public void TheSameGraphRelaxesTheSameWayTwice()
    {
        var graph = LayoutTestGraphs.Random(9, 40, 55, 12, 0);
        var (x1, y1, _, _) = Relax(graph);
        var (x2, y2, _, _) = Relax(graph);
        Assert.Equal(x1, x2);
        Assert.Equal(y1, y2);
    }
}
