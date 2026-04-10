namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Layout;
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

    [Fact]
    public void CloseButtonClick_RoutesThroughRequestCloseTab()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A") { IsClosable = true });
        tc.AddTab(new TabItem("B") { IsClosable = true });

        var strip = new Rectangle(0, 0, 400, 40);
        var tabA = new Rectangle(0, 0, 200, 40);
        var tabB = new Rectangle(200, 0, 200, 40);
        tc.SimulateLayoutForTests(strip, tabA, tabB);

        const int padLeft = 16; // Elevated renderer horizontal padding
        var parts = TabGlyphLayout.Compute(tabB, tc.Tabs[1], padLeft, measuredBadgeTextWidth: 0);
        int cx = parts.CloseRect.X + parts.CloseRect.Width / 2;
        int cy = parts.CloseRect.Y + parts.CloseRect.Height / 2;

        tc.SimulateMouseDownForTests(MouseButton.Left, cx, cy);
        tc.SimulateMouseUpForTests(MouseButton.Left, cx, cy);

        Assert.Single(tc.Tabs);
        Assert.Equal("A", tc.Tabs[0].Header);
    }

    [Fact]
    public void RemovingTabBeforeActive_DoesNotFireActiveTabChanged()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        tc.AddTab(new TabItem("B"));
        tc.AddTab(new TabItem("C"));
        tc.ActiveTabIndex = 2;

        int fires = 0;
        tc.ActiveTabChanged += _ => fires++;

        tc.RemoveTabAt(0); // remove A

        Assert.Equal(0, fires);
        // The active item is still "C" but at index 1 now
        Assert.Equal(1, tc.ActiveTabIndex);
        Assert.Equal("C", tc.ActiveTab?.Header);
    }

    [Fact]
    public void CloseButtonPress_ReleasedOutside_DoesNotClose()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A") { IsClosable = true });
        tc.AddTab(new TabItem("B") { IsClosable = true });

        var strip = new Rectangle(0, 0, 400, 40);
        var tabA = new Rectangle(0, 0, 200, 40);
        var tabB = new Rectangle(200, 0, 200, 40);
        tc.SimulateLayoutForTests(strip, tabA, tabB);

        const int padLeft = 16;
        var parts = TabGlyphLayout.Compute(tabB, tc.Tabs[1], padLeft, measuredBadgeTextWidth: 0);
        int cx = parts.CloseRect.X + parts.CloseRect.Width / 2;
        int cy = parts.CloseRect.Y + parts.CloseRect.Height / 2;

        tc.SimulateMouseDownForTests(MouseButton.Left, cx, cy);
        // Release outside the close rect — over the tab body, not on the close button.
        tc.SimulateMouseUpForTests(MouseButton.Left, tabB.X + 10, tabB.Y + 10);

        Assert.Equal(2, tc.Tabs.Count);
    }
}
