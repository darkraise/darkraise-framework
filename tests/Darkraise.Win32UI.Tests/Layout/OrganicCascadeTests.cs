namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicCascadeTests
{
    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    private static Dictionary<int, (float X, float Y)> Place(
        int n,
        List<int>[] o,
        List<int>[] i,
        HashSet<int>? pinned = null,
        float edgeSpacing = 0f,
        int fold = 8,
        float minimumGap = 0f
    )
    {
        var ids = Enumerable.Range(0, n).ToList();
        var depth = OrganicSubstructures.Depths(ids, o, Rank(n));
        return OrganicCascade.Place(
            ids,
            o,
            i,
            Rank(n),
            depth,
            _ => (40f, 20f),
            40f,
            16f,
            edgeSpacing,
            pinned ?? [],
            fold,
            minimumGap
        );
    }

    private static (List<int>[] Outgoing, List<int>[] Incoming) Chain(int n) =>
        Adjacency(n, Enumerable.Range(0, n - 1).Select(k => (k, k + 1)).ToArray());

    private static void AssertNoOverlap(Dictionary<int, (float X, float Y)> at)
    {
        var ids = at.Keys.OrderBy(id => id).ToList();
        for (int a = 0; a < ids.Count; a++)
        for (int b = a + 1; b < ids.Count; b++)
        {
            var p = at[ids[a]];
            var q = at[ids[b]];
            bool overlap = p.X < q.X + 40f && q.X < p.X + 40f && p.Y < q.Y + 20f && q.Y < p.Y + 20f;
            Assert.False(overlap, $"{ids[a]} at {p} overlaps {ids[b]} at {q}");
        }
    }

    [Fact]
    public void AWideFanWidensTheGapForItsChannels()
    {
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (0, 6));
        Assert.Equal(80f, Place(7, o, i)[1].X);
        Assert.Equal(96f, Place(7, o, i, edgeSpacing: 8f)[1].X);
    }

    [Fact]
    public void TheGapIsNeverNarrowerThanTheMinimum()
    {
        var (o, i) = Chain(2);
        Assert.Equal(80f, Place(2, o, i)[1].X);
        Assert.Equal(100f, Place(2, o, i, minimumGap: 60f)[1].X);
        Assert.Equal(80f, Place(2, o, i, minimumGap: 10f)[1].X);
    }

    [Fact]
    public void AChainIsOneRow()
    {
        var (o, i) = Chain(3);
        var at = Place(3, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[2]);
    }

    [Fact]
    public void ChildrenStackBesideTheirParentLevelWithTheFirst()
    {
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (0, 3));
        var at = Place(4, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((80f, 36f), at[2]);
        Assert.Equal((80f, 72f), at[3]);
    }

    [Fact]
    public void SubtreeHeightsSumSoBranchesNeverInterleave()
    {
        // 1 has two children of its own, so its subtree is 56 tall and 2 starts below it.
        var (o, i) = Adjacency(5, (0, 1), (0, 2), (1, 3), (1, 4));
        var at = Place(5, o, i);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[3]);
        Assert.Equal((160f, 36f), at[4]);
        Assert.Equal((80f, 72f), at[2]);
        AssertNoOverlap(at);
    }

    [Fact]
    public void AJoinMovesToItsParentsMeanRow()
    {
        // 3 has parents 1 and 2 and hangs off 2, the last-ranked one; as 2's only child it is free
        // to move, and its parents' middles are 10 and 46, so it lands with its middle at 28.
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (1, 3), (2, 3));
        var at = Place(4, o, i, [1, 2]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((80f, 36f), at[2]);
        Assert.Equal((160f, 18f), at[3]);
    }

    [Fact]
    public void AJoinNeverPassesTheSiblingsAroundIt()
    {
        // 4 has parents 1 and 2 and hangs off 2 after 2's own child 3. Its parents' mean row is
        // above 3, but 3 comes first in 2's list, so 4 stays just below 3's subtree.
        var (o, i) = Adjacency(5, (0, 1), (0, 2), (2, 3), (2, 4), (1, 4));
        var at = Place(5, o, i, [1, 2, 3, 4]);
        Assert.Equal((160f, 36f), at[3]);
        Assert.Equal((160f, 72f), at[4]);
        AssertNoOverlap(at);
    }

    [Fact]
    public void AnUnconstrainedJoinMovesPastAnUnconstrainedSibling()
    {
        // The same shape with only 0's children pinned: 3 and 4 are free, so 4 goes to its
        // parents' mean row above 3, and 3 stacks under it.
        var (o, i) = Adjacency(5, (0, 1), (0, 2), (2, 3), (2, 4), (1, 4));
        var at = Place(5, o, i, [1, 2]);
        Assert.Equal((160f, 18f), at[4]);
        Assert.True(at[3].Y >= 18f + 20f + 16f, $"3 at {at[3]}");
        AssertNoOverlap(at);
    }

    [Fact]
    public void ALongChainWrapsUnderItself()
    {
        var (o, i) = Chain(12);
        var at = Place(12, o, i, fold: 4);
        Assert.Equal((240f, 0f), at[3]);
        Assert.Equal((0f, 36f), at[4]);
        Assert.Equal((240f, 36f), at[7]);
        Assert.Equal((0f, 72f), at[8]);
        Assert.Equal((240f, 72f), at[11]);
        Assert.Equal(4, at.Values.Select(p => p.X).Distinct().Count());
        AssertNoOverlap(at);
    }

    [Fact]
    public void AWrappedChainPushesTheNextSiblingBelowItsRows()
    {
        // 0 has children 1 and 2; 1 starts a chain of six that wraps after four, so 2 sits below
        // both rows of that chain.
        var (o, i) = Adjacency(8, (0, 1), (0, 2), (1, 3), (3, 4), (4, 5), (5, 6), (6, 7));
        var at = Place(8, o, i, fold: 4);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((320f, 0f), at[5]);
        Assert.Equal((80f, 36f), at[6]);
        Assert.Equal((80f, 72f), at[2]);
        AssertNoOverlap(at);
    }

    [Fact]
    public void AFoldBelowTwoReadsAsTwo()
    {
        var (o, i) = Chain(5);
        Assert.Equal(Place(5, o, i, fold: 2), Place(5, o, i, fold: 0));
        Assert.Equal(2, Place(5, o, i, fold: 1).Values.Select(p => p.X).Distinct().Count());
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
        Assert.NotEqual(free[2], pinned[2]);
    }

    [Fact]
    public void EverySiblingSetKeepsRankOrderAndNothingOverlaps()
    {
        // Every sibling pinned, so the rows must hold rank order rather than the reorder's. 6 hangs
        // off 3, its deeper parent, so it is not one of 2's stacked children.
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (1, 3), (1, 4), (2, 5), (2, 6), (3, 6));
        var at = Place(7, o, i, [1, 2, 3, 4, 5, 6]);
        AssertNoOverlap(at);
        foreach (var (parent, children) in new[] { (0, new[] { 1, 2 }), (1, new[] { 3, 4 }) })
            for (int k = 1; k < children.Length; k++)
            {
                var a = at[children[k - 1]];
                var b = at[children[k]];
                Assert.True(
                    b.Y > a.Y || (b.Y == a.Y && b.X > a.X),
                    $"{children[k]} does not sort after {children[k - 1]} under {parent}"
                );
            }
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
