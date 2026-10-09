namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewBindingTests
{
    public TreeViewBindingTests() => ThemeManager.Initialize();

    private sealed class Item
    {
        public string Name { get; init; } = "";
        public Item[] Kids { get; init; } = [];
    }

    private static TreeView NewTree()
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 200,
            NodeHeight = 24,
        };
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        return tree;
    }

    private static Item[] Sample() => [new Item { Name = "A", Kids = [new Item { Name = "A1" }] }, new Item { Name = "B" }];

    [Fact]
    public void Bind_Eager_BuildsFullTree_AndConfigures()
    {
        var tree = NewTree();
        var roots = Sample();
        tree.Bind(roots, x => x.Kids, (n, x) => n.Text = x.Name);

        Assert.Equal(2, tree.Nodes.Count);
        Assert.Equal("A", tree.Nodes[0].Text);
        Assert.Single(tree.Nodes[0].Children);
        Assert.Equal("A1", tree.Nodes[0].Children[0].Text);
        Assert.Empty(tree.Nodes[1].Children);
    }

    [Fact]
    public void Bind_StashesItemInTag()
    {
        var tree = NewTree();
        var roots = Sample();
        tree.Bind(roots, x => x.Kids, (n, x) => n.Text = x.Name);

        Assert.Same(roots[0], tree.Nodes[0].Tag);
    }

    [Fact]
    public void Bind_Lazy_BuildsRootsOnly_ThenMaterializesOnExpand()
    {
        var tree = NewTree();
        var roots = Sample();
        tree.Bind(roots, x => x.Kids, (n, x) => n.Text = x.Name, lazy: true);

        Assert.Equal(2, tree.Nodes.Count);
        Assert.Empty(tree.Nodes[0].Children); // not built yet
        Assert.True(tree.Nodes[0].HasExpander); // A has children
        Assert.False(tree.Nodes[1].HasExpander); // B has none

        tree.ToggleNodeForTest(tree.Nodes[0]); // expand → materialize

        Assert.Single(tree.Nodes[0].Children);
        Assert.Equal("A1", tree.Nodes[0].Children[0].Text);
    }

    [Fact]
    public void Bind_Lazy_MaterializesOnce()
    {
        var tree = NewTree();
        var roots = Sample();
        tree.Bind(roots, x => x.Kids, (n, x) => n.Text = x.Name, lazy: true);

        var a = tree.Nodes[0];
        tree.ToggleNodeForTest(a); // expand
        tree.ToggleNodeForTest(a); // collapse
        tree.ToggleNodeForTest(a); // expand again

        Assert.Single(a.Children); // not duplicated
    }

    [Fact]
    public void ClearBinding_RemovesNodes()
    {
        var tree = NewTree();
        tree.Bind(Sample(), x => x.Kids, (n, x) => n.Text = x.Name);
        tree.ClearBinding();

        Assert.Empty(tree.Nodes);
    }
}
