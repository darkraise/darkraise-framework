namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Tabs.Animation;

public class TabContentTransitionTests
{
    [Fact]
    public void None_CompletesImmediately()
    {
        var t = new TabContentTransition();
        t.Begin(TabContentAnimation.None, TimeSpan.FromMilliseconds(150));
        Assert.True(t.IsComplete);
    }

    [Fact]
    public void Fade_HasProgressFromZeroToOne()
    {
        var t = new TabContentTransition();
        t.Begin(TabContentAnimation.Fade, TimeSpan.FromMilliseconds(100));

        t.Tick(TimeSpan.FromMilliseconds(0));
        Assert.Equal(0f, t.Progress);

        t.Tick(TimeSpan.FromMilliseconds(50));
        Assert.InRange(t.Progress, 0.4f, 0.6f);

        t.Tick(TimeSpan.FromMilliseconds(150));
        Assert.Equal(1f, t.Progress);
        Assert.True(t.IsComplete);
    }

    [Fact]
    public void Interruption_CancelsPrevious_StartsNew()
    {
        var t = new TabContentTransition();
        t.Begin(TabContentAnimation.Fade, TimeSpan.FromMilliseconds(200));
        t.Tick(TimeSpan.FromMilliseconds(100));
        Assert.InRange(t.Progress, 0.4f, 0.6f);

        t.Begin(TabContentAnimation.Fade, TimeSpan.FromMilliseconds(100));
        Assert.Equal(0f, t.Progress);
        Assert.False(t.IsComplete);
    }
}
