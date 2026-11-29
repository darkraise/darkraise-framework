namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A key a page control leaves unhandled bubbles up to the TabControl. The header's own keys (arrows, Home/End, and
/// Enter/Space in manual activation) belong to the focused strip, so pressed on a page control they must not switch
/// tabs or swallow the key; the page-wide chords (Ctrl+Tab, Ctrl+1..9) still work from anywhere in the page. The
/// chords read Ctrl through <see cref="InputState.KeyDownOverrideForTest"/>, which is process-wide, hence the collection.
/// </summary>
[Collection("LiveInputState")]
public class TabControlPageKeysTests
{
    private const int VkTab = 0x09;
    private const int VkReturn = 0x0D;
    private const int VkSpace = 0x20;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;
    private const int VkControl = 0x11;
    private const int VkOne = 0x31;

    public TabControlPageKeysTests() => ThemeManager.Initialize();

    private static (InputRouter Router, TabControl Tabs, CheckBox Check, Button Button) Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var check = new CheckBox { Text = "Name" };
        var button = new Button { Text = "Test" };
        var page = new Panel();
        page.Add(check);
        page.Add(button);
        var tabs = new TabControl { Width = 800, Height = 600 };
        tabs.AddTab(new TabItem("Window", new Panel()));
        tabs.AddTab(new TabItem("Element", page));
        tabs.AddTab(new TabItem("Image", new Panel()));
        tabs.ActiveTabIndex = 1;
        window.Add(tabs);
        window.SimulateHandleCreatedForTest();
        return (router, tabs, check, button);
    }

    private static bool Press(InputRouter router, int keyCode, bool ctrl = false)
    {
        InputState.KeyDownOverrideForTest = key => ctrl && key == VkControl;
        try
        {
            return router.HandleKeyDown(keyCode);
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }

    [Theory]
    [InlineData(VkLeft, false)]
    [InlineData(VkRight, false)]
    [InlineData(VkHome, false)]
    [InlineData(VkEnd, false)]
    [InlineData(VkLeft, true)]
    [InlineData(VkRight, true)]
    [InlineData(VkHome, true)]
    [InlineData(VkEnd, true)]
    public void AHeaderKey_OnAControlInAPage_KeepsTheTab(int keyCode, bool onButton)
    {
        var (router, tabs, check, button) = Wire();
        Control focused = onButton ? button : check;
        router.SetFocus(focused, focusVisible: true);

        Assert.False(Press(router, keyCode));

        Assert.Equal(1, tabs.ActiveTabIndex);
        Assert.Same(focused, router.FocusedControl);
    }

    [Fact]
    public void Enter_OnACheckBoxInAManualPage_IsLeftForTheForm()
    {
        var (router, tabs, check, _) = Wire();
        tabs.ActivationMode = TabActivationMode.Manual;
        router.SetFocus(check, focusVisible: true);

        Assert.False(Press(router, VkReturn));
        Assert.Equal(1, tabs.ActiveTabIndex);
    }

    [Theory]
    [InlineData(VkTab, 2)]
    [InlineData(VkOne, 0)]
    public void APageWideChord_OnAControlInAPage_StillSwitchesTabs(int keyCode, int expected)
    {
        var (router, tabs, check, _) = Wire();
        router.SetFocus(check, focusVisible: true);

        Assert.True(Press(router, keyCode, ctrl: true));

        Assert.Equal(expected, tabs.ActiveTabIndex);
    }

    [Theory]
    [InlineData(VkRight, 2)]
    [InlineData(VkLeft, 0)]
    [InlineData(VkHome, 0)]
    [InlineData(VkEnd, 2)]
    public void AHeaderKey_OnTheFocusedTabControl_StillSwitchesTabs(int keyCode, int expected)
    {
        var (router, tabs, _, _) = Wire();
        router.SetFocus(tabs, focusVisible: true);

        Assert.True(Press(router, keyCode));

        Assert.Equal(expected, tabs.ActiveTabIndex);
    }

    [Fact]
    public void EnterAndSpace_OnTheFocusedManualTabControl_StillCommitTheFocusedTab()
    {
        var (router, tabs, _, _) = Wire();
        tabs.ActivationMode = TabActivationMode.Manual;
        router.SetFocus(tabs, focusVisible: true);

        Press(router, VkRight);
        Assert.Equal(1, tabs.ActiveTabIndex);
        Assert.True(Press(router, VkReturn));
        Assert.Equal(2, tabs.ActiveTabIndex);

        Press(router, VkLeft);
        Assert.True(Press(router, VkSpace));
        Assert.Equal(1, tabs.ActiveTabIndex);
    }
}
