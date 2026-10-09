namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewLazyTests
{
    public TreeViewLazyTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(Control c, int w = 200, int h = 200)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(c, ctx, w, h);
        return ctx;
    }

    private static TreeView Single(TreeNode node)
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 200,
            NodeHeight = 24,
        };
        tree.Nodes.Add(node);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        return tree;
    }

    [Fact]
    public void Expand_FiresNodeExpanding_BeforeFlip()
    {
        var child = new TreeNode { Text = "Child" };
        var root = new TreeNode { Text = "Root" };
        root.Children.Add(child);
        var tree = Single(root);

        bool expandedAtFire = true;
        bool fired = false;
        tree.NodeExpanding += n =>
        {
            fired = true;
            expandedAtFire = n.IsExpanded;
        };

        tree.ToggleNodeForTest(root);

        Assert.True(fired);
        Assert.False(expandedAtFire); // fired before the flip
        Assert.True(root.IsExpanded);
    }

    [Fact]
    public void Expand_LetsHandlerPopulateChildren()
    {
        var root = new TreeNode { Text = "Root", HasExpander = true }; // no children yet
        var tree = Single(root);
        tree.NodeExpanding += n => n.Children.Add(new TreeNode { Text = "Loaded" });

        tree.ToggleNodeForTest(root);

        Assert.True(root.IsExpanded);
        Assert.Single(root.Children);
    }

    [Fact]
    public void HasExpander_ShowsArrow_WithNoChildren()
    {
        var node = new TreeNode { Text = "Lazy", HasExpander = true };
        var ctx = Render(Single(node));
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath"); // the disclosure chevron
    }

    [Fact]
    public void PlainLeaf_NoExpanderArrow()
    {
        var node = new TreeNode { Text = "Leaf" };
        var ctx = Render(Single(node));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void IsLoading_ShowsAnimatedSpinner()
    {
        var node = new TreeNode
        {
            Text = "Loading…",
            HasExpander = true,
            IsLoading = true,
        };
        var tree = Single(node);
        var ctx = Render(tree);

        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath"); // spinner glyph
        Assert.True(tree.HasLoadingNodeForTest); // continuous animation engaged
    }
}
