namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A control that leaves the tree must take the window's focus with it. Otherwise the router keeps
/// routing keys to it: a button rebuilt from inside its own click handler stays focused, disposed, and
/// the next Enter lands on it instead of anywhere the user can see.
/// </summary>
[Collection("ThemeManager")]
public class FocusLeavesRemovedControlTests
{
    private const int VkReturn = 0x0D;

    public FocusLeavesRemovedControlTests() => ThemeManager.Initialize();

    private static (Window Window, InputRouter Router, Panel Group, Button Inner, Button Outside) Arrange()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var group = new Panel();
        var inner = new Button { Text = "Inner" };
        var outside = new Button { Text = "Outside" };
        group.Add(inner);
        window.Add(group);
        window.Add(outside);
        return (window, router, group, inner, outside);
    }

    [Fact]
    public void Remove_ClearsFocusHeldInsideTheRemovedSubtree()
    {
        var (window, router, group, inner, _) = Arrange();
        router.SetFocus(inner);

        window.Remove(group);

        Assert.Null(router.FocusedControl);
        Assert.False(inner.IsFocused);
    }

    [Fact]
    public void Remove_OfTheFocusedControlItself_ClearsFocus()
    {
        var (_, router, group, inner, _) = Arrange();
        router.SetFocus(inner);

        group.Remove(inner);

        Assert.Null(router.FocusedControl);
    }

    [Fact]
    public void Detach_ClearsFocusHeldInsideTheDetachedSubtree()
    {
        var (window, router, group, inner, _) = Arrange();
        router.SetFocus(inner);

        window.Detach(group);

        Assert.Null(router.FocusedControl);
        Assert.False(inner.IsFocused);
    }

    [Fact]
    public void Remove_LeavesFocusOutsideTheRemovedSubtreeAlone()
    {
        var (window, router, group, _, outside) = Arrange();
        router.SetFocus(outside);

        window.Remove(group);

        Assert.Same(outside, router.FocusedControl);
        Assert.True(outside.IsFocused);
    }

    [Fact]
    public void Enter_AfterRemovingTheFocusedButton_DoesNotClickIt()
    {
        var (_, router, group, inner, _) = Arrange();
        int clicks = 0;
        inner.Click += () => clicks++;
        router.SetFocus(inner);

        group.Remove(inner);
        router.HandleKeyDown(VkReturn);

        Assert.Equal(0, clicks);
    }
}
