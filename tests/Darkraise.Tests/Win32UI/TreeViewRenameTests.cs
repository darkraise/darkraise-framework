namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewRenameTests
{
    public TreeViewRenameTests() => ThemeManager.Initialize();

    private static TreeView Tree(out TreeNode node, int count = 3)
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 200,
            NodeHeight = 24,
        };
        node = new TreeNode { Text = "Original" };
        tree.Nodes.Add(node);
        for (int i = 1; i < count; i++)
            tree.Nodes.Add(new TreeNode { Text = $"Other {i}" });
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        return tree;
    }

    [Fact]
    public void BeginRename_ThenCommit_SetsText_AndRaises()
    {
        var tree = Tree(out var node);
        bool renamed = false;
        string? final = null;
        tree.NodeRenamed += (n, t) =>
        {
            renamed = true;
            final = t;
        };

        tree.BeginRename(node);
        Assert.True(tree.IsRenamingForTest);
        tree.SetRenameTextForTest("Renamed");
        tree.CommitRename();

        Assert.False(tree.IsRenamingForTest);
        Assert.Equal("Renamed", node.Text);
        Assert.True(renamed);
        Assert.Equal("Renamed", final);
    }

    [Fact]
    public void Cancel_LeavesTextUnchanged()
    {
        var tree = Tree(out var node);
        tree.BeginRename(node);
        tree.SetRenameTextForTest("Nope");
        tree.CancelRename();

        Assert.False(tree.IsRenamingForTest);
        Assert.Equal("Original", node.Text);
    }

    [Fact]
    public void Veto_KeepsOldText()
    {
        var tree = Tree(out var node);
        tree.NodeRenaming += a => a.Cancel = true;

        tree.BeginRename(node);
        tree.SetRenameTextForTest("Nope");
        tree.CommitRename();

        Assert.Equal("Original", node.Text);
        Assert.False(tree.IsRenamingForTest);
    }

    [Fact]
    public void Renaming_CanCoerceNewText()
    {
        var tree = Tree(out var node);
        tree.NodeRenaming += a => a.NewText = a.NewText.Trim();

        tree.BeginRename(node);
        tree.SetRenameTextForTest("  Trimmed  ");
        tree.CommitRename();

        Assert.Equal("Trimmed", node.Text);
    }

    [Fact]
    public void Scroll_CancelsRename()
    {
        // Overflow so ScrollToY actually moves: 12 rows * 24 = 288 > 198 view.
        var tree = Tree(out var node, count: 12);
        tree.BeginRename(node);
        Assert.True(tree.IsRenamingForTest);

        tree.ScrollToYForTest(48);
        Assert.False(tree.IsRenamingForTest);
    }

    [Fact]
    public void Collapse_CancelsRename()
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 200,
            NodeHeight = 24,
        };
        var child = new TreeNode { Text = "Child" };
        var root = new TreeNode { Text = "Root", IsExpanded = true };
        root.Children.Add(child);
        tree.Nodes.Add(root);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 200));

        tree.BeginRename(child);
        Assert.True(tree.IsRenamingForTest);

        tree.ToggleNodeForTest(root); // collapse → RebuildFlatList → cancel
        Assert.False(tree.IsRenamingForTest);
    }

    [Fact]
    public void F2_BeginsRename_OnSelectedNode()
    {
        var tree = Tree(out var node);
        tree.SelectedNode = node;
        tree.HandleKeyForTest(0x71, ctrl: false, shift: false);

        Assert.True(tree.IsRenamingForTest);
    }
}
