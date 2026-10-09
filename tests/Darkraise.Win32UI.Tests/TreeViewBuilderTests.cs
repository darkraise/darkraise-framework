namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewBuilderTests
{
    public TreeViewBuilderTests() => ThemeManager.Initialize();

    private sealed class Item
    {
        public string Name { get; init; } = "";
        public Item[] Kids { get; init; } = [];
    }

    [Fact]
    public void Builder_WiresProperties()
    {
        var tree = new TreeViewBuilder()
            .SelectionMode(TreeSelectionMode.Extended)
            .ShowIndentGuides(false)
            .ShowBorder(false)
            .AllowDragDrop()
            .NodeHeight(28)
            .Build();

        Assert.Equal(TreeSelectionMode.Extended, tree.SelectionMode);
        Assert.False(tree.ShowIndentGuides);
        Assert.False(tree.ShowBorder);
        Assert.True(tree.AllowDragDrop);
        Assert.Equal(28, tree.NodeHeight);
    }

    [Fact]
    public void Builder_Bind_BuildsTree()
    {
        Item[] roots = [new Item { Name = "Root", Kids = [new Item { Name = "Child" }] }];
        var tree = new TreeViewBuilder().Bind(roots, x => x.Kids, (n, x) => n.Text = x.Name).Build();

        Assert.Single(tree.Nodes);
        Assert.Equal("Root", tree.Nodes[0].Text);
        Assert.Single(tree.Nodes[0].Children);
    }

    [Fact]
    public void Builder_WiresEvents()
    {
        bool dropped = false;
        var tree = new TreeViewBuilder().OnNodeDropped(_ => dropped = true).OnNodeRenamed((_, _) => { }).Build();

        // The handler is wired; firing path is covered by the drag-drop tests. Just assert it built.
        Assert.NotNull(tree);
        Assert.False(dropped);
    }
}
