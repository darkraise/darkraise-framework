namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SmoothScrollerTests
{
    private static int SettleOffset(SmoothScrollerClock clock, SmoothScroller s, int maxScroll)
    {
        for (int i = 0; i < 1000 && s.Tick(16, maxScroll); i++)
            clock.Advance(16);
        return s.Offset;
    }

    [Fact]
    public void ScrollByPixels_EasesTowardTarget_OverMultipleFrames()
    {
        using var clock = new SmoothScrollerClock();
        var s = new SmoothScroller();
        Assert.True(s.ScrollByPixels(-100, 1000));
        Assert.True(s.IsAnimating);
        Assert.Equal(0, s.Offset); // elapsed 0 — not moved yet
        clock.Advance(16);
        int afterOne = s.Offset;
        Assert.InRange(afterOne, 1, 99); // eased part-way (~35)
        Assert.Equal(100, SettleOffset(clock, s, 1000));
        Assert.False(s.IsAnimating);
    }

    [Fact]
    public void ScrollByPixels_ReturnsFalse_WhenNothingScrolls()
    {
        var s = new SmoothScroller();
        Assert.False(s.ScrollByPixels(-100, 0)); // maxScroll 0
    }

    [Fact]
    public void ScrollByPixels_ClampsTargetToRange()
    {
        using var clock = new SmoothScrollerClock();
        var s = new SmoothScroller();
        s.ScrollByPixels(-10000, 200);
        Assert.Equal(200, SettleOffset(clock, s, 200));
    }

    [Fact]
    public void Reversal_SnapsAwayStaleMomentum()
    {
        using var clock = new SmoothScrollerClock();
        var s = new SmoothScroller();
        s.ScrollByPixels(-500, 1000); // heading down
        clock.Advance(16);
        int mid = s.Offset;
        s.ScrollByPixels(100, 1000); // reverse: scroll up
        int settled = SettleOffset(clock, s, 1000);
        Assert.True(settled < mid + 50);
    }

    [Fact]
    public void SnapTo_BypassesEasing()
    {
        var s = new SmoothScroller();
        s.SnapTo(120);
        Assert.Equal(120, s.Offset);
        Assert.False(s.IsAnimating);
    }

    [Fact]
    public void ClampTo_PullsOffsetIntoRange_WhenContentShrinks()
    {
        var s = new SmoothScroller();
        s.SnapTo(500);
        s.ClampTo(100);
        Assert.Equal(100, s.Offset);
    }

    // The defining property of the fix: the offset depends ONLY on elapsed wall-clock
    // time, not on how many frame-ticks occurred — exactly what judder violates.
    [Fact]
    public void Offset_DependsOnlyOnElapsedTime_NotFrameCount()
    {
        using var clock = new SmoothScrollerClock();
        var many = new SmoothScroller();
        var few = new SmoothScroller();
        Assert.True(many.ScrollByPixels(-300, 1000));
        Assert.True(few.ScrollByPixels(-300, 1000));

        for (int i = 0; i < 12; i++) // 'many' ticks every 4ms
        {
            clock.Advance(4);
            many.Tick(4, 1000);
        }
        // 'few' saw the same 48ms of wall-clock but zero ticks.
        Assert.True(many.Offset > 0);
        Assert.Equal(many.Offset, few.Offset);
    }

    [Fact]
    public void IsAnimating_SettlesFromClock_WithoutTick()
    {
        using var clock = new SmoothScrollerClock();
        var s = new SmoothScroller();
        Assert.True(s.ScrollByPixels(-100, 1000));
        Assert.True(s.IsAnimating);
        clock.Advance(500); // well past settle, with NO Tick() call
        Assert.False(s.IsAnimating); // settles purely from the clock
        Assert.Equal(100, s.Offset); // snapped to target
    }

    [Fact]
    public void Offset_FollowsClosedFormEaseCurve()
    {
        using var clock = new SmoothScrollerClock();
        var s = new SmoothScroller();
        s.ScrollByPixels(-100, 1000); // start 0, target 100
        clock.Advance(16);
        Assert.Equal(35, s.Offset); // 1 - 0.65^1 = 0.35 -> 35
        clock.Advance(16);
        Assert.Equal(58, s.Offset); // 1 - 0.65^2 = 0.5775 -> 58
    }

    // Reduced motion (Task 5.3, M-27): §7 policy — "show animations off" disables smooth wheel scrolling,
    // so the offset jumps to the target with no ease and IsAnimating never lingers.
    [Fact]
    public void Offset_JumpsToTarget_WithNoEase_WhenAnimationsAreDisabled()
    {
        using var clock = new SmoothScrollerClock();
        using var scope = new MotionSettingsScope(false);
        var s = new SmoothScroller();

        Assert.True(s.ScrollByPixels(-100, 1000)); // wheel still consumed and target moves
        Assert.Equal(100, s.Offset); // no eased intermediate — straight to target at elapsed 0
        Assert.False(s.IsAnimating); // nothing left to animate
    }
}
