namespace Darkraise.Win32UI.Controls;

internal interface IScrollable
{
    /// <summary>
    /// Handle a mouse-wheel scroll. Return true if the event was consumed; false to let the
    /// router keep walking up the tree to the next scrollable ancestor. Controls that cannot
    /// currently scroll (e.g. a ListBox whose content fits, or a TabControl whose strip has
    /// no overflow) must return false so the event propagates to an outer ScrollViewer.
    /// </summary>
    bool HandleScroll(int delta, bool horizontal);
}
