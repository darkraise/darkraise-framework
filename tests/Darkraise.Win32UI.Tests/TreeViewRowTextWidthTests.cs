using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// RowTextWidth answers, before any paint, the width a node's content paint receives.
[Collection("ThemeManager")]
public sealed class TreeViewRowTextWidthTests
{
    public TreeViewRowTextWidthTests() => ThemeManager.Initialize();

    const int W = 260;
    const int H = 200;
    const int NodeH = 24;

    static TreeNode Recording(string text, Dictionary<TreeNode, int> painted)
    {
        var node = new TreeNode { Text = text };
        node.PaintContent = (_, cx) => painted[node] = cx.Bounds.Width;
        return node;
    }

    static TreeView Tree(params TreeNode[] roots)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
        };
        foreach (var root in roots)
            tree.Nodes.Add(root);
        tree.RefreshNodes();
        return tree;
    }

    static void Render(TreeView tree) => VisualTreeRenderer.Render(tree, new RecordingDrawingContext(), W, H);

    [Fact]
    public void ALeafAndAnExpandedChild_AnswerThePaintedWidth()
    {
        var painted = new Dictionary<TreeNode, int>();
        var leaf = Recording("leaf", painted);
        var child = Recording("child", painted);
        var group = new TreeNode { Text = "group", IsExpanded = true };
        group.Children.Add(child);
        var tree = Tree(leaf, group);

        var before = (tree.RowTextWidth(leaf), tree.RowTextWidth(child));
        Render(tree);

        Assert.Equal((painted[leaf], painted[child]), before);
        Assert.True(before.Item2 < before.Item1);
    }

    [Fact]
    public void AnOverflowingTree_TakesOffTheScrollbarReserve()
    {
        var painted = new Dictionary<TreeNode, int>();
        var group = new TreeNode { Text = "group", IsExpanded = true };
        for (var i = 0; i < 20; i++)
            group.Children.Add(Recording($"child {i}", painted));
        var tree = Tree(group);
        var first = group.Children[0];

        var before = tree.RowTextWidth(first);
        Render(tree);

        Assert.Equal(painted[first], before);
    }

    [Fact]
    public void ATreeWithNoWidth_OrACollapsedChild_AnswersZero()
    {
        var hidden = new TreeNode { Text = "hidden" };
        var group = new TreeNode { Text = "group", IsExpanded = false };
        group.Children.Add(hidden);
        var tree = Tree(group);
        var bare = new TreeView();
        var root = new TreeNode { Text = "root" };
        bare.Nodes.Add(root);
        bare.RefreshNodes();

        Assert.Equal(0, tree.RowTextWidth(hidden));
        Assert.Equal(0, bare.RowTextWidth(root));
    }
}
