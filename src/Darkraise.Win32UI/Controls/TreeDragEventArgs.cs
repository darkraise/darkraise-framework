namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Describes a pending or completed drag-drop in a <see cref="TreeView"/>. The tree never mutates
/// the model itself — handle <see cref="TreeView.NodeDropped"/> and perform the move (e.g. with
/// <see cref="TreeView.MoveNode"/>). Set <see cref="Cancel"/> in <see cref="TreeView.NodeDropping"/>
/// to veto.
/// </summary>
public sealed class TreeDragEventArgs(IReadOnlyList<TreeNode> dragged, TreeNode target, TreeDropPosition position) : EventArgs
{
    public IReadOnlyList<TreeNode> Dragged { get; } = dragged;
    public TreeNode Target { get; } = target;
    public TreeDropPosition Position { get; } = position;
    public bool Cancel { get; set; }
}
