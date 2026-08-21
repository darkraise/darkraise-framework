using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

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
    public void DrawImageData_RecordsDestRectPixelDimsAndOpacity()
    {
        var ctx = new RecordingDrawingContext();
        ctx.Translate(10, 20);
        var pixels = new byte[8 * 6 * 4];
        ctx.DrawImageData(pixels, 8, 6, dx: 1, dy: 2, dw: 30, dh: 40, opacity: 0.5f);

        var img = Assert.Single(ctx.Images);
        Assert.Equal("DrawImageData", img.Op);
        Assert.Equal(11f, img.DestX, 3);
        Assert.Equal(22f, img.DestY, 3);
        Assert.Equal(30f, img.DestW, 3);
        Assert.Equal(40f, img.DestH, 3);
        Assert.Equal(8, img.PixelWidth);
        Assert.Equal(6, img.PixelHeight);
        Assert.Equal(0.5f, img.Opacity);
    }

    [Fact]
    public void DrawRetainedBitmap_RecordsDestRectSourceRectPixelDimsInterpolationAndOpacity()
    {
        var ctx = new RecordingDrawingContext();
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var bitmap = new RetainedBitmap(IntPtr.Zero, 64, 32, 0, manager);
        ctx.Translate(5, 5);
        ctx.DrawRetainedBitmap(
            bitmap,
            dx: 0,
            dy: 0,
            dw: 16,
            dh: 16,
            sx: 4,
            sy: 8,
            sw: 20,
            sh: 10,
            BitmapInterpolation.Linear,
            opacity: 0.75f
        );

        var img = Assert.Single(ctx.Images);
        Assert.Equal("DrawRetainedBitmap", img.Op);
        Assert.Equal(5f, img.DestX, 3);
        Assert.Equal(5f, img.DestY, 3);
        Assert.Equal(16f, img.DestW, 3);
        Assert.Equal(16f, img.DestH, 3);
        Assert.Equal(4f, img.SrcX, 3);
        Assert.Equal(8f, img.SrcY, 3);
        Assert.Equal(20f, img.SrcW, 3);
        Assert.Equal(10f, img.SrcH, 3);
        Assert.Equal(64, img.PixelWidth);
        Assert.Equal(32, img.PixelHeight);
        Assert.Equal(BitmapInterpolation.Linear, img.Interpolation);
        Assert.Equal(0.75f, img.Opacity);
    }

    [Fact]
    public void ImageDraws_ShareSequenceCounterWithOtherRecordedOps()
    {
        var ctx = new RecordingDrawingContext();
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var bitmap = new RetainedBitmap(IntPtr.Zero, 4, 4, 0, manager);
        ctx.FillRectangle(0, 0, 10, 10, new Color(1, 1, 1, 255));
        ctx.DrawImageData(new byte[4 * 4], 4, 4, 0, 0, 4, 4);
        ctx.DrawRetainedBitmap(bitmap, 0, 0, 4, 4, 0, 0, 4, 4, BitmapInterpolation.NearestNeighbor);

        Assert.Equal(2, ctx.Images.Count);
        Assert.True(ctx.Rects[0].Sequence < ctx.Images[0].Sequence);
        Assert.True(ctx.Images[0].Sequence < ctx.Images[1].Sequence);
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
