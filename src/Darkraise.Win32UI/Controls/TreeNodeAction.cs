namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// A per-node hover action (VSCode-style): an icon shown at the trailing edge only while the
/// row is hovered, with a click hit-zone. Painted by the tree — it is not a hosted Control.
/// </summary>
public sealed class TreeNodeAction
{
    public IconKind Icon { get; init; }
    public string? Tooltip { get; init; }
    public Action<TreeNode> OnClick { get; init; } = static _ => { };
}
