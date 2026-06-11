using Darkraise.Win32UI.Graphics;

namespace Darkraise.Tests.Win32UI;

public class OverlayMotionTests
{
    [Fact]
    public void EaseOut_Endpoints()
    {
        Assert.Equal(0f, OverlayMotion.EaseOut(0f));
        Assert.Equal(1f, OverlayMotion.EaseOut(1f));
    }

    [Fact]
    public void EaseOut_IsCubic()
    {
        Assert.Equal(0.875f, OverlayMotion.EaseOut(0.5f), 4); // 1 - 0.5^3
    }

    [Fact]
    public void EaseOut_ClampsAndIsMonotonic()
    {
        Assert.Equal(0f, OverlayMotion.EaseOut(-1f));
        Assert.Equal(1f, OverlayMotion.EaseOut(2f));
        float prev = -1f;
        for (float p = 0f; p <= 1.001f; p += 0.05f)
        {
            float e = OverlayMotion.EaseOut(p);
            Assert.True(e >= prev);
            prev = e;
        }
    }

    [Fact]
    public void Opacity_EqualsEaseOut()
    {
        Assert.Equal(OverlayMotion.EaseOut(0.3f), OverlayMotion.Opacity(0.3f));
    }

    [Fact]
    public void Apply_AtProgressOne_IsIdentity()
    {
        var ctx = new RecordingDrawingContext();
        OverlayMotion.Apply(ctx, 1f, 50, 50, 0, 8);
        var (x, y) = ctx.TransformPoint(10, 10);
        Assert.Equal(10f, x, 3);
        Assert.Equal(10f, y, 3);
    }

    [Fact]
    public void Apply_AtProgressZero_ScalesAboutPivotAndOffsets()
    {
        var ctx = new RecordingDrawingContext();
        OverlayMotion.Apply(ctx, 0f, 50, 50, 0, 8, startScale: 0.95f);
        var (x, y) = ctx.TransformPoint(50, 50);
        Assert.Equal(50f, x, 3); // pivot fixed under the zoom
        Assert.Equal(58f, y, 3); // slide offset fully applied at progress 0
    }
}
