namespace Darkraise.Win32UI.Controls.Tabs;

using Darkraise.Win32UI.Controls.Tabs.Input;

public partial class TabControl
{
    public Func<TabItem, ContextMenu?>? TabContextMenu { get; set; }

    private void ShowTabContextMenu(int x, int y)
    {
        var strip = GetCurrentStripBounds();
        if (
            x < strip.X
            || x >= strip.Right
            || y < strip.Y
            || y >= strip.Bottom
            || _overflow.HitTestChevron(x, y, strip, Position, OverflowMode) != ChevronZone.None
        )
            return;
        int hit = HitTestTab(x, y);
        if (hit < 0)
            return;
        var menu = TabContextMenu?.Invoke(_tabs[hit]);
        if (menu is { Items.Count: > 0 } && (OwnerWindow ?? FindOwnerWindow())?.Handle is { } handle && handle != IntPtr.Zero)
            menu.Show(handle, this);
    }
}
