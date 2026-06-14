namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Scrolling;

public class SmoothScrollerTests
{
    private static int SettleOffset(SmoothScroller s, int maxScroll)
    {
        for (int i = 0; i < 500 && s.Tick(16, maxScroll); i++) { }
        return s.Offset;
    }

    [Fact]
    public void ScrollByPixels_EasesTowardTarget_OverMultipleFrames()
    {
        var s = new SmoothScroller();
        Assert.True(s.ScrollByPixels(-100, 1000)); // negative = scroll down (subtracted)
        Assert.True(s.IsAnimating);
        s.Tick(16, 1000);
        int afterOne = s.Offset;
        Assert.InRange(afterOne, 1, 99); // moved part-way, not the whole 100
        Assert.Equal(100, SettleOffset(s, 1000));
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
        var s = new SmoothScroller();
        s.ScrollByPixels(-10000, 200);
        Assert.Equal(200, SettleOffset(s, 200));
    }

    [Fact]
    public void Reversal_SnapsAwayStaleMomentum()
    {
        var s = new SmoothScroller();
        s.ScrollByPixels(-500, 1000); // heading down
        s.Tick(16, 1000);
        int mid = s.Offset;
        s.ScrollByPixels(100, 1000); // reverse: scroll up
        int settled = SettleOffset(s, 1000);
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
}
