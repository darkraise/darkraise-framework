namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Enter on a row with children toggles it by default; <see cref="TreeView.EnterActivatesParents"/> makes it
/// activate the row instead, the way a leaf is, while the arrow keys still expand and collapse.</summary>
[Collection("ThemeManager")]
public class TreeViewEnterKeyTests
{
    public TreeViewEnterKeyTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;
    private const int VkLeft = 0x25;

    private static TreeView Tree(out TreeNode parent, out TreeNode leaf)
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 200,
            NodeHeight = 24,
            ShowBorder = false,
        };
        leaf = new TreeNode { Text = "leaf" };
        parent = new TreeNode { Text = "parent", IsExpanded = true };
        parent.Children.Add(leaf);
        tree.Nodes.Add(parent);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        return tree;
    }

    [Fact]
    public void Enter_OnAParent_TogglesItByDefault()
    {
        var tree = Tree(out var parent, out _);
        var activated = new List<TreeNode>();
        tree.NodeActivated += activated.Add;
        tree.SelectedNode = parent;

        tree.OnKeyDown(VkReturn);

        Assert.False(parent.IsExpanded);
        Assert.Empty(activated);
    }

    [Fact]
    public void Enter_OnAParent_ActivatesItWhenEnterActivatesParents()
    {
        var tree = Tree(out var parent, out var leaf);
        tree.EnterActivatesParents = true;
        var activated = new List<TreeNode>();
        tree.NodeActivated += activated.Add;

        tree.SelectedNode = parent;
        tree.OnKeyDown(VkReturn);
        tree.SelectedNode = leaf;
        tree.OnKeyDown(VkReturn);

        Assert.True(parent.IsExpanded);
        Assert.Equal([parent, leaf], activated);
    }

    [Fact]
    public void Left_StillCollapsesAParentWhenEnterActivatesParents()
    {
        var tree = Tree(out var parent, out _);
        tree.EnterActivatesParents = true;
        tree.SelectedNode = parent;

        tree.OnKeyDown(VkLeft);

        Assert.False(parent.IsExpanded);
    }
}
