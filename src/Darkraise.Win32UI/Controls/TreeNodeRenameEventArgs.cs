namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Raised before a tree node's inline rename commits. Set <see cref="Cancel"/> to veto, or adjust
/// <see cref="NewText"/> to coerce the committed value.
/// </summary>
public sealed class TreeNodeRenameEventArgs(TreeNode node, string newText) : EventArgs
{
    public TreeNode Node { get; } = node;
    public string NewText { get; set; } = newText;
    public bool Cancel { get; set; }
}
