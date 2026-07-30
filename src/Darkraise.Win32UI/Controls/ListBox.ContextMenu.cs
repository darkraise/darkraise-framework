namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class ListBox
{
    /// <summary>
    /// Attach a context menu to rows. Invoked on right-click with the row index under the cursor;
    /// return a <see cref="ContextMenu"/> to show at the cursor, or null for none. Mirrors
    /// <see cref="TreeView.NodeContextMenu"/>.
    /// </summary>
    public Func<int, ContextMenu?>? ItemContextMenu { get; set; }

    /// <summary>
    /// Attach a context menu to the empty area below the last row. Invoked on right-click when the
    /// click lands on no row; return a <see cref="ContextMenu"/> to show at the cursor, or null.
    /// </summary>
    public Func<ContextMenu?>? EmptyAreaContextMenu { get; set; }

    /// <summary>Raised on right-click with the row index under the cursor, or -1 for empty space.</summary>
    public event Action<int>? ItemRightClicked;

    private int _lastContextIndex = -1;

    internal int LastContextIndexForTest => _lastContextIndex;

    /// <summary>Builds (always, so tests/handlers observe it) and, when hosted, shows the menu.</summary>
    private void ShowContextMenu(int index)
    {
        _lastContextIndex = index;
        ItemRightClicked?.Invoke(index);

        var menu = index >= 0 ? ItemContextMenu?.Invoke(index) : EmptyAreaContextMenu?.Invoke();
        if (menu is { Items.Count: > 0 } && (OwnerWindow ?? FindOwnerWindow())?.Handle is { } host && host != IntPtr.Zero)
        {
            NativeMethods.GetCursorPos(out var pt);
            menu.Show(host, pt.X, pt.Y, this);
        }
    }

    internal void ShowContextMenuForTest(int index) => ShowContextMenu(index);
}
