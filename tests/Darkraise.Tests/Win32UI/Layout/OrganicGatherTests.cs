namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicGatherTests
{
    private static (float W, float H) Size(int _) => (40f, 20f);

    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    [Fact]
    public void PullsTwoLinkedUnitsToOneGapAndKeepsEachRigid()
    {
        // Hub 0 with spokes 1, 2 above and below it; hub 3 with spokes 4, 5; 0 -> 3, far apart.
        var (o, _) = Adjacency(6, (0, 1), (0, 2), (0, 3), (3, 4), (3, 5));
        var at = new Dictionary<int, (float X, float Y)>
        {
            [0] = (0f, 100f),
            [1] = (60f, 40f),
            [2] = (60f, 160f),
            [3] = (600f, 100f),
            [4] = (540f, 40f),
            [5] = (540f, 160f),
        };
        var before = at.ToDictionary(p => p.Key, p => p.Value);
        OrganicGather.Run(
            at,
            Size,
            o,
            [],
            Rank(6),
            40f,
            16f,
            [
                [0, 1, 2],
                [3, 4, 5],
            ]
        );

        foreach (var (hub, spoke) in new[] { (0, 1), (0, 2), (3, 4), (3, 5) })
        {
            Assert.Equal(before[spoke].X - before[hub].X, at[spoke].X - at[hub].X);
            Assert.Equal(before[spoke].Y - before[hub].Y, at[spoke].Y - at[hub].Y);
        }

        // The nearest cards across the two units — 1/2 against 4/5 on the same rows — end two gaps apart.
        Assert.Equal(80f, at[4].X - (at[1].X + 40f));
        Assert.Equal(80f, at[5].X - (at[2].X + 40f));
    }

    [Fact]
    public void ClosesAlongYToo()
    {
        var (o, _) = Adjacency(2, (0, 1));
        var at = new Dictionary<int, (float X, float Y)> { [0] = (0f, 0f), [1] = (0f, 400f) };
        OrganicGather.Run(at, Size, o, [], Rank(2), 40f, 16f, null);
        Assert.Equal(52f, at[1].Y - at[0].Y);
    }

    [Fact]
    public void NeverInvertsAnOrderedPairNorAFlowLink()
    {
        // 1 sorts after 0 and is linked to 2 above; 3 flows a column right of 1 and pulls it right.
        var (o, _) = Adjacency(4, (2, 1), (1, 3));
        var at = new Dictionary<int, (float X, float Y)>
        {
            [0] = (0f, 100f),
            [1] = (0f, 300f),
            [2] = (0f, 0f),
            [3] = (400f, 300f),
        };
        OrganicGather.Run(at, Size, o, [(0, 1)], Rank(4), 40f, 16f, null);
        Assert.True(at[1].Y > at[0].Y || (at[1].Y == at[0].Y && at[1].X > at[0].X));
        Assert.True(at[1].X + 40f + 40f <= at[3].X + 0.01f, $"1 at {at[1].X} against 3 at {at[3].X}");
    }

    [Fact]
    public void ACardAlreadyInsideTheClearanceBlocksTheMove()
    {
        // 1 sits one gap right of 0 (as the separation pass leaves it) and 2, linked to 0, lies far right.
        var (o, _) = Adjacency(3, (0, 2));
        var at = new Dictionary<int, (float X, float Y)>
        {
            [0] = (0f, 0f),
            [1] = (80f, 0f),
            [2] = (600f, 0f),
        };
        OrganicGather.Run(at, Size, o, [], Rank(3), 40f, 16f, null);
        Assert.Equal(0f, at[0].X);
        Assert.True(at[1].X + 40f + 80f <= at[2].X + 0.01f, $"2 at {at[2].X} slid through 1 at {at[1].X}");
    }

    [Fact]
    public void ALoneUnitSlidesToTheLeftEdgeRigidly()
    {
        var (o, _) = Adjacency(3, (0, 1), (0, 2));
        var at = new Dictionary<int, (float X, float Y)>
        {
            [0] = (100f, 100f),
            [1] = (160f, 40f),
            [2] = (160f, 160f),
        };
        OrganicGather.Run(
            at,
            Size,
            o,
            [],
            Rank(3),
            40f,
            16f,
            [
                [0, 1, 2],
            ]
        );
        Assert.Equal((0f, 100f), at[0]);
        Assert.Equal((60f, 40f), at[1]);
        Assert.Equal((60f, 160f), at[2]);
    }

    [Fact]
    public void AChainCompactsToTwoGapsBehindWhatItFlowsFrom()
    {
        var (o, _) = Adjacency(3, (0, 1), (1, 2));
        var at = new Dictionary<int, (float X, float Y)>
        {
            [0] = (0f, 0f),
            [1] = (400f, 0f),
            [2] = (900f, 0f),
        };
        OrganicGather.Run(at, Size, o, [], Rank(3), 40f, 16f, null);
        Assert.Equal(120f, at[1].X);
        Assert.Equal(240f, at[2].X);
    }

    [Fact]
    public void AWrappedLinkIsNeverLiftedOntoItsUpstreamRow()
    {
        // 1 → 2 is a wrapped chain link: 2 sits left of and below 1, with nothing within the
        // clearance above it (0, 1's other neighbour, sits far below). The gather would lift 2
        // level with 1 — and then the two ends of a backward link share a row and the router has
        // no corridor between them. It may rise, and 1 may come down to meet it, but their rows
        // stay two gaps apart.
        var (o, _) = Adjacency(3, (0, 1), (1, 2));
        var at = new Dictionary<int, (float X, float Y)>
        {
            [0] = (0f, 600f),
            [1] = (400f, 0f),
            [2] = (100f, 300f),
        };
        OrganicGather.Run(at, Size, o, [], Rank(3), 40f, 16f, null);
        Assert.True(
            at[2].Y >= at[1].Y + 20f + 32f || at[2].Y + 20f + 32f <= at[1].Y,
            $"2 at {at[2]} is within a clearance of 1's row at {at[1]}"
        );
        Assert.True(MathF.Abs(at[1].Y - at[2].Y) < 300f, $"the two ends did not close at all: 1 at {at[1]}, 2 at {at[2]}");
    }
}
