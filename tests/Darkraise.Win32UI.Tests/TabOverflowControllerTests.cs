namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Tabs.Input;
using Darkraise.Win32UI.Layout;

public class TabOverflowControllerTests
{
    [Fact]
    public void ScrollByWheel_MovesOffset()
    {
        var c = new TabOverflowController();
        c.Configure(overflowAmount: 200, stripWidth: 300);
        c.HandleWheel(delta: -120); // wheel down = scroll right
        Assert.True(c.ScrollOffset > 0);
    }

    [Fact]
    public void ScrollOffset_ClampedToOverflowAmount()
    {
        var c = new TabOverflowController();
        c.Configure(overflowAmount: 50, stripWidth: 300);
        c.HandleWheel(delta: -99999);
        Assert.Equal(50, c.ScrollOffset);
    }

    [Fact]
    public void ScrollOffset_NeverNegative()
    {
        var c = new TabOverflowController();
        c.Configure(overflowAmount: 200, stripWidth: 300);
        c.HandleWheel(delta: +99999);
        Assert.Equal(0, c.ScrollOffset);
    }

    [Fact]
    public void ScrollActiveIntoView_ScrollsRightWhenTabOffscreenRight()
    {
        var c = new TabOverflowController();
        c.Configure(overflowAmount: 400, stripWidth: 200);
        // Active tab rect is at X=250..350, strip visible 0..200
        c.ScrollIntoView(new Rectangle(250, 0, 100, 40), stripLeft: 0, stripWidth: 200);
        Assert.True(c.ScrollOffset >= 150);
    }

    [Fact]
    public void GetHiddenTabIndices_ReturnsTabsBeyondVisibleRange()
    {
        var c = new TabOverflowController();
        c.Configure(overflowAmount: 200, stripWidth: 300);

        var bounds = new[]
        {
            new Rectangle(0, 0, 100, 40),
            new Rectangle(100, 0, 100, 40),
            new Rectangle(200, 0, 100, 40),
            new Rectangle(300, 0, 100, 40),
            new Rectangle(400, 0, 100, 40),
        };

        var hidden = TabOverflowController.GetHiddenTabIndices(bounds, stripLeft: 0, stripWidth: 300);

        Assert.Contains(3, hidden);
        Assert.Contains(4, hidden);
        Assert.DoesNotContain(0, hidden);
    }

    [Fact]
    public void GetHiddenTabIndices_VerticalStrip_DetectsTabsBelowTheVisibleRange()
    {
        var c = new TabOverflowController();
        // Left strip: tabs stack along Y; the visible window is Y in [0, 100).
        var bounds = new[]
        {
            new Rectangle(0, 0, 120, 40),
            new Rectangle(0, 40, 120, 40),
            new Rectangle(0, 100, 120, 40), // starts at the bottom edge -> scrolled out
        };

        var hidden = TabOverflowController.GetHiddenTabIndices(bounds, stripAlongStart: 0, stripAlongSize: 100, isVertical: true);

        Assert.Contains(2, hidden);
        Assert.DoesNotContain(0, hidden);
        Assert.DoesNotContain(1, hidden);
    }

    [Fact]
    public void ScrollIntoView_TabOffLeftEdge_ScrollsBack()
    {
        var c = new TabOverflowController();
        c.Configure(overflowAmount: 200, stripWidth: 300);
        c.HandleWheel(delta: -1); // scroll forward one step (60)
        Assert.Equal(60, c.ScrollOffset);

        // A tab whose raw start is 10 (left of the visible window at 60); layout pos = raw - offset = -50.
        c.ScrollIntoView(tabAlongPos: -50, tabAlongSize: 80, stripAlongStart: 0, stripAlongSize: 300);

        Assert.Equal(10, c.ScrollOffset); // scrolled back so the tab start is visible, never negative
    }
}
