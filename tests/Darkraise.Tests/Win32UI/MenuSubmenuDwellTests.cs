namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A hovered submenu parent unfolds only after the pointer has rested on it, the way every other
/// hover-to-show surface waits: a pointer sweeping down a menu past three parents must not open and
/// close three submenus on the way. Keyboard opening stays immediate. All HWND-free: the dwell is
/// armed as state and elapsed through a seam, so no timer or window is needed.
/// </summary>
[Collection("ThemeManager")]
public class MenuSubmenuDwellTests
{
    public MenuSubmenuDwellTests() => ThemeManager.Initialize();

    private static MenuItem Leaf(string text) => new() { Text = text };

    private static MenuItem Parent(string text, params MenuItem[] children)
    {
        var item = new MenuItem { Text = text };
        item.Children.AddRange(children);
        return item;
    }

    private static MenuPopup NewPopup() => new([Parent("P", Leaf("child")), Leaf("B"), Parent("Q", Leaf("other"))], null);

    [Fact]
    public void HoveringAParent_ArmsTheDwell_WithoutOpening()
    {
        var popup = NewPopup();
        popup.HoverForTest(0);

        Assert.Null(popup.SubPopupForTest);
        Assert.True(popup.IsSubmenuDwellPendingForTest);
    }

    [Fact]
    public void DwellElapsing_OnTheSameParent_Opens()
    {
        var popup = NewPopup();
        popup.HoverForTest(0);
        popup.ElapseSubmenuDwellForTest();

        Assert.NotNull(popup.SubPopupForTest);
        Assert.False(popup.IsSubmenuDwellPendingForTest);
    }

    [Fact]
    public void MovingToAnotherRow_BeforeTheDwell_CancelsIt()
    {
        var popup = NewPopup();
        popup.HoverForTest(0);
        popup.HoverForTest(1);
        Assert.False(popup.IsSubmenuDwellPendingForTest);

        popup.ElapseSubmenuDwellForTest();
        Assert.Null(popup.SubPopupForTest);
    }

    [Fact]
    public void MovingToAnotherParent_RearmsForThatParent()
    {
        var popup = NewPopup();
        popup.HoverForTest(0);
        popup.HoverForTest(2);
        popup.ElapseSubmenuDwellForTest();

        Assert.NotNull(popup.SubPopupForTest);
        Assert.Equal(2, popup.HighlightedIndexForTest);
    }

    [Fact]
    public void LeavingTheMenu_BeforeTheDwell_CancelsIt()
    {
        var popup = NewPopup();
        popup.HoverForTest(0);
        popup.SimulateMouseMissForTest();
        popup.ElapseSubmenuDwellForTest();

        Assert.Null(popup.SubPopupForTest);
        Assert.False(popup.IsSubmenuDwellPendingForTest);
    }

    [Fact]
    public void ALeafRow_ArmsNothing()
    {
        var popup = NewPopup();
        popup.HoverForTest(1);

        Assert.False(popup.IsSubmenuDwellPendingForTest);
    }

    [Fact]
    public void KeyboardRight_OpensWithoutWaiting()
    {
        var popup = NewPopup();
        popup.HandleNavigationKeyForTest(VirtualKeys.Down);
        popup.HandleNavigationKeyForTest(VirtualKeys.Right);

        Assert.NotNull(popup.SubPopupForTest);
        Assert.False(popup.IsSubmenuDwellPendingForTest);
    }
}
