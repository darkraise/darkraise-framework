using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class TabControlBusyTests : IDisposable
{
    private readonly bool? _motion = MotionSettings.AnimationsEnabledForTests;

    public TabControlBusyTests()
    {
        ThemeManager.Initialize();
        Animate(true);
    }

    public void Dispose() => Animate(_motion);

    private static void Animate(bool? enabled)
    {
        MotionSettings.AnimationsEnabledForTests = enabled;
        MotionSettings.Refresh();
    }

    private static void Paint(TabControl tabs) =>
        tabs.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 40));

    [Fact]
    public void TheIconOfATabFollowsWhatItHolds()
    {
        using var tabs = new TabControl();
        var tab = new TabItem("Page") { IsClosable = true };
        tabs.AddTab(tab);
        var painted = new List<float>();

        tab.CustomIcon = (_, _, _, size, _) => painted.Add(size);
        tabs.RefreshTab(tab);
        Paint(tabs);
        Assert.Equal([16f], painted);

        // The arc takes the place of the picture for as long as the tab is busy.
        tab.IsBusy = true;
        tabs.RefreshTab(tab);
        Assert.True(tabs.IsTurningForTest);
        Paint(tabs);
        Assert.Single(painted);
        ((IFrameTickable)tabs).OnFrameTick(250);
        Assert.Equal(90, tab.BusyDegrees, 0.01f);

        tab.IsBusy = false;
        tabs.RefreshTab(tab);
        Assert.False(tabs.IsTurningForTest);
        Paint(tabs);
        Assert.Equal(2, painted.Count);
    }

    [Fact]
    public void AClosedTabNoLongerTurnsAndOneOfAnotherStripChangesNothing()
    {
        using var tabs = new TabControl();
        tabs.AddTab(new TabItem("One"));
        tabs.AddTab(new TabItem("Two") { IsBusy = true });
        Assert.True(tabs.IsTurningForTest);
        tabs.RefreshTab(new TabItem("Other"));
        tabs.RemoveTabAt(1);
        Assert.False(tabs.IsTurningForTest);

        Animate(false);
        tabs.AddTab(new TabItem("Three") { IsBusy = true });
        Assert.False(tabs.IsTurningForTest);
    }
}
