using Darkraise.Win32UI.Graphics;

namespace Darkraise.Tests.Win32UI;

public class RecordingDrawingContextTests
{
    [Fact]
    public void Translate_ThenDraw_RecordsWorldRect()
    {
        var ctx = new RecordingDrawingContext();
        ctx.Translate(10, 20);
        ctx.FillRectangle(1, 2, 30, 40, new Color(9, 9, 9, 255));
        var r = Assert.Single(ctx.Rects);
        Assert.Equal(11f, r.X, 3);
        Assert.Equal(22f, r.Y, 3);
        Assert.Equal(30f, r.W, 3);
        Assert.Equal(40f, r.H, 3);
    }

    [Fact]
    public void WorldPivotZoom_ScalesAboutPivot_AndLaterTranslateIsWorldSpace()
    {
        // The renderer fix relies on this convention: a translate issued after a zoom is world-space.
        var ctx = new RecordingDrawingContext();
        ctx.Translate(100, 0);
        var (px, py) = ctx.TransformPoint(50, 50); // world pivot (150, 50)
        ctx.Translate(-px, -py);
        ctx.Scale(0.5f, 0.5f);
        ctx.Translate(px, py);
        ctx.Translate(10, 0); // post-zoom translate: world-space, unscaled
        var (wx, wy) = ctx.TransformPoint(50, 50);
        Assert.Equal(160f, wx, 3); // pivot stays (150,50), +10 unscaled
        Assert.Equal(50f, wy, 3);
    }

    [Fact]
    public void SaveRestore_RoundTripsTransform()
    {
        var ctx = new RecordingDrawingContext();
        ctx.Translate(5, 5);
        uint s = ctx.SaveState();
        ctx.Scale(2, 2);
        ctx.RestoreState(s);
        var (x, y) = ctx.TransformPoint(1, 1);
        Assert.Equal(6f, x, 3);
        Assert.Equal(6f, y, 3);
    }

    [Fact]
    public void Paths_RecordBoundsAndPointCounts()
    {
        var ctx = new RecordingDrawingContext();
        using var path = ctx.CreatePath();
        path.MoveTo(10, 10);
        path.LineTo(30, 40);
        path.BezierTo(32, 42, 34, 44, 36, 46);
        ctx.StrokePath(path, new Color(255, 0, 0), 2f);

        var stroke = Assert.Single(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Equal(10, stroke.X);
        Assert.Equal(10, stroke.Y);
        Assert.Equal(26, stroke.W); // 36 - 10
        Assert.Equal(36, stroke.H); // 46 - 10
        Assert.Equal(2f, stroke.Thickness);
        Assert.Equal(3, ctx.PathPointCounts[^1]); // MoveTo + LineTo + BezierTo endpoints
    }
}
