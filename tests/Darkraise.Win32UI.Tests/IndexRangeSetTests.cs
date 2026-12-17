namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;

public class IndexRangeSetTests
{
    private static IndexRangeSet Of(params (int First, int Last)[] ranges)
    {
        var set = new IndexRangeSet();
        foreach (var (first, last) in ranges)
            set.AddRange(first, last);
        return set;
    }

    [Fact]
    public void AddingNeighbours_MergesThemIntoOneRange()
    {
        var set = new IndexRangeSet();

        set.Add(3);
        set.Add(5);
        set.Add(4);
        set.Add(2);

        Assert.Equal([(2, 5)], set.Ranges);
        Assert.Equal(4, set.Count);
    }

    [Fact]
    public void AddingAnIndexTwice_CountsItOnce()
    {
        var set = new IndexRangeSet();

        set.Add(7);
        set.Add(7);

        Assert.Equal([(7, 7)], set.Ranges);
        Assert.Equal(1, set.Count);
    }

    [Theory]
    [InlineData(1, 10, new[] { 0, 12 }, 13)] // overlaps the first, swallows the second, touches the third
    [InlineData(3, 4, new[] { 0, 6, 10, 12 }, 10)] // fills the gap between the first two exactly
    [InlineData(7, 9, new[] { 0, 2, 5, 12 }, 11)] // touches the second and the third: the first is unchanged
    [InlineData(20, 21, new[] { 0, 2, 5, 6, 10, 12, 20, 21 }, 10)] // touches nothing: a range of its own
    public void AddingARange_MergesEveryRangeItOverlapsOrTouches(int first, int last, int[] wantBounds, int wantCount)
    {
        var set = Of((0, 2), (5, 6), (10, 12));

        set.AddRange(first, last);

        Assert.Equal(wantBounds, set.Ranges.SelectMany(r => new[] { r.First, r.Last }));
        Assert.Equal(wantCount, set.Count);
    }

    [Fact]
    public void AddingARange_AcceptsItsEndsInEitherOrder()
    {
        var set = new IndexRangeSet();

        set.AddRange(9, 4);

        Assert.Equal([(4, 9)], set.Ranges);
        Assert.Equal(6, set.Count);
    }

    [Fact]
    public void SelectingEverythingOfAHugeList_IsOneRange()
    {
        var set = Of((0, 149_999));

        Assert.Single(set.Ranges);
        Assert.Equal(150_000, set.Count);
        Assert.True(set.Contains(149_999));
        Assert.False(set.Contains(150_000));
    }

    [Theory]
    [InlineData(4, new[] { 0, 3, 5, 9 })] // the middle splits the range
    [InlineData(0, new[] { 1, 9 })] // the first index trims the start
    [InlineData(9, new[] { 0, 8 })] // the last index trims the end
    public void Removing_SplitsOrTrimsTheRangeHoldingTheIndex(int index, int[] wantBounds)
    {
        var set = Of((0, 9));

        bool removed = set.Remove(index);

        Assert.True(removed);
        Assert.Equal(wantBounds, set.Ranges.SelectMany(r => new[] { r.First, r.Last }));
        Assert.Equal(9, set.Count);
        Assert.False(set.Contains(index));
    }

    [Fact]
    public void RemovingTheOnlyIndexOfARange_DropsTheRange()
    {
        var set = Of((2, 2), (6, 7));

        Assert.True(set.Remove(2));

        Assert.Equal([(6, 7)], set.Ranges);
    }

    [Fact]
    public void RemovingAnIndexThatIsNotThere_ChangesNothing()
    {
        var set = Of((0, 2), (5, 6));

        Assert.False(set.Remove(3));

        Assert.Equal([(0, 2), (5, 6)], set.Ranges);
        Assert.Equal(5, set.Count);
    }

    [Theory]
    [InlineData(10, new[] { 0, 3, 8, 9 }, 6)] // cuts the last range
    [InlineData(8, new[] { 0, 3 }, 4)] // drops the last range whole
    [InlineData(0, new int[0], 0)]
    public void ClampTo_DropsEveryIndexAtOrPastTheCount(int count, int[] wantBounds, int wantCount)
    {
        var set = Of((0, 3), (8, 12));

        set.ClampTo(count);

        Assert.Equal(wantBounds, set.Ranges.SelectMany(r => new[] { r.First, r.Last }));
        Assert.Equal(wantCount, set.Count);
    }

    [Fact]
    public void Indices_AreEnumeratedInAscendingOrder_WhateverTheOrderOfAdding()
    {
        var set = new IndexRangeSet();
        set.AddRange(8, 9);
        set.Add(1);
        set.AddRange(3, 4);

        Assert.Equal([1, 3, 4, 8, 9], set.Indices);
    }

    [Fact]
    public void Clear_EmptiesTheSet()
    {
        var set = Of((0, 3), (8, 12));

        set.Clear();

        Assert.Empty(set.Ranges);
        Assert.Equal(0, set.Count);
        Assert.False(set.Contains(2));
    }
}
