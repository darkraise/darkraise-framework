namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Animation;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Any change of the active tab (set in code, or the active tab removed) takes the old page away, and detaching it
/// released focus to nothing. When focus was inside that page it follows into the new page's first focusable control,
/// or onto the strip when that page has none (§10: focus is never lost). Focus elsewhere, and focus a page-change handler
/// already moved, is left alone. The ring follows the modality of the input that caused the move, or the outgoing ring.
/// </summary>
[Collection("LiveInputState")]
public class TabControlSelectionFocusTests
{
    public TabControlSelectionFocusTests() => ThemeManager.Initialize();

    private sealed record Rig(InputRouter Router, TabControl Tabs, Button Outside, Button First, CheckBox Second, TextBox Third);

    private static Rig Wire(TabContentAnimation animation = TabContentAnimation.None, bool emptyThirdPage = false)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var outside = new Button { Text = "Canvas" };

        var first = new Button { Text = "Copy" };
        var firstPage = new Panel();
        firstPage.Add(first);

        var second = new CheckBox { Text = "Match case" };
        var secondPage = new Panel();
        secondPage.Add(second);

        var third = new TextBox();
        var thirdPage = new Panel();
        if (!emptyThirdPage)
            thirdPage.Add(third);

        var tabs = new TabControl
        {
            Width = 800,
            Height = 500,
            ContentAnimation = animation,
        };
        tabs.AddTab(new TabItem("Mouse", firstPage));
        tabs.AddTab(new TabItem("Find", secondPage));
        tabs.AddTab(new TabItem("Variables", thirdPage));
        tabs.ActiveTabIndex = 1;

        var root = new Panel();
        root.Add(outside);
        root.Add(tabs);
        window.Add(root);
        window.SimulateHandleCreatedForTest();
        return new Rig(router, tabs, outside, first, second, third);
    }

    [Theory]
    [InlineData(TabContentAnimation.None)]
    [InlineData(TabContentAnimation.Fade)]
    public void ACodeSwitch_WithFocusInThePage_FocusesTheNewPage(TabContentAnimation animation)
    {
        var rig = Wire(animation);
        rig.Router.SetFocus(rig.Second, focusVisible: true);

        rig.Tabs.ActiveTabIndex = 2;

        Assert.Same(rig.Third, rig.Router.FocusedControl);
        Assert.True(rig.Third.IsFocusVisible);
    }

    [Fact]
    public void ACodeSwitch_IntoAPageWithNothingToFocus_FocusesTheStrip()
    {
        var rig = Wire(emptyThirdPage: true);
        rig.Router.SetFocus(rig.Second, focusVisible: true);

        rig.Tabs.ActiveTabIndex = 2;

        Assert.Same(rig.Tabs, rig.Router.FocusedControl);
        Assert.True(rig.Tabs.IsFocusVisible);
    }

    [Fact]
    public void ACodeSwitch_WithFocusOutsideTheTabs_LeavesFocusAlone()
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.Outside);

        rig.Tabs.ActiveTabIndex = 0;

        Assert.Same(rig.Outside, rig.Router.FocusedControl);
    }

    [Fact]
    public void ACodeSwitch_WithFocusOnTheStrip_KeepsItThere()
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.Tabs, focusVisible: true);

        rig.Tabs.ActiveTabIndex = 2;

        Assert.Same(rig.Tabs, rig.Router.FocusedControl);
    }

    [Fact]
    public void FocusAHandlerMoved_IsLeftAlone()
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.Second, focusVisible: true);
        rig.Tabs.ActiveTabChanged += _ => rig.Router.SetFocus(rig.Outside, focusVisible: true);

        rig.Tabs.ActiveTabIndex = 0;

        Assert.Same(rig.Outside, rig.Router.FocusedControl);
    }

    [Fact]
    public void RemovingTheActiveTab_WithFocusInItsPage_FocusesTheNeighbourPage()
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.Second, focusVisible: true);

        Assert.True(rig.Tabs.RemoveTabAt(1));

        Assert.Equal("Mouse", rig.Tabs.ActiveTab!.Header);
        Assert.Same(rig.First, rig.Router.FocusedControl);
    }

    [Fact]
    public void TheMovedFocus_KeepsTheOutgoingFocusWithoutARing()
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.Second);

        rig.Tabs.ActiveTabIndex = 0;

        Assert.Same(rig.First, rig.Router.FocusedControl);
        Assert.False(rig.First.IsFocusVisible);
    }
}
