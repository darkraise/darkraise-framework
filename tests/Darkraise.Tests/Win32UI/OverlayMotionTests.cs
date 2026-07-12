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
    public void EaseOut_DelegatesToTheSharedEntranceCurve()
    {
        // Task 5.1's private fake cubic died — EaseOut is now a thin pass-through onto the real §7
        // Entrance bezier, for the callers (ScrollbarPainter, Sidebar, DockPane) with no distinct
        // exit treatment.
        Assert.Equal(Easing.Entrance(0.3f), OverlayMotion.EaseOut(0.3f), 5);
        Assert.Equal(Easing.Entrance(0.5f), OverlayMotion.EaseOut(0.5f), 5);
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
    public void Opacity_Entering_MatchesEntranceCurve()
    {
        Assert.Equal(Easing.Entrance(0.3f), OverlayMotion.Opacity(0.3f, entering: true), 5);
    }

    [Fact]
    public void Opacity_Exiting_MatchesEntranceCurve_ByTheReflectionIdentity()
    {
        // Ease(progress, exiting) = 1 - Exit(1 - progress) = Entrance(progress) by construction
        // (Exit is Entrance's time-reflection) — a continuous shown-ness progress that reverses
        // direction produces the mirror-image timing automatically; no separate exit branch value.
        for (float p = 0f; p <= 1f; p += 0.25f)
            Assert.Equal(OverlayMotion.Opacity(p, entering: true), OverlayMotion.Opacity(p, entering: false), 5);
    }

    [Fact]
    public void Apply_AtProgressOne_IsIdentity()
    {
        var ctx = new RecordingDrawingContext();
        OverlayMotion.Apply(ctx, 1f, entering: true, 50, 50, 0, 8);
        var (x, y) = ctx.TransformPoint(10, 10);
        Assert.Equal(10f, x, 3);
        Assert.Equal(10f, y, 3);
    }

    [Fact]
    public void Apply_AtProgressZero_ScalesAboutPivotAndOffsets()
    {
        var ctx = new RecordingDrawingContext();
        OverlayMotion.Apply(ctx, 0f, entering: true, 50, 50, 0, 8, startScale: 0.95f);
        var (x, y) = ctx.TransformPoint(50, 50);
        Assert.Equal(50f, x, 3); // pivot fixed under the zoom
        Assert.Equal(58f, y, 3); // slide offset fully applied at progress 0
    }
}
