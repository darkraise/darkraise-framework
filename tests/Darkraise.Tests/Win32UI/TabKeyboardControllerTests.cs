namespace Darkraise.Tests.Win32UI;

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

    private static TabControl BuildControl(int tabCount, TabActivationMode mode = TabActivationMode.Automatic, TabPosition pos = TabPosition.Top)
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
}
