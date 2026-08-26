namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicTightenTests
{
    private static (float W, float H) Size(int _) => (40f, 20f);

    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    [Fact]
    public void PullsALinkedNodeCloserThroughFreeSpace()
    {
        var (o, _) = Adjacency(2, (0, 1));
        var at = new Dictionary<int, (float X, float Y)> { [0] = (0f, 0f), [1] = (600f, 0f) };
        OrganicTighten.Run(at, Size, o, [], Rank(2), 40f, 16f, null, 6);
        Assert.True(at[1].X < 600f);
        Assert.True(at[1].X >= 80f - 0.01f, "never into the gap");
    }

    [Fact]
    public void NeverInvertsAnOrderedPair()
    {
        // 1 must sort after 0; pulling it toward 2 (above and left) would put it before 0.
        var (o, _) = Adjacency(3, (2, 1));
        var at = new Dictionary<int, (float X, float Y)> { [0] = (0f, 100f), [1] = (300f, 100f), [2] = (0f, 0f) };
        OrganicTighten.Run(at, Size, o, [(0, 1)], Rank(3), 40f, 16f, null, 6);
        Assert.True(at[1].Y > at[0].Y || (at[1].Y == at[0].Y && at[1].X > at[0].X));
    }

    [Fact]
    public void AClusterMovesAsOnePiece()
    {
        var (o, _) = Adjacency(4, (0, 1), (2, 3), (1, 2));
        var at = new Dictionary<int, (float X, float Y)> { [0] = (0f, 0f), [1] = (80f, 0f), [2] = (600f, 0f), [3] = (680f, 0f) };
        OrganicTighten.Run(at, Size, o, [], Rank(4), 40f, 16f, [[2, 3]], 6);
        Assert.Equal(80f, at[3].X - at[2].X);
        Assert.True(at[2].X < 600f);
    }

    [Fact]
    public void SegmentHitsCard_IgnoresATouch()
    {
        Assert.True(OrganicTighten.SegmentHitsCard((0f, 10f), (100f, 10f), (30f, 0f), (40f, 20f)));
        Assert.False(OrganicTighten.SegmentHitsCard((0f, 20f), (100f, 20f), (30f, 0f), (40f, 20f)));
        Assert.False(OrganicTighten.SegmentHitsCard((0f, 0f), (20f, 0f), (30f, 0f), (40f, 20f)));
    }
}
