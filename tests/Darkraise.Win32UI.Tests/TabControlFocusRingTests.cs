namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The router bubbles a key the focused control leaves unhandled up through its ancestors, so a
/// TabControl hears keys pressed on its page's controls: a bare Shift before Shift+Tab, or the Ctrl of
/// an application chord. Its header ring must answer to its own focus only, or it lights while focus
/// is on a page control and nothing ever clears it, since the TabControl never held focus to lose.
/// </summary>
[Collection("ThemeManager")]
public class TabControlFocusRingTests
{
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;

    public TabControlFocusRingTests() => ThemeManager.Initialize();

    private static (InputRouter Router, TabControl Tabs, CheckBox Name, CheckBox Path, Button After) Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var name = new CheckBox { Text = "Name" };
        var path = new CheckBox { Text = "Path" };
        var after = new Button { Text = "After" };
        var page = new Panel();
        page.Add(name);
        page.Add(path);
        page.Add(after);
        var tabs = new TabControl { Width = 800, Height = 600 };
        tabs.AddTab(new TabItem("Element", page));
        tabs.AddTab(new TabItem("Window", new Panel()));
        window.Add(tabs);
        // Tab traversal visits retained controls only.
        window.SimulateHandleCreatedForTest();
        return (router, tabs, name, path, after);
    }

    [Fact]
    public void ShiftTab_FromACheckBoxInAPage_LeavesTheHeaderUnringed()
    {
        var (router, tabs, name, path, _) = Wire();
        router.SetFocus(path, focusVisible: true);

        router.HandleKeyDown(VkShift);
        router.HandleTabKey(ctrl: false, shift: true);

        Assert.Same(name, router.FocusedControl);
        Assert.True(name.IsFocusVisible);
        Assert.False(tabs.IsFocusVisible);
    }

    [Fact]
    public void AChordsModifier_PressedOnACheckBoxInAPage_LeavesTheHeaderUnringed()
    {
        var (router, tabs, _, path, after) = Wire();
        router.SetFocus(path, focusVisible: true);

        router.HandleKeyDown(VkControl);

        Assert.Same(path, router.FocusedControl);
        Assert.False(tabs.IsFocusVisible);

        router.HandleTabKey(ctrl: false, shift: false);

        Assert.Same(after, router.FocusedControl);
        Assert.False(tabs.IsFocusVisible);
    }

    [Fact]
    public void AKey_OnTheFocusedTabControl_StillRingsItsHeader()
    {
        var (router, tabs, _, _, _) = Wire();
        router.SetFocus(tabs, focusVisible: false);

        router.HandleKeyDown(VkShift);

        Assert.True(tabs.IsFocusVisible);
    }
}
