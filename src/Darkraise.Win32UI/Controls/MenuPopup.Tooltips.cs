namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

internal partial class MenuPopup
{
    private ItemTooltip? _itemTooltip;

    internal Tooltip? ItemTooltipForTest => _itemTooltip;

    /// <summary>Points the menu's one tooltip at the row the pointer is on; a row reached by key shows none. It hangs
    /// on the control that opened the chain, whose window gives the dwell its clock.</summary>
    private void SyncItemTooltip()
    {
        HideItemTooltip();
        if (
            _highlightSource != HighlightSource.Mouse
            || _highlightedIndex < 0
            || _highlightedIndex >= _items.Count
            || _items[_highlightedIndex] is not { IsEnabled: true, Tooltip: { Length: > 0 } text }
            || Root.Trigger is not { } trigger
        )
            return;
        _itemTooltip ??= new ItemTooltip(this);
        _itemTooltip.Text = text;
        _itemTooltip.Target = trigger;
        _itemTooltip.BeginHover();
    }

    private void HideItemTooltip()
    {
        if (_itemTooltip is not null)
            _itemTooltip.Target = null;
    }

    /// <summary>An open tip is the topmost overlay, which is the one the window sends keys to, so it hands them to the
    /// menu under it: the arrows, type-ahead and Esc act as if no tip were open.</summary>
    private sealed class ItemTooltip(MenuPopup menu) : Tooltip, IKeyboardNavigableOverlay
    {
        bool IKeyboardNavigableOverlay.HandleNavigationKey(int keyCode) => menu.Root.HandleNavKey(keyCode);

        bool IKeyboardNavigableOverlay.HandleNavigationChar(char c) => menu.Root.HandleNavChar(c);

        bool IKeyboardNavigableOverlay.IsMenuKeyboardTarget => true;

        Control? IDismissibleOverlay.DismissForEscape()
        {
            var root = menu.Root;
            menu.HideItemTooltip();
            return ((IDismissibleOverlay)root).DismissForEscape();
        }
    }
}
