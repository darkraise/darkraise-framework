namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary><see cref="MenuItem.Tooltip"/>: the pointer resting on a row starts one shared tooltip's dwell.</summary>
[Collection("ThemeManager")]
public class MenuItemTooltipTests
{
    public MenuItemTooltipTests()
    {
        ThemeManager.Initialize();
        Tooltip.ResetWarmChainForTest();
    }

    private static MenuPopup Popup() =>
        new(
            [
                new MenuItem { Text = "wip", Tooltip = "On main: wip" },
                new MenuItem { Text = "plain" },
                new MenuItem
                {
                    Text = "off",
                    Tooltip = "disabled",
                    IsEnabled = false,
                },
            ],
            null
        )
        {
            Trigger = new Button(),
        };

    private static bool IsDwelling(MenuPopup popup) =>
        popup.ItemTooltipForTest is { Target: not null, IsHoverPendingForTest: true };

    [Fact]
    public void Resting_on_a_row_with_a_tooltip_starts_its_dwell_and_leaving_it_ends_it()
    {
        var popup = Popup();

        popup.HoverForTest(0);
        Assert.True(IsDwelling(popup));
        Assert.Equal("On main: wip", popup.ItemTooltipForTest!.Text);

        popup.HoverForTest(1);
        Assert.False(IsDwelling(popup));

        popup.HoverForTest(2);
        Assert.False(IsDwelling(popup));
    }

    [Fact]
    public void A_row_reached_by_key_shows_no_tooltip()
    {
        var popup = Popup();

        ((IKeyboardNavigableOverlay)popup).HandleNavigationKey(VirtualKeys.Down);

        Assert.Equal(0, popup.HighlightedIndexForTest);
        Assert.False(IsDwelling(popup));
    }

    [Fact]
    public void An_open_tip_hands_the_keys_to_the_menu_and_goes()
    {
        var popup = Popup();
        popup.HoverForTest(0);
        var tip = popup.ItemTooltipForTest!;
        tip.MarkOpenForTest();

        Assert.True(((IKeyboardNavigableOverlay)tip).IsMenuKeyboardTarget);
        Assert.True(((IKeyboardNavigableOverlay)tip).HandleNavigationKey(VirtualKeys.Down));

        Assert.Equal(1, popup.HighlightedIndexForTest);
        Assert.Null(tip.Target);
        Assert.False(tip.IsOpen);
    }

    [Fact]
    public void A_move_message_without_a_move_leaves_the_highlight_alone()
    {
        // Windows sends one when the tip's window goes; it would take the highlight back from the keys.
        var at = (X: 40, Y: 50);
        var before = Window.DrivenCursorPosition;
        Window.DrivenCursorPosition = () => at;
        try
        {
            var popup = Popup();
            popup.HandleMessage(NativeConstants.WM_MOUSEMOVE, 0, IntPtr.Zero);
            popup.SetMouseHighlightForTest(1);

            popup.HandleMessage(NativeConstants.WM_MOUSEMOVE, 0, IntPtr.Zero);
            Assert.Equal(1, popup.HighlightedIndexForTest);

            at.X++;
            popup.HandleMessage(NativeConstants.WM_MOUSEMOVE, 0, IntPtr.Zero);
            Assert.Equal(-1, popup.HighlightedIndexForTest);
        }
        finally
        {
            Window.DrivenCursorPosition = before;
        }
    }
}
