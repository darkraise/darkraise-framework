namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;

public class OrganicSubstructuresTests
{
    internal static (List<int>[] Outgoing, List<int>[] Incoming) Adjacency(int n, params (int From, int To)[] links)
    {
        var outgoing = new List<int>[n];
        var incoming = new List<int>[n];
        for (int i = 0; i < n; i++)
        {
            outgoing[i] = [];
            incoming[i] = [];
        }

        foreach (var (from, to) in links)
        {
            if (from == to)
                continue;
            if (!outgoing[from].Contains(to))
                outgoing[from].Add(to);
            if (!incoming[to].Contains(from))
                incoming[to].Add(from);
        }

        for (int i = 0; i < n; i++)
        {
            outgoing[i].Sort();
            incoming[i].Sort();
        }

        return (outgoing, incoming);
    }

    [Fact]
    public void ALeafOfAHubIsASpokeAndALinkedPairIsNot()
    {
        var (o, i) = Adjacency(6, (0, 1), (0, 2), (0, 3), (4, 5));
        var hub = OrganicSubstructures.Spokes(6, o, i);
        Assert.Equal(new[] { -1, 0, 0, 0, -1, -1 }, hub);
    }

    [Fact]
    public void FanRadiusGrowsWithTheSpokesAndNeverBelowTheSpring()
    {
        var (o, i) = Adjacency(6, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5));
        var hub = OrganicSubstructures.Spokes(6, o, i);
        var inCore = new bool[6];
        inCore[0] = true;
        var constrained = new bool[6];
        var fans = OrganicSubstructures.Fans(
            6,
            hub,
            inCore,
            o,
            i,
            constrained,
            _ => (40f, 20f),
            _ => FanSpan.Full,
            40f,
            16f,
            80f
        );
        Assert.NotNull(fans[0]);
        Assert.Null(fans[1]);
        Assert.True(fans[0]!.Value.Radius >= 80f);
        Assert.True(fans[0]!.Value.Extent > fans[0]!.Value.Radius);

        var (o2, i2) = Adjacency(16, Enumerable.Range(1, 15).Select(k => (0, k)).ToArray());
        var hub2 = OrganicSubstructures.Spokes(16, o2, i2);
        var inCore2 = new bool[16];
        inCore2[0] = true;
        var wide = OrganicSubstructures.Fans(
            16,
            hub2,
            inCore2,
            o2,
            i2,
            new bool[16],
            _ => (40f, 20f),
            _ => FanSpan.Full,
            40f,
            16f,
            80f
        );
        Assert.True(wide[0]!.Value.Radius > fans[0]!.Value.Radius);
    }

    [Fact]
    public void ThreeCycleIsOneStronglyConnectedComponent()
    {
        var (o, _) = Adjacency(5, (0, 1), (1, 2), (2, 0), (2, 3), (3, 4));
        var loops = OrganicSubstructures.StronglyConnected([0, 1, 2, 3, 4], o).Where(l => l.Count > 1).ToList();
        var loop = Assert.Single(loops);
        Assert.Equal(new[] { 0, 1, 2 }, loop.OrderBy(x => x));
        Assert.Equal(new[] { 0, 1, 2 }, OrganicSubstructures.RingOrder(loop, o));
    }

    [Fact]
    public void CondensationIsAcyclicAndRankedByLowestMember()
    {
        var (o, _) = Adjacency(5, (0, 1), (1, 2), (2, 0), (2, 3), (3, 4));
        var loops = OrganicSubstructures.StronglyConnected([0, 1, 2, 3, 4], o).Where(l => l.Count > 1).ToList();
        var c = OrganicSubstructures.Condense([0, 1, 2, 3, 4], loops, o);
        Assert.Equal(3, c.Count);
        Assert.Equal(new[] { 0, 1, 2 }, c.Members[0]);
        Assert.Equal(0, c.Rank[0]);
        Assert.Equal(new[] { 1 }, c.Outgoing[0]);
        Assert.Empty(c.Incoming[0]);
        var depth = OrganicSubstructures.Depths([0, 1, 2], c.Outgoing, c.Rank);
        Assert.Equal(0, depth[0]);
        Assert.Equal(1, depth[1]);
        Assert.Equal(2, depth[2]);
    }
}
