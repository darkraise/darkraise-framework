namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 4.6 (§M #14): moving the cursor off an open menu must drop a stale row highlight — but ONLY a
/// mouse-driven one. Task 4.5c made the highlight index serve both mouse hover and keyboard navigation,
/// so a clear-on-miss that wiped a keyboard selection would be a regression. All HWND-free: popups are
/// constructed (never Shown) and the miss is driven through a test seam mirroring RouteMove's miss branch.
/// </summary>
[Collection("ThemeManager")]
public class MenuHoverClearTests
{
    public MenuHoverClearTests() => ThemeManager.Initialize();

    private static MenuItem Leaf(string text) => new() { Text = text };

    private static MenuItem Parent(string text, params MenuItem[] children)
    {
        var item = new MenuItem { Text = text };
        item.Children.AddRange(children);
        return item;
    }

    private static MenuPopup NewPopup(List<MenuItem> items) => new(items, null);

    [Fact]
    public void MouseSetHighlight_OnMiss_Clears()
    {
        var popup = NewPopup([Leaf("A"), Leaf("B"), Leaf("C")]);
        popup.SetMouseHighlightForTest(1);
        Assert.Equal(1, popup.HighlightedIndexForTest);

        popup.SimulateMouseMissForTest(); // pointer left every popup

        Assert.Equal(-1, popup.HighlightedIndexForTest);
    }

    [Fact]
    public void KeyboardSetHighlight_OnMiss_Persists()
    {
        var popup = NewPopup([Leaf("A"), Leaf("B"), Leaf("C")]);
        popup.HandleNavigationKeyForTest(VirtualKeys.Down); // keyboard highlight -> row 0
        Assert.Equal(0, popup.HighlightedIndexForTest);

        popup.SimulateMouseMissForTest(); // a mouse jiggle off the strip must NOT wipe a keyboard selection

        Assert.Equal(0, popup.HighlightedIndexForTest);
    }

    [Fact]
    public void OpenSubmenuParent_OnMiss_KeepsHighlight_DeepestMouseRowClears()
    {
        var root = NewPopup([Parent("More", Leaf("Sub1"), Leaf("Sub2"))]);
        root.SetMouseHighlightForTest(0); // parent hovered by mouse
        var sub = NewPopup([Leaf("Sub1"), Leaf("Sub2")]);
        root.AttachSubmenuForTest(sub);
        sub.SetMouseHighlightForTest(1); // a row inside the open submenu, mouse-hovered

        root.SimulateMouseMissForTest();

        Assert.Equal(0, root.HighlightedIndexForTest); // parent stays highlighted (its submenu is open)
        Assert.Equal(-1, sub.HighlightedIndexForTest); // only the deepest, submenu-less popup clears
    }
}
