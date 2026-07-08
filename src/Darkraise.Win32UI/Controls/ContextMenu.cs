namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public class ContextMenu
{
    private MenuPopup? _popup;

    public List<MenuItem> Items { get; } = [];

    /// <summary>
    /// Show the context menu at the given screen coordinates.
    /// </summary>
    public void Show(IntPtr parentHwnd, int screenX, int screenY)
    {
        Close();

        if (Items.Count == 0)
            return;

        _popup = new MenuPopup(Items, Close) { OwnerHandle = parentHwnd };
        _popup.Show(screenX, screenY);
    }

    /// <summary>
    /// Show the context menu at the current cursor position.
    /// </summary>
    public void Show(IntPtr parentHwnd)
    {
        NativeMethods.GetCursorPos(out var pt);
        Show(parentHwnd, pt.X, pt.Y);
    }

    public void Close()
    {
        _popup?.CloseAll();
        _popup = null;
    }
}
