namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="TreeView.ShowsTrimmedTooltips"/>: the pointer resting on a node whose label the last paint
/// trimmed (<see cref="TreeNode.IsTextTrimmed"/>) starts one shared tooltip's dwell with
/// <see cref="TreeNode.Tooltip"/>, or the node's text; nothing shows on an untrimmed node.
/// </summary>
[Collection("ThemeManager")]
public class TreeViewTrimmedTooltipTests
{
    private const int W = 120;
    private const int RowHeight = 24;
    private const string LongName = "A very long branch name that cannot fit in this row";
    private const string ShortName = "main";

    public TreeViewTrimmedTooltipTests()
    {
        ThemeManager.Initialize();
        Tooltip.ResetWarmChainForTest();
    }

    private static TreeView Tree(int height, params TreeNode[] nodes)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = height,
            NodeHeight = RowHeight,
            ShowBorder = false,
        };
        foreach (var node in nodes)
            tree.Nodes.Add(node);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, height));
        Render(tree);
        return tree;
    }

    private static void Render(TreeView tree) =>
        VisualTreeRenderer.Render(tree, new RecordingDrawingContext(), tree.Width, tree.Height);

    private static void HoverRow(TreeView tree, int row) => tree.OnMouseMove(40, row * RowHeight + RowHeight / 2);

    private static bool TipShownFor(TreeView tree) =>
        tree.TrimmedTooltipForTest is { } tip && ReferenceEquals(tip.Target, tree) && (tip.IsHoverPendingForTest || tip.IsOpen);

    [Fact]
    public void The_structured_paint_marks_a_long_label_trimmed_and_a_short_one_not()
    {
        var longNode = new TreeNode { Text = LongName };
        var shortNode = new TreeNode { Text = ShortName };

        Tree(100, longNode, shortNode);

        Assert.True(longNode.IsTextTrimmed);
        Assert.False(shortNode.IsTextTrimmed);
    }

    [Fact]
    public void A_label_that_fits_after_a_resize_is_no_longer_marked()
    {
        var node = new TreeNode { Text = LongName };
        var tree = Tree(100, node);
        Assert.True(node.IsTextTrimmed);

        tree.Width = 2000;
        tree.ArrangeOverride(new Rectangle(0, 0, 2000, 100));
        Render(tree);

        Assert.False(node.IsTextTrimmed);
    }

    [Fact]
    public void A_whole_label_shows_its_tooltip_only_when_the_node_asks_for_it()
    {
        var asking = new TreeNode
        {
            Text = "wip",
            Tooltip = "On main: wip",
            AlwaysShowsTooltip = true,
        };
        var tree = Tree(100, asking, new TreeNode { Text = ShortName, Tooltip = "refs/heads/main" });
        tree.ShowsTrimmedTooltips = true;

        HoverRow(tree, 0);
        Assert.True(TipShownFor(tree));
        Assert.Equal("On main: wip", tree.TrimmedTooltipForTest!.Text);

        HoverRow(tree, 1);
        Assert.False(TipShownFor(tree));
    }

    [Fact]
    public void Hovering_a_trimmed_node_starts_a_dwell_with_its_tooltip_or_its_text()
    {
        var withTip = new TreeNode { Text = LongName, Tooltip = "refs/heads/" + LongName };
        var withoutTip = new TreeNode { Text = LongName + " too" };
        var tree = Tree(100, withTip, withoutTip);
        tree.ShowsTrimmedTooltips = true;

        HoverRow(tree, 0);
        Assert.True(TipShownFor(tree));
        Assert.Equal("refs/heads/" + LongName, tree.TrimmedTooltipForTest!.Text);

        HoverRow(tree, 1);
        Assert.True(TipShownFor(tree));
        Assert.Equal(LongName + " too", tree.TrimmedTooltipForTest.Text);
    }

    [Fact]
    public void A_paint_hook_that_trims_marks_the_node_and_the_tip_shows()
    {
        var node = new TreeNode { Text = ShortName, Tooltip = "the full name" };
        node.PaintContent = (_, _) => node.IsTextTrimmed = true; // a consumer's own paint, trimming its own text
        var tree = Tree(100, node);
        tree.ShowsTrimmedTooltips = true;

        HoverRow(tree, 0);

        Assert.True(TipShownFor(tree));
        Assert.Equal("the full name", tree.TrimmedTooltipForTest!.Text);
    }

    [Fact]
    public void An_untrimmed_node_shows_none()
    {
        var tree = Tree(100, new TreeNode { Text = ShortName, Tooltip = "set, but the label fits" });
        tree.ShowsTrimmedTooltips = true;

        HoverRow(tree, 0);

        Assert.False(TipShownFor(tree));
    }

    [Fact]
    public void Moving_onto_an_untrimmed_node_or_leaving_hides_it()
    {
        var tree = Tree(100, new TreeNode { Text = LongName }, new TreeNode { Text = ShortName });
        tree.ShowsTrimmedTooltips = true;

        HoverRow(tree, 0);
        Assert.True(TipShownFor(tree));
        HoverRow(tree, 1);
        Assert.False(TipShownFor(tree));

        HoverRow(tree, 0);
        Assert.True(TipShownFor(tree));
        tree.OnMouseLeave();
        Assert.False(TipShownFor(tree));
    }

    [Fact]
    public void A_scroll_hides_it()
    {
        using var clock = new SmoothScrollerClock();
        var nodes = new TreeNode[30];
        for (int i = 0; i < nodes.Length; i++)
            nodes[i] = new TreeNode { Text = $"{i} {LongName}" };
        var tree = Tree(100, nodes);
        tree.ShowsTrimmedTooltips = true;
        HoverRow(tree, 1);
        Assert.True(TipShownFor(tree));

        Assert.True(((IScrollable)tree).HandleScroll(-120, false));
        for (int frames = 0; frames < 400 && (frames == 0 || tree.IsScrollAnimatingForTest); frames++)
        {
            clock.Advance(16);
            ((IFrameTickable)tree).OnFrameTick(16);
        }

        Assert.True(tree.ScrollOffsetForTest > 0);
        Assert.False(TipShownFor(tree));
    }

    [Fact]
    public void It_is_off_by_default()
    {
        var tree = Tree(100, new TreeNode { Text = LongName });

        HoverRow(tree, 0);

        Assert.False(tree.ShowsTrimmedTooltips);
        Assert.False(TipShownFor(tree));
    }
}
