namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicCascadeTests
{
    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    private static Dictionary<int, (float X, float Y)> Place(int n, List<int>[] o, List<int>[] i, HashSet<int>? pinned = null, float edgeSpacing = 0f)
    {
        var ids = Enumerable.Range(0, n).ToList();
        var depth = OrganicSubstructures.Depths(ids, o, Rank(n));
        return OrganicCascade.Place(ids, o, i, Rank(n), depth, _ => (40f, 20f), 40f, 16f, edgeSpacing, pinned ?? []);
    }

    [Fact]
    public void AWideFanWidensTheGapForItsChannels()
    {
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (0, 6));
        Assert.Equal(80f, Place(7, o, i).Values.Max(p => p.X));
        Assert.Equal(96f, Place(7, o, i, edgeSpacing: 8f).Values.Max(p => p.X));
    }

    [Fact]
    public void AChainIsOneRow()
    {
        var (o, i) = Adjacency(3, (0, 1), (1, 2));
        var at = Place(3, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[2]);
    }

    [Fact]
    public void ChildrenStackBesideTheirParentInOrderAndTheParentCentres()
    {
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (0, 3));
        var at = Place(4, o, i);
        Assert.Equal(80f, at[1].X);
        Assert.True(at[1].Y < at[2].Y && at[2].Y < at[3].Y);
        Assert.Equal(36f, at[2].Y - at[1].Y);
        float span = (at[1].Y + at[3].Y + 20f) / 2f;
        Assert.Equal(span - 10f, at[0].Y, 0.5f);
    }

    [Fact]
    public void AJoinHangsOffItsLastParentAndSitsBetweenItsParents()
    {
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (1, 3), (2, 3));
        var at = Place(4, o, i);
        Assert.Equal(160f, at[3].X);
        float lo = MathF.Min(at[1].Y, at[2].Y) + 10f;
        float hi = MathF.Max(at[1].Y, at[2].Y) + 10f;
        Assert.InRange(at[3].Y + 10f, lo, hi);
    }

    [Fact]
    public void FreeSiblingsReorderTowardWhatTheyLinkToButPinnedOnesDoNot()
    {
        // Root 0 sits at the top. Root 1 has children 2 and 3; 3 leads to 4, which 0 also links
        // to, so 3's branch is pulled up toward 0 — unless the siblings are pinned.
        var (o, i) = Adjacency(5, (0, 4), (1, 2), (1, 3), (3, 4));
        var free = Place(5, o, i);
        var pinned = Place(5, o, i, [2, 3]);
        Assert.True(free[3].Y < free[2].Y, $"free: 2 at {free[2].Y}, 3 at {free[3].Y}");
        // Pinned siblings keep their stacking order, so the picture differs; the order repair,
        // not the cascade, is what guarantees a constrained pair afterwards.
        Assert.NotEqual(free[2], pinned[2]);
    }

    [Fact]
    public void NothingOverlapsInAColumn()
    {
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (1, 3), (1, 4), (2, 5), (2, 6), (3, 6));
        var at = Place(7, o, i);
        foreach (var column in at.GroupBy(p => p.Value.X))
        {
            var sorted = column.OrderBy(p => p.Value.Y).ToList();
            for (int k = 1; k < sorted.Count; k++)
                Assert.True(sorted[k].Value.Y >= sorted[k - 1].Value.Y + 20f + 16f - 0.01f);
        }
    }
}
