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

    [Fact]
    public void MiddleClickOnClosableTab_Closes()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A") { IsClosable = true });
        tc.AddTab(new TabItem("B") { IsClosable = true });
        tc.SimulateLayoutForTests(new Rectangle(0, 0, 400, 40), new Rectangle(0, 0, 200, 40), new Rectangle(200, 0, 200, 40));

        tc.SimulateMouseDownForTests(MouseButton.Middle, 100, 20);

        Assert.Single(tc.Tabs);
        Assert.Equal("B", tc.Tabs[0].Header);
    }

    [Fact]
    public void MiddleClickOnNonClosableTab_DoesNothing()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A")); // not closable
        tc.AddTab(new TabItem("B"));
        tc.SimulateLayoutForTests(new Rectangle(0, 0, 400, 40), new Rectangle(0, 0, 200, 40), new Rectangle(200, 0, 200, 40));

        tc.SimulateMouseDownForTests(MouseButton.Middle, 100, 20);

        Assert.Equal(2, tc.Tabs.Count);
    }

    [Fact]
    public void MiddleClick_WhenCloseOnMiddleClickFalse_DoesNothing()
    {
        var tc = new TabControl { CloseOnMiddleClick = false };
        tc.AddTab(new TabItem("A") { IsClosable = true });
        tc.AddTab(new TabItem("B") { IsClosable = true });
        tc.SimulateLayoutForTests(new Rectangle(0, 0, 400, 40), new Rectangle(0, 0, 200, 40), new Rectangle(200, 0, 200, 40));

        tc.SimulateMouseDownForTests(MouseButton.Middle, 100, 20);

        Assert.Equal(2, tc.Tabs.Count);
    }

    [Fact]
    public void CtrlW_OnClosableActiveTab_Closes()
    {
        const int VK_W = 0x57;
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        tc.AddTab(new TabItem("B") { IsClosable = true });
        tc.ActiveTabIndex = 1;

        tc.SimulateKeyDownForTests(VK_W, ctrl: true, shift: false);

        Assert.Single(tc.Tabs);
        Assert.Equal("A", tc.Tabs[0].Header);
    }

    [Fact]
    public void CtrlW_OnNonClosableActiveTab_DoesNothing()
    {
        const int VK_W = 0x57;
        var tc = new TabControl();
        tc.AddTab(new TabItem("A")); // not closable, active by default
        tc.AddTab(new TabItem("B") { IsClosable = true });

        tc.SimulateKeyDownForTests(VK_W, ctrl: true, shift: false);

        Assert.Equal(2, tc.Tabs.Count);
    }

    [Fact]
    public void ClosingMiddleActiveTab_SelectsLeftNeighbor()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A") { IsClosable = true });
        tc.AddTab(new TabItem("B") { IsClosable = true });
        tc.AddTab(new TabItem("C") { IsClosable = true });
        tc.ActiveTabIndex = 1; // B is active

        tc.RequestCloseTab(1);

        Assert.Equal(2, tc.Tabs.Count);
        // After closing the middle tab, activate the tab that was immediately to the left
        Assert.Equal(0, tc.ActiveTabIndex);
        Assert.Equal("A", tc.ActiveTab?.Header);
    }

    [Fact]
    public void MouseMoveAfterClose_BeforeRepaint_DoesNotThrow()
    {
        var tabs = new TabControl();
        tabs.AddTab(new TabItem { Header = "One", IsClosable = true });
        tabs.AddTab(new TabItem { Header = "Two", IsClosable = true });
        tabs.AddTab(new TabItem { Header = "Three", IsClosable = true });

        // Seed the layout cache the way a paint would, so hit-testing has N bounds to walk.
        tabs.ForceStripLayoutForTest();
        var lastBounds = tabs.TabBoundsForTest[^1];
        int x = lastBounds.X + lastBounds.Width / 2;
        int y = lastBounds.Y + lastBounds.Height / 2;

        // Close the LAST tab, then move the mouse over where it used to be, with no repaint between.
        Assert.True(tabs.RequestCloseTab(2));

        var ex = Record.Exception(() => tabs.OnMouseMoveForTest(x, y));
        Assert.Null(ex);
    }

    [Fact]
    public void MouseUpAfterClose_BeforeRepaint_DoesNotThrow()
    {
        var tabs = new TabControl();
        tabs.AddTab(new TabItem { Header = "One", IsClosable = true });
        tabs.AddTab(new TabItem { Header = "Two", IsClosable = true });

        tabs.ForceStripLayoutForTest();
        var lastBounds = tabs.TabBoundsForTest[^1];
        int x = lastBounds.X + lastBounds.Width / 2;
        int y = lastBounds.Y + lastBounds.Height / 2;

        Assert.True(tabs.RequestCloseTab(1));

        var ex = Record.Exception(() => tabs.OnMouseUpForTest(MouseButton.Left, x, y));
        Assert.Null(ex);
    }
}
