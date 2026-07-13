namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ProgressBarTests
{
    public ProgressBarTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext.RecordedRect Segment(ProgressBar pb)
    {
        var ctx = new RecordingDrawingContext();
        pb.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 8));
        var primary = ThemeManager.Current.Primary.Base;
        return ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color.Equals(primary));
    }

    [Fact]
    public void Indeterminate_IsFrameTickable_SoTheSchedulerCanAnimateIt()
    {
        Assert.IsAssignableFrom<IFrameTickable>(new ProgressBar { IsIndeterminate = true });
    }

    [Fact]
    public void Indeterminate_BeforeAnimating_SegmentSitsOffTheLeftEdge()
    {
        var pb = new ProgressBar
        {
            Width = 200,
            Height = 8,
            IsIndeterminate = true,
        };

        var seg = Segment(pb);

        // At rest the segment's trailing edge is at the track's left edge, so nothing is
        // visible — this is the "empty bar" the user sees when the animation never runs.
        Assert.True(seg.X + seg.W <= 0.01f, $"expected off-screen-left, got X={seg.X} W={seg.W}");
    }

    [Fact]
    public void Indeterminate_WhenTicked_SegmentSlidesIntoView()
    {
        var pb = new ProgressBar
        {
            Width = 200,
            Height = 8,
            IsIndeterminate = true,
        };
        var tickable = (IFrameTickable)pb;

        for (int i = 0; i < 40; i++) // ~640 ms ≈ half a sweep
            tickable.OnFrameTick(16f);

        var seg = Segment(pb);

        Assert.True(seg.X < 200 && seg.X + seg.W > 0, $"segment should overlap the track, got X={seg.X} W={seg.W}");
    }

    [Fact]
    public void Determinate_FillWidthReflectsValue()
    {
        var pb = new ProgressBar
        {
            Width = 200,
            Height = 8,
            Min = 0,
            Max = 100,
            Value = 50,
        };

        var seg = Segment(pb);

        Assert.Equal(100f, seg.W, 1f); // 50% of a 200px track
    }

    // ── Reduced motion (Task 5.3, M-27): indeterminate sweep slows to 2000ms instead of freezing
    // (status.md: exempt from reduced-motion zeroing) ──

    [Fact]
    public void Indeterminate_SweepCadence_Is1333ms_WhenAnimationsAreEnabled()
    {
        var pb = new ProgressBar
        {
            Width = 200,
            Height = 8,
            IsIndeterminate = true,
        };
        ((IFrameTickable)pb).OnFrameTick(1000f);

        var seg = Segment(pb);
        // animOffset = 1000 / 1333; segW = 200 * 0.3 = 60; segX = animOffset * 260 - 60
        Assert.Equal(1000f / 1333f * 260f - 60f, seg.X, 1f);
    }

    [Fact]
    public void Indeterminate_SweepCadence_SlowsTo2000ms_WhenAnimationsAreDisabled()
    {
        using var scope = new MotionSettingsScope(false);
        var pb = new ProgressBar
        {
            Width = 200,
            Height = 8,
            IsIndeterminate = true,
        };
        ((IFrameTickable)pb).OnFrameTick(1000f);

        var seg = Segment(pb);
        // animOffset = 1000 / 2000 = 0.5; segX = 0.5 * 260 - 60 = 70
        Assert.Equal(70f, seg.X, 1f);
    }

    [Fact]
    public void Indeterminate_KeepsSweeping_ReadingTheCadenceLive_MidSweepFlip()
    {
        var pb = new ProgressBar
        {
            Width = 200,
            Height = 8,
            IsIndeterminate = true,
        };
        var fx = (IFrameTickable)pb;
        fx.OnFrameTick(500f); // partway through the normal 1333ms sweep

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-sweep
        fx.OnFrameTick(500f); // this tick reads the 2000ms cadence live, not a frozen snapshot

        var seg = Segment(pb);
        Assert.True(seg.X + seg.W > 0, "the indeterminate bar must keep animating (never freeze) under reduced motion");
    }

    // ── Hug honesty (§13.1, Task 6.6): guard-only fill-type width ──

    [Fact]
    public void Unbounded_FallsBackToFiniteDefaultWidth()
    {
        var pb = new ProgressBar();
        var size = pb.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(200, size.Width); // ProgressBar.DefaultWidth
    }

    [Fact]
    public void Bounded_ReportsAvailableWidth()
    {
        var pb = new ProgressBar();
        Assert.Equal(300, pb.MeasureOverride(new Size(300, 8)).Width);
    }
}
