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
        // Mirrors the engine: ops post-multiply, so a translate issued AFTER a zoom
        // is NOT scaled — this is the exact convention the renderer fix relies on.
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
}
