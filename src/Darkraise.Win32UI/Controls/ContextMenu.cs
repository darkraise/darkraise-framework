namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public class ContextMenu
{
    private MenuPopup? _popup;

    public List<MenuItem> Items { get; } = [];

    /// <summary>
    /// Show the context menu at the given screen coordinates. <paramref name="trigger"/> — the
    /// control that invoked the menu (a grid, a tree, a field) — is optional for back-compat but
    /// is what Esc-close returns focus to and what scopes the menu to an owner window's Esc stack;
    /// omitting it means Esc cannot close this menu.
    /// </summary>
    public void Show(IntPtr parentHwnd, int screenX, int screenY, Control? trigger = null)
    {
        Close();

        if (Items.Count == 0)
            return;

        _popup = new MenuPopup(Items, Close)
        {
            OwnerHandle = parentHwnd,
            OwnerWindow = trigger?.OwnerWindow ?? trigger?.FindOwnerWindow(),
            Trigger = trigger,
        };
        _popup.Show(screenX, screenY);
    }

    /// <summary>
    /// Show the context menu at the current cursor position.
    /// </summary>
    public void Show(IntPtr parentHwnd, Control? trigger = null)
    {
        NativeMethods.GetCursorPos(out var pt);
        Show(parentHwnd, pt.X, pt.Y, trigger);
    }

    public void Close()
    {
        _popup?.CloseAll();
        _popup = null;
    }
}
