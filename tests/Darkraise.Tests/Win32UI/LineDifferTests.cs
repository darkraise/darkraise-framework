namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Diff;

/// <summary>Line-level diff: prefix/suffix trim then LCS, classifying hunks as Added / Deleted / Modified.</summary>
public class LineDifferTests
{
    [Fact]
    public void Identical_NoHunks()
    {
        Assert.Empty(LineDiffer.Compute(["a", "b", "c"], ["a", "b", "c"]));
    }

    [Fact]
    public void Insertion_IsAdded()
    {
        var hunks = LineDiffer.Compute(["a", "c"], ["a", "b", "c"]);
        var h = Assert.Single(hunks);
        Assert.Equal(ChangeKind.Added, h.Kind);
        Assert.Equal(1, h.CurStart);
        Assert.Equal(1, h.CurCount);
        Assert.Equal(0, h.BaseCount);
    }

    [Fact]
    public void Deletion_IsDeleted()
    {
        var hunks = LineDiffer.Compute(["a", "b", "c"], ["a", "c"]);
        var h = Assert.Single(hunks);
        Assert.Equal(ChangeKind.Deleted, h.Kind);
        Assert.Equal(1, h.CurStart); // the deleted line sat before current line 1
        Assert.Equal(0, h.CurCount);
        Assert.Equal(1, h.BaseStart);
        Assert.Equal(1, h.BaseCount);
    }

    [Fact]
    public void Change_IsModified()
    {
        var hunks = LineDiffer.Compute(["a", "b", "c"], ["a", "B", "c"]);
        var h = Assert.Single(hunks);
        Assert.Equal(ChangeKind.Modified, h.Kind);
        Assert.Equal(1, h.CurStart);
        Assert.Equal(1, h.CurCount);
        Assert.Equal(1, h.BaseCount);
    }

    [Fact]
    public void MultipleHunks_AreOrdered()
    {
        var hunks = LineDiffer.Compute(["a", "b", "c", "d", "e"], ["a", "B", "c", "d", "E"]);
        Assert.Equal(2, hunks.Count);
        Assert.Equal(1, hunks[0].CurStart);
        Assert.Equal(4, hunks[1].CurStart);
    }

    [Fact]
    public void EmptyBaseline_AllAdded()
    {
        var hunks = LineDiffer.Compute([], ["a", "b"]);
        var h = Assert.Single(hunks);
        Assert.Equal(ChangeKind.Added, h.Kind);
        Assert.Equal(0, h.CurStart);
        Assert.Equal(2, h.CurCount);
    }

    [Fact]
    public void HugeDiff_FallsBackToOneCoarseHunk()
    {
        var baseline = System.Linq.Enumerable.Range(0, 2000).Select(i => "b" + i).ToArray();
        var current = System.Linq.Enumerable.Range(0, 600).Select(i => "c" + i).ToArray();
        var h = Assert.Single(LineDiffer.Compute(baseline, current)); // > 1M cells → coarse single hunk
        Assert.Equal(0, h.CurStart);
        Assert.Equal(600, h.CurCount);
        Assert.Equal(2000, h.BaseCount);
    }
}
