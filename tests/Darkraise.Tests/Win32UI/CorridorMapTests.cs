namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class CorridorMapTests
{
    private static GraphRect Card(float x, float y) => new(x, y, 100f, 40f);

    /// <summary>Three columns of three cards, 200 apart in x and 100 in y.</summary>
    private static List<GraphRect> Grid()
    {
        var rects = new List<GraphRect>();
        for (int c = 0; c < 3; c++)
            for (int r = 0; r < 3; r++)
                rects.Add(Card(c * 200f, r * 100f));
        return rects;
    }

    [Fact]
    public void RectGrid_FindsEveryRectangleOverlappingTheArea()
    {
        var rects = Grid();
        var grid = new RectGrid(rects, new GraphRect(-50f, -50f, 700f, 400f));
        var hits = new List<int>();
        grid.Query(new GraphRect(190f, 90f, 20f, 20f), hits);
        Assert.Equal(new[] { 4 }, hits);
        grid.Query(new GraphRect(90f, 30f, 120f, 80f), hits);
        Assert.Equal(new[] { 0, 1, 3, 4 }, hits);
        grid.Query(new GraphRect(1000f, 1000f, 5f, 5f), hits);
        Assert.Empty(hits);
    }

    [Fact]
    public void GrownObstaclesAndBoundsCoverTheDrawingWithPadding()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        Assert.Equal(9, map.Obstacles.Count);
        Assert.Equal(new GraphRect(-6f, -6f, 112f, 52f), map.Obstacles[0]);
        Assert.Equal(-6f - CorridorMap.OuterPadding, map.Bounds.X);
        Assert.Equal(506f + CorridorMap.OuterPadding, map.Bounds.Right);
    }

    [Fact]
    public void NoCellOverlapsAnObstacle()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        Assert.NotEmpty(map.Cells);
        foreach (var cell in map.Cells)
            foreach (var obstacle in map.Obstacles)
                Assert.False(Overlaps(cell.Rect, obstacle), $"{cell} overlaps {obstacle}");
    }

    [Fact]
    public void TheGapBetweenTwoColumnsIsOneVerticalCell()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        var gap = map.CellAt(new GraphPoint(150f, 120f), vertical: true);
        Assert.True(gap >= 0);
        var rect = map.Cells[gap].Rect;
        Assert.True(map.Cells[gap].Vertical);
        Assert.Equal(106f, rect.X, 0.01f);
        Assert.Equal(194f, rect.Right, 0.01f);
        // The column gap runs the whole height of the drawing: nothing sits in it.
        Assert.True(rect.Y <= map.Bounds.Y + 0.01f && rect.Bottom >= map.Bounds.Bottom - 0.01f);
    }

    [Fact]
    public void TheGapBetweenTwoRowsIsOneHorizontalCell()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        var gap = map.CellAt(new GraphPoint(250f, 70f), vertical: false);
        Assert.True(gap >= 0);
        var rect = map.Cells[gap].Rect;
        Assert.False(map.Cells[gap].Vertical);
        Assert.Equal(46f, rect.Y, 0.01f);
        Assert.Equal(94f, rect.Bottom, 0.01f);
        Assert.True(rect.X <= map.Bounds.X + 0.01f && rect.Right >= map.Bounds.Right - 0.01f);
    }

    [Fact]
    public void JitteredRowsStillMergeIntoOneCell()
    {
        var rects = Grid();
        // Nudge every card by up to 1.5 units: the boundaries no longer line up exactly.
        for (int i = 0; i < rects.Count; i++)
            rects[i] = new GraphRect(rects[i].X + ((i * 7) % 4) - 1.5f, rects[i].Y + ((i * 5) % 4) - 1.5f, rects[i].Width, rects[i].Height);
        var aligned = CorridorMap.Build(Grid(), 6f);
        var jittered = CorridorMap.Build(rects, 6f);
        Assert.Equal(aligned.Cells.Count, jittered.Cells.Count);
        foreach (var cell in jittered.Cells)
            foreach (var obstacle in jittered.Obstacles)
                Assert.False(Overlaps(cell.Rect, obstacle));
    }

    [Fact]
    public void CellsNarrowerThanTwoMarginsAreDropped()
    {
        // Two cards 8 units apart with a margin of 6: the grown rectangles overlap, so no
        // vertical cell lies between them.
        var map = CorridorMap.Build([Card(0f, 0f), Card(108f, 0f)], 6f);
        Assert.Equal(-1, map.CellAt(new GraphPoint(104f, 20f), vertical: true));
    }

    [Fact]
    public void CellOfRun_FindsTheCellHoldingAFreeRunAndRejectsAnObstructedOne()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        int gap = map.CellOfRun(new GraphPoint(150f, 20f), new GraphPoint(150f, 220f));
        Assert.Equal(map.CellAt(new GraphPoint(150f, 120f), vertical: true), gap);
        Assert.Equal(-1, map.CellOfRun(new GraphPoint(50f, 20f), new GraphPoint(50f, 220f)));
        int row = map.CellOfRun(new GraphPoint(0f, 70f), new GraphPoint(500f, 70f));
        Assert.Equal(map.CellAt(new GraphPoint(250f, 70f), vertical: false), row);
    }

    [Fact]
    public void SegmentHitsObstacle_SkipsTheTwoEndpointsOnly()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        // From card 0 (column 0, row 0) straight through card 3 (column 1, row 0) to card 6.
        Assert.True(map.SegmentHitsObstacle(new GraphPoint(100f, 20f), new GraphPoint(400f, 20f), 0, 6));
        Assert.False(map.SegmentHitsObstacle(new GraphPoint(100f, 20f), new GraphPoint(200f, 20f), 0, 3));
        Assert.False(map.SegmentHitsObstacle(new GraphPoint(150f, -40f), new GraphPoint(150f, 300f), -1, -1));
    }

    private static bool Overlaps(GraphRect a, GraphRect b) =>
        a.X < b.Right - 0.001f && b.X < a.Right - 0.001f && a.Y < b.Bottom - 0.001f && b.Y < a.Bottom - 0.001f;
}
