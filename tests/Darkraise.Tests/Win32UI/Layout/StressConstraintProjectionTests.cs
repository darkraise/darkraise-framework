namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StressConstraintProjectionTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    [Fact]
    public void SatisfiedReadsYThenXWithExactRowEquality()
    {
        float[] x = [0f, 10f, 10f];
        float[] y = [0f, 4f, 0.5f];
        Assert.True(StressConstraintProjection.Satisfied(x, y, 0, 1, 4f));
        Assert.False(StressConstraintProjection.Satisfied(x, y, 0, 2, 4f));
        y[2] = 0f;
        Assert.True(StressConstraintProjection.Satisfied(x, y, 0, 2, 4f));
        x[2] = 3f;
        Assert.False(StressConstraintProjection.Satisfied(x, y, 0, 2, 4f));
    }

    [Fact]
    public void AViolatorTakesTheCheaperOfDownOrRow()
    {
        // v sits just above u and far to its right: snapping onto the row costs 1, pushing down costs 5.
        float[] x = [0f, 50f];
        float[] y = [0f, -1f];
        var pairs = new[] { (Before: 0, After: 1) };
        var carry = new int[][] { [], [] };

        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 10, out int fixes));
        Assert.Equal(1, fixes);
        Assert.Equal(0f, y[1]);
        Assert.Equal(50f, x[1]);

        // v directly below-left: going down costs 4 - 3 = 1, the row would cost 3 + 4 + 10 = 17.
        x = [0f, -10f];
        y = [0f, 3f];
        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 10, out fixes));
        Assert.Equal(4f, y[1]);
        Assert.Equal(-10f, x[1]);
    }

    [Fact]
    public void APushCarriesOnlyUnconstrainedDescendants()
    {
        // r before v; v's subtree is {c (free), w (constrained by r before w)}.
        var graph = new LayoutGraph(
            [Node("r"), Node("v"), Node("c"), Node("w")],
            [new("v", "c"), new("v", "w")],
            [new("r", "v"), new("r", "w")]
        );
        var s = StressStructure.Build(graph);
        var pairs = StressConstraintProjection.Pairs(s, graph);
        var carry = StressConstraintProjection.CarryLists(s, pairs);
        int v = s.Index["v"],
            c = s.Index["c"],
            w = s.Index["w"];

        Assert.Equal(new[] { c }, carry[v]);

        float[] x = [0f, 0f, 0f, 0f];
        float[] y = [10f, 0f, 0f, 0f];
        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 10, out _));
        Assert.Equal(14f, y[v]);
        Assert.Equal(14f, y[c]);
        Assert.Equal(14f, y[w]);
    }

    [Fact]
    public void AChainSettlesToAFixedPoint()
    {
        float[] x = [0f, 0f, 0f];
        float[] y = [8f, 4f, 0f];
        var pairs = new[] { (Before: 0, After: 1), (Before: 1, After: 2) };
        var carry = new int[][] { [], [], [] };

        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 10, out int fixes));
        Assert.Equal(2, fixes);
        Assert.Equal(12f, y[1]);
        Assert.Equal(16f, y[2]);
        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 10, out fixes));
        Assert.Equal(0, fixes);
    }

    [Fact]
    public void TheGuardRefusesInsteadOfLooping()
    {
        // A cycle cannot come from LayoutGraph, so hand-build one to prove the guard holds.
        float[] x = [0f, 0f];
        float[] y = [0f, 0f];
        var pairs = new[] { (Before: 0, After: 1), (Before: 1, After: 0) };
        var carry = new int[][] { [], [] };
        Assert.False(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 5, out _));
    }

    [Fact]
    public void IntegerPositionsStayIntegralUnderDeltaOne()
    {
        float[] x = [0f, 0f];
        float[] y = [3f, 3f];
        var pairs = new[] { (Before: 0, After: 1) };
        var carry = new int[][] { [], [] };
        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 1f, 5, out _));
        Assert.True((y[1] == 3f && x[1] == 1f) || y[1] == 4f);
        Assert.Equal(MathF.Round(x[1]), x[1]);
        Assert.Equal(MathF.Round(y[1]), y[1]);
    }

    [Fact]
    public void TwoBeforesOnDifferentRowsSettleWithoutTradingFixes()
    {
        // t on row 0 and u on row 2, both before v; v starts at row 4 (settled for t, not for u).
        // A row-snap for u would lift v back onto row 2 and re-break t; the fix must push down.
        float[] x = [0f, 0f, 50f];
        float[] y = [0f, 2f, 4f];
        var pairs = new[] { (Before: 0, After: 2), (Before: 1, After: 2) };
        var carry = new int[][] { [], [], [] };

        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 5, out int fixes));
        Assert.Equal(1, fixes);
        Assert.Equal(6f, y[2]);
    }
}
