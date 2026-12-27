namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Input;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabKeyboardControllerTests
{
    private const int VK_LEFT = 0x25;
    private const int VK_UP = 0x26;
    private const int VK_RIGHT = 0x27;
    private const int VK_DOWN = 0x28;
    private const int VK_RETURN = 0x0D;

    public TabKeyboardControllerTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    private static TabControl BuildControl(
        int tabCount,
        TabActivationMode mode = TabActivationMode.Automatic,
        TabPosition pos = TabPosition.Top
    )
    {
        var tc = new TabControl { ActivationMode = mode, Position = pos };
        for (int i = 0; i < tabCount; i++)
            tc.AddTab(new TabItem($"T{i}"));
        return tc;
    }

    [Fact]
    public void Automatic_RightArrow_AdvancesActiveTab()
    {
        var tc = BuildControl(3);
        var kc = new TabKeyboardController(tc);
        Assert.True(kc.HandleKeyDown(VK_RIGHT, ctrl: false, shift: false));
        Assert.Equal(1, tc.ActiveTabIndex);
    }

    [Fact]
    public void Automatic_LeftArrow_AtFirstTab_StaysPut()
    {
        var tc = BuildControl(3);
        var kc = new TabKeyboardController(tc);
        Assert.True(kc.HandleKeyDown(VK_LEFT, ctrl: false, shift: false));
        Assert.Equal(0, tc.ActiveTabIndex);
    }

    [Fact]
    public void Automatic_LeftPosition_UsesUpDownArrows()
    {
        var tc = BuildControl(3, pos: TabPosition.Left);
        var kc = new TabKeyboardController(tc);
        Assert.True(kc.HandleKeyDown(VK_DOWN, ctrl: false, shift: false));
        Assert.Equal(1, tc.ActiveTabIndex);
    }

    [Fact]
    public void Manual_RightArrow_MovesFocusNotActive()
    {
        var tc = BuildControl(3, mode: TabActivationMode.Manual);
        var kc = new TabKeyboardController(tc);
        Assert.True(kc.HandleKeyDown(VK_RIGHT, ctrl: false, shift: false));
        Assert.Equal(0, tc.ActiveTabIndex);
        Assert.Equal(1, kc.FocusIndex);
    }

    [Fact]
    public void Manual_EnterCommitsFocus()
    {
        var tc = BuildControl(3, mode: TabActivationMode.Manual);
        var kc = new TabKeyboardController(tc);
        kc.HandleKeyDown(VK_RIGHT, false, false);
        Assert.True(kc.HandleKeyDown(VK_RETURN, false, false));
        Assert.Equal(1, tc.ActiveTabIndex);
    }

    [Fact]
    public void DisabledTab_SkippedByArrowKeys()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        tc.AddTab(new TabItem("B") { IsEnabled = false });
        tc.AddTab(new TabItem("C"));
        var kc = new TabKeyboardController(tc);
        kc.HandleKeyDown(VK_RIGHT, false, false);
        Assert.Equal(2, tc.ActiveTabIndex);
    }

    private const int VK_TAB = 0x09;
    private const int VK_W = 0x57;
    private const int VK_HOME = 0x24;
    private const int VK_END = 0x23;
    private const int VK_1 = 0x31;
    private const int VK_3 = 0x33;

    [Fact]
    public void CtrlTab_CyclesForwardWithWrap()
    {
        var tc = BuildControl(3);
        var kc = new TabKeyboardController(tc);
        tc.ActiveTabIndex = 2;
        kc.SyncFocusToActive();
        Assert.True(kc.HandleKeyDown(VK_TAB, ctrl: true, shift: false));
        Assert.Equal(0, tc.ActiveTabIndex);
    }

    [Fact]
    public void CtrlShiftTab_CyclesBackwardWithWrap()
    {
        var tc = BuildControl(3);
        var kc = new TabKeyboardController(tc);
        Assert.True(kc.HandleKeyDown(VK_TAB, ctrl: true, shift: true));
        Assert.Equal(2, tc.ActiveTabIndex);
    }

    [Fact]
    public void CtrlW_ClosesActiveTab_WhenClosable()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        tc.AddTab(new TabItem("B"));
        tc.AddTab(new TabItem("X") { IsClosable = true });
        tc.ActiveTabIndex = 2;
        var kc = new TabKeyboardController(tc);
        Assert.True(kc.HandleKeyDown(VK_W, ctrl: true, shift: false));
        Assert.Equal(2, tc.Tabs.Count);
    }

    [Fact]
    public void Home_JumpsToFirstEnabled()
    {
        var tc = BuildControl(4);
        tc.ActiveTabIndex = 3;
        var kc = new TabKeyboardController(tc);
        Assert.True(kc.HandleKeyDown(VK_HOME, false, false));
        Assert.Equal(0, tc.ActiveTabIndex);
    }

    [Fact]
    public void End_JumpsToLastEnabled()
    {
        var tc = BuildControl(4);
        var kc = new TabKeyboardController(tc);
        Assert.True(kc.HandleKeyDown(VK_END, false, false));
        Assert.Equal(3, tc.ActiveTabIndex);
    }

    [Fact]
    public void Ctrl1_JumpsToFirstTab()
    {
        var tc = BuildControl(5);
        tc.ActiveTabIndex = 3;
        var kc = new TabKeyboardController(tc);
        Assert.True(kc.HandleKeyDown(VK_1, ctrl: true, shift: false));
        Assert.Equal(0, tc.ActiveTabIndex);
    }

    [Fact]
    public void Ctrl3_JumpsToThirdTab()
    {
        var tc = BuildControl(5);
        var kc = new TabKeyboardController(tc);
        Assert.True(kc.HandleKeyDown(VK_3, ctrl: true, shift: false));
        Assert.Equal(2, tc.ActiveTabIndex);
    }

    [Fact]
    public void ExternalActiveTabChange_ResyncsInternalKeyboardFocus()
    {
        var tc = BuildControl(3);
        // Initial state: ActiveTabIndex = 0, internal focus = 0.
        Assert.Equal(0, tc.GetInternalFocusIndex());

        tc.ActiveTabIndex = 2;

        Assert.Equal(2, tc.ActiveTabIndex);
        Assert.Equal(2, tc.GetInternalFocusIndex());
    }

    [Fact]
    public void ExtendedShortcuts_Disabled_WhenToggleOff()
    {
        var tc = BuildControl(3);
        tc.EnableKeyboardShortcuts = false;
        var kc = new TabKeyboardController(tc);
        Assert.False(kc.HandleKeyDown(VK_TAB, ctrl: true, shift: false));
        Assert.Equal(0, tc.ActiveTabIndex);

        // Arrow keys still work
        Assert.True(kc.HandleKeyDown(VK_RIGHT, false, false));
        Assert.Equal(1, tc.ActiveTabIndex);
    }

    [Fact]
    public void Home_and_End_work_like_the_arrows_when_the_extended_shortcuts_are_off()
    {
        var tc = BuildControl(3);
        tc.EnableKeyboardShortcuts = false;
        var kc = new TabKeyboardController(tc);

        Assert.True(kc.HandleKeyDown(VK_END, false, false));
        Assert.Equal(2, tc.ActiveTabIndex);
        Assert.True(kc.HandleKeyDown(VK_HOME, false, false));
        Assert.Equal(0, tc.ActiveTabIndex);
    }
}
