namespace Darkraise.Win32UI.Controls;

public class TreeNode
{
    public string Text { get; set; } = "";
    public List<TreeNode> Children { get; } = [];
    public bool IsExpanded { get; set; }
    public bool IsSelected { get; set; }
    public object? Tag { get; set; }
    public int Level { get; internal set; }
    public bool HasChildren => Children.Count > 0;
}
