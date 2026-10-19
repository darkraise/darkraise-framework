namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Lookups and feedback for a tree that takes drops from a <see cref="Input.DragSession"/>. The tree does not
/// implement <see cref="Input.IDropTarget"/> itself: a consumer subclasses it (or wraps it in a container) and
/// implements the interface there, using <see cref="NodeAt(int, int)"/> to find the row under the pointer and
/// <see cref="DropHighlightNode"/> to outline it. The tree's own <see cref="AllowDragDrop"/> reordering is separate
/// and unchanged; a session never arms it, because the session owns the pointer while it runs.
/// </summary>
public partial class TreeView
{
    private TreeNode? _dropHighlightNode;

    /// <summary>
    /// The visible node whose row holds (<paramref name="x"/>, <paramref name="y"/>) in the tree's own coordinates,
    /// or null outside the tree, over its scrollbar or below the last row.
    /// </summary>
    public TreeNode? NodeAt(int x, int y)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height || InScrollbarStrip(x, y))
            return null;
        return NodeAt(y);
    }

    /// <summary>
    /// A node outlined as the target of a drop from outside the tree, drawn like the tree's own "drop into" cue; null
    /// for none. Set it from <see cref="Input.IDropTarget.OnDragOver"/> and clear it on leave and drop. A node that
    /// is not visible draws nothing.
    /// </summary>
    public TreeNode? DropHighlightNode
    {
        get => _dropHighlightNode;
        set
        {
            if (ReferenceEquals(_dropHighlightNode, value))
                return;
            _dropHighlightNode = value;
            Invalidate();
        }
    }
}
