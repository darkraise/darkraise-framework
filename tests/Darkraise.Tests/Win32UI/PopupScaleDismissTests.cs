namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A UI-scale change closes every short-lived popup: it captured its scale at open and cannot follow
/// the new one. The close runs the popup's own dismissal first, so hosts clear their state and focus
/// goes back where it was, and then forces the window down without waiting for the leave animation.
/// </summary>
[Collection("ThemeManager")]
public class PopupScaleDismissTests
{
    public PopupScaleDismissTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    [Fact]
    public void Popover_DismissForScaleChange_ClosesAndRestoresFocus()
    {
        var trigger = new Button { Text = "open" };
        var popover = new Popover { Target = trigger, HwndFreeOpenForTest = true };
        popover.MarkOpenForTest();
        popover.FocusChildForTest(new TextBox());

        ((IScaleVolatilePopup)popover).DismissForScaleChange();

        Assert.False(popover.IsOpen);
        Assert.Null(popover.FocusedChildForTest);
    }

    [Fact]
    public void Popover_DismissForScaleChange_IsSafeTwice()
    {
        var popover = new Popover { HwndFreeOpenForTest = true };
        popover.MarkOpenForTest();

        ((IScaleVolatilePopup)popover).DismissForScaleChange();
        ((IScaleVolatilePopup)popover).DismissForScaleChange(); // must not throw

        Assert.False(popover.IsOpen);
    }

    [Fact]
    public void Tooltip_DismissForScaleChange_ClearsItsCloseGrace()
    {
        var tooltip = new Tooltip { HwndFreeOpenForTest = true };
        tooltip.MarkOpenForTest();
        tooltip.StartCloseGraceForTest();
        Assert.True(tooltip.IsCloseGracePendingForTest);

        ((IScaleVolatilePopup)tooltip).DismissForScaleChange();

        Assert.False(tooltip.IsCloseGracePendingForTest);
    }

    [Fact]
    public void MenuPopup_DismissForScaleChange_TellsItsHost()
    {
        int dismissals = 0;
        var popup = new MenuPopup([new MenuItem { Text = "one" }], () => dismissals++);

        ((IScaleVolatilePopup)popup).DismissForScaleChange();

        Assert.Equal(1, dismissals);
        Assert.False(popup.IsSubmenuDwellPendingForTest);
    }

    [Fact]
    public void MenuPopup_DismissForScaleChange_DismissesTheChainOnce()
    {
        int dismissals = 0;
        var root = new MenuPopup([new MenuItem { Text = "one" }], () => dismissals++);
        var sub = new MenuPopup([new MenuItem { Text = "two" }], () => dismissals++);
        root.AttachSubmenuForTest(sub);

        // The walk visits the submenu first, then the root.
        ((IScaleVolatilePopup)sub).DismissForScaleChange();
        ((IScaleVolatilePopup)root).DismissForScaleChange();

        Assert.Equal(1, dismissals); // the chain's host callback runs once, latched on the root
    }
}
