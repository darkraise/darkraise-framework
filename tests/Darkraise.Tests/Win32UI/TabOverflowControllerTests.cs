namespace Darkraise.Tests.Win32UI;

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
}
