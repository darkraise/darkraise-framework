namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Animation;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Focus that left a page with its tab lands on the strip only because the new page has nothing to focus. That is a
/// stand-in for the page, not the user's choice of the strip, so the next page change still takes focus into a page
/// that has a control. The strip the user chose (Tab, a click, its own keys) keeps focus across page changes, as
/// navigation.md's strip keys expect. The chords read Ctrl and Shift through
/// <see cref="InputState.KeyDownOverrideForTest"/>, which is process-wide, hence the collection.
/// </summary>
[Collection("LiveInputState")]
public class TabControlStripFallbackTests
{
    private const int VkTab = 0x09;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkLeft = 0x25;

    public TabControlStripFallbackTests() => ThemeManager.Initialize();

    private sealed record Rig(InputRouter Router, TabControl Tabs, Button Outside, Button Copy, CheckBox MatchCase);

    /// <summary>Mouse (a button), Find (a checkbox), Help (empty), Running (empty); Find active.</summary>
    private static Rig Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var outside = new Button { Text = "Canvas" };

        var copy = new Button { Text = "Copy" };
        var mousePage = new Panel();
        mousePage.Add(copy);

        var matchCase = new CheckBox { Text = "Match case" };
        var findPage = new Panel();
        findPage.Add(matchCase);

        var tabs = new TabControl
        {
            Width = 800,
            Height = 500,
            ContentAnimation = TabContentAnimation.None,
        };
        tabs.AddTab(new TabItem("Mouse", mousePage));
        tabs.AddTab(new TabItem("Find", findPage));
        tabs.AddTab(new TabItem("Help", new Panel()));
        tabs.AddTab(new TabItem("Running", new Panel()));
        tabs.ActiveTabIndex = 1;

        var root = new Panel();
        root.Add(outside);
        root.Add(tabs);
        window.Add(root);
        window.SimulateHandleCreatedForTest();
        return new Rig(router, tabs, outside, copy, matchCase);
    }

    private static void Chord(InputRouter router, bool shift = false)
    {
        InputState.KeyDownOverrideForTest = key => key == VkControl || (shift && key == VkShift);
        try
        {
            Assert.True(router.HandleKeyDown(VkTab));
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }

    /// <summary>Ctrl+Tab from Match case into Help: nothing there to focus, so focus falls back to the strip.</summary>
    private static Rig FallenBackOnHelp()
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.MatchCase, focusVisible: true);
        Chord(rig.Router);
        Assert.Equal(2, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.Tabs, rig.Router.FocusedControl);
        return rig;
    }

    [Fact]
    public void AChord_AfterTheFallback_FocusesThePageItReaches()
    {
        var rig = FallenBackOnHelp();

        Chord(rig.Router, shift: true);

        Assert.Equal(1, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.MatchCase, rig.Router.FocusedControl);
        Assert.True(rig.MatchCase.IsFocusVisible);
    }

    [Fact]
    public void TheFallback_LastsThroughAnotherEmptyPage()
    {
        var rig = FallenBackOnHelp();

        Chord(rig.Router);
        Assert.Equal(3, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.Tabs, rig.Router.FocusedControl);

        Chord(rig.Router);
        Assert.Equal(0, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.Copy, rig.Router.FocusedControl);
    }

    [Fact]
    public void ACodeSwitch_AfterTheFallback_FocusesTheNewPage()
    {
        var rig = FallenBackOnHelp();

        rig.Tabs.ActiveTabIndex = 0;

        Assert.Same(rig.Copy, rig.Router.FocusedControl);
    }

    [Fact]
    public void TheStripsOwnKey_AfterTheFallback_MakesTheStripTheUsersChoice()
    {
        var rig = FallenBackOnHelp();

        Assert.True(rig.Router.HandleKeyDown(VkLeft));
        Assert.Equal(1, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.Tabs, rig.Router.FocusedControl);

        Chord(rig.Router, shift: true);
        Assert.Equal(0, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.Tabs, rig.Router.FocusedControl);
    }

    [Fact]
    public void AClickOnTheStrip_AfterTheFallback_MakesTheStripTheUsersChoice()
    {
        var rig = FallenBackOnHelp();
        rig.Tabs.ForceStripLayoutForTest();

        rig.Tabs.OnMouseDown(MouseButton.Left, 50, 10);
        rig.Tabs.OnMouseUpForTest(MouseButton.Left, 50, 10);
        Assert.Equal(0, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.Tabs, rig.Router.FocusedControl);

        Chord(rig.Router);
        Assert.Equal(1, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.Tabs, rig.Router.FocusedControl);
    }

    [Fact]
    public void TheStripFocusedAgainAfterLeaving_IsTheUsersChoice()
    {
        var rig = FallenBackOnHelp();

        rig.Router.SetFocus(rig.Outside, focusVisible: true);
        rig.Router.SetFocus(rig.Tabs, focusVisible: true);
        Chord(rig.Router, shift: true);

        Assert.Equal(1, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.Tabs, rig.Router.FocusedControl);
    }
}
