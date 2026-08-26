namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicCascadeTests
{
    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    private static Dictionary<int, (float X, float Y)> Place(int n, List<int>[] o, List<int>[] i, HashSet<int>? pinned = null, float edgeSpacing = 0f, float aspect = 1.6f)
    {
        var ids = Enumerable.Range(0, n).ToList();
        var depth = OrganicSubstructures.Depths(ids, o, Rank(n));
        return OrganicCascade.Place(ids, o, i, Rank(n), depth, _ => (40f, 20f), 40f, 16f, edgeSpacing, pinned ?? [], aspect);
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
    public void AChainOfThreeIsOneRow()
    {
        var (o, i) = Chain(3);
        var at = Place(3, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[2]);
    }

    [Fact]
    public void AChainOfTwelveSnakesIntoRowsOfFour()
    {
        // Budget sqrt(12 × 2880 × 1.6) ≈ 235: four items fill a row before the budget can wrap it.
        var (o, i) = Chain(12);
        var at = Place(12, o, i);
        Assert.Equal((320f, 0f), at[4]);
        Assert.Equal((80f, 36f), at[5]);
        Assert.Equal((320f, 36f), at[8]);
        Assert.Equal((80f, 72f), at[9]);
        Assert.Equal((240f, 72f), at[11]);
        AssertNoOverlap(at);
    }

    [Fact]
    public void AWiderAspectGivesLongerRows()
    {
        var (o, i) = Chain(40);
        int Rows(float aspect) => Place(40, o, i, aspect: aspect).Values.Select(p => p.Y).Distinct().Count();
        Assert.True(Rows(4f) < Rows(1.6f), $"aspect 4: {Rows(4f)} rows, aspect 1.6: {Rows(1.6f)} rows");
        Assert.True(Rows(1.6f) > 1);
    }

    [Fact]
    public void AnAspectAtOrBelowZeroReadsAsTheDefault()
    {
        var (o, i) = Chain(12);
        Assert.Equal(Place(12, o, i), Place(12, o, i, aspect: 0f));
        Assert.Equal(Place(12, o, i), Place(12, o, i, aspect: -2f));
    }

    [Fact]
    public void SixLeavesFoldIntoRowsOfFourAndTwo()
    {
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (0, 6));
        var at = Place(7, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[2]);
        Assert.Equal((240f, 0f), at[3]);
        Assert.Equal((320f, 0f), at[4]);
        Assert.Equal((80f, 36f), at[5]);
        Assert.Equal((160f, 36f), at[6]);
    }

    [Fact]
    public void AChildsSubtreePushesTheNextRowDown()
    {
        // Five children; the first has two of its own, so its block is 200 wide and 20 tall and
        // the fifth child, which wraps, starts the next row.
        var (o, i) = Adjacency(8, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (1, 6), (1, 7));
        var at = Place(8, o, i);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[6]);
        Assert.Equal((240f, 0f), at[7]);
        Assert.Equal((320f, 0f), at[2]);
        Assert.Equal((80f, 36f), at[5]);
        AssertNoOverlap(at);

        // A taller first block pushes the next row down by its height: give 1 a chain of six,
        // which snakes into two rows, so 5 starts below both.
        var (o2, i2) = Adjacency(12, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (1, 6), (6, 7), (7, 8), (8, 9), (9, 10), (10, 11));
        var at2 = Place(12, o2, i2);
        Assert.Equal((80f, 0f), at2[1]);
        Assert.Equal((160f, 36f), at2[10]);
        Assert.True(at2[5].Y >= 36f + 20f + 16f, $"5 at {at2[5]}");
        AssertNoOverlap(at2);
    }

    [Fact]
    public void TheParentIsLevelWithItsFirstChild()
    {
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (0, 3));
        var at = Place(4, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[2]);
        Assert.Equal((240f, 0f), at[3]);
    }

    [Fact]
    public void AJoinStaysInItsLastParentsBlock()
    {
        // 3 has parents 1 and 2; it hangs off 2, the deepest last-ranked one, so 2's block is
        // 2 then 3, and that block follows 1's in the row. 1 and 2 are pinned, or the reorder
        // would put 2 first (its branch links to 1).
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (1, 3), (2, 3));
        var at = Place(4, o, i, [1, 2]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[2]);
        Assert.Equal((240f, 0f), at[3]);
    }

    [Fact]
    public void RootsFoldLikeChildren()
    {
        var (o, i) = Adjacency(6);
        var at = Place(6, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((240f, 0f), at[3]);
        Assert.Equal((0f, 36f), at[4]);
        Assert.Equal((80f, 36f), at[5]);
    }

    [Fact]
    public void FreeSiblingsReorderTowardWhatTheyLinkToButPinnedOnesDoNot()
    {
        // Roots 0 and 1 share the top row; 1 has children 2 and 3, and 3's branch links back to
        // 0 at the far left, so 3 sorts before 2 — unless the siblings are pinned.
        var (o, i) = Adjacency(5, (0, 4), (1, 2), (1, 3), (3, 4));
        var free = Place(5, o, i);
        var pinned = Place(5, o, i, [2, 3]);
        Assert.True(free[3].X < free[2].X, $"free: 2 at {free[2].X}, 3 at {free[3].X}");
        Assert.NotEqual(free[2], pinned[2]);
    }

    [Fact]
    public void FreeSiblingsInOneRowSortTowardTheColumnTheyLinkTo()
    {
        // Roots 0 and 3 share the top row; 0's free children 1 and 2 follow it. 3 links to 1, so
        // 1 goes to the right end of its row, next to 3, and its link does not cross 2.
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (3, 1));
        var at = Place(4, o, i);
        Assert.Equal(at[1].Y, at[2].Y);
        Assert.True(at[1].X > at[2].X, $"1 at {at[1].X}, 2 at {at[2].X}");
    }

    [Fact]
    public void EveryRowSortsAndNothingOverlaps()
    {
        // Every sibling pinned, so the rows must hold rank order rather than the reorder's.
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (1, 3), (1, 4), (2, 5), (2, 6), (3, 6));
        foreach (float aspect in new[] { 0.5f, 1.6f, 4f })
        {
            var at = Place(7, o, i, [1, 2, 3, 4, 5, 6], aspect: aspect);
            AssertNoOverlap(at);
            // Siblings sort by (Y, then X) in rank order. 6 hangs off 3, its deeper parent, so
            // it is not one of 2's stacked children; that pair is the order repair's to hold.
            foreach (var (parent, children) in new[] { (0, new[] { 1, 2 }), (1, new[] { 3, 4 }) })
                for (int k = 1; k < children.Length; k++)
                {
                    var a = at[children[k - 1]];
                    var b = at[children[k]];
                    Assert.True(b.Y > a.Y || (b.Y == a.Y && b.X > a.X), $"aspect {aspect}: {children[k]} does not sort after {children[k - 1]} under {parent}");
                }
        }
    }
}
