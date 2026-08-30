namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;

public class PointGridTests
{
    [Fact]
    public void PointsWithinTheRadiusSquareComeBackSortedAndOnce()
    {
        var grid = new PointGrid(10f);
        grid.AddPoint(5, 0f, 0f);
        grid.AddPoint(2, 12f, 0f);
        grid.AddPoint(9, 100f, 100f);
        var hits = new List<int>();

        grid.QueryPoints(1f, 1f, 15f, hits);

        Assert.Equal(new[] { 2, 5 }, hits);
    }

    [Fact]
    public void ALongDiagonalSegmentIsFoundOnlyNearItsLine()
    {
        var grid = new PointGrid(10f);
        grid.AddSegment(7, 0f, 0f, 1000f, 1000f);
        var hits = new List<int>();

        grid.QuerySegments(500f, 505f, 5f, hits);
        Assert.Equal(new[] { 7 }, hits);

        grid.QuerySegments(500f, 100f, 5f, hits);
        Assert.Empty(hits);
    }

    [Fact]
    public void ClearForgetsEverything()
    {
        var grid = new PointGrid(10f);
        grid.AddPoint(1, 0f, 0f);
        grid.Clear();
        var hits = new List<int>();
        grid.QueryPoints(0f, 0f, 1f, hits);
        Assert.Empty(hits);
    }
}
