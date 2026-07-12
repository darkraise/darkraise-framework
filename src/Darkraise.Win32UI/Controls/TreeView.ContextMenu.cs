namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class TreeView
{
    /// <summary>
    /// Attach a context menu to nodes. Invoked on right-click with the node under the cursor (or
    /// <c>null</c> when the click misses every row); return a <see cref="ContextMenu"/> to show at
    /// the cursor, or null for none. Mirrors <see cref="DataGrid.CellContextMenu"/>.
    /// </summary>
    public Func<TreeNode?, ContextMenu?>? NodeContextMenu { get; set; }

    private TreeNode? _lastContextNode;

    internal TreeNode? LastContextNodeForTest => _lastContextNode;

    /// <summary>Builds (always, so tests/handlers observe it) and, when hosted, shows the node menu.</summary>
    private void ShowNodeContextMenu(TreeNode? node)
    {
        _lastContextNode = node;
        var menu = NodeContextMenu?.Invoke(node);
        if (menu is { Items.Count: > 0 } && (OwnerWindow ?? FindOwnerWindow())?.Handle is { } host && host != IntPtr.Zero)
        {
            NativeMethods.GetCursorPos(out var pt);
            menu.Show(host, pt.X, pt.Y, this);
        }
    }

    internal void ShowNodeContextMenuForTest(TreeNode? node) => ShowNodeContextMenu(node);
}
