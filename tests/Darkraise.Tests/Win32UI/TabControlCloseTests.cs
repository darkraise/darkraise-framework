namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabControlCloseTests
{
    public TabControlCloseTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    [Fact]
    public void RequestCloseTab_FiresTabClosingThenActiveThenClosed()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A") { IsClosable = true });
        tc.AddTab(new TabItem("B") { IsClosable = true });

        var order = new List<string>();
        tc.TabClosing += _ => order.Add("closing");
        tc.ActiveTabChanged += _ => order.Add("active");
        tc.TabClosed += _ => order.Add("closed");

        tc.RequestCloseTab(0);

        Assert.Equal(new[] { "closing", "active", "closed" }, order);
    }

    [Fact]
    public void RequestCloseTab_CancelledByHandler_StaysOpen()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A") { IsClosable = true });
        tc.TabClosing += e => e.Cancel = true;

        var result = tc.RequestCloseTab(0);

        Assert.False(result);
        Assert.Single(tc.Tabs);
    }

    [Fact]
    public void RequestCloseTab_WhenCanRemoveTabsFalse_ReturnsFalse()
    {
        var tc = new TabControl { CanRemoveTabs = false };
        tc.AddTab(new TabItem("A") { IsClosable = true });
        Assert.False(tc.RequestCloseTab(0));
        Assert.Single(tc.Tabs);
    }

    [Fact]
    public void RequestCloseTab_LastTab_SetsActiveTabIndexToMinusOne()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A") { IsClosable = true });
        tc.RequestCloseTab(0);
        Assert.Equal(-1, tc.ActiveTabIndex);
        Assert.Null(tc.ActiveTab);
    }
}
