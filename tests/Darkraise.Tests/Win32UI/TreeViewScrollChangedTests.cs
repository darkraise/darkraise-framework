namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewScrollChangedTests
{
    public TreeViewScrollChangedTests() => ThemeManager.Initialize();

    private const int W = 220;
    private const int H = 200;
    private const int NodeH = 24;

    private static TreeView FlatTree(int count, out List<TreeNode> nodes)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
        };
        nodes = [];
        for (int i = 0; i < count; i++)
        {
            var n = new TreeNode { Text = $"Node {i}" };
            nodes.Add(n);
            tree.Nodes.Add(n);
        }
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));
        return tree;
    }

    private static void Render(TreeView t) => VisualTreeRenderer.Render(t, new RecordingDrawingContext(), W, H);

    [Fact]
    public void ScrollChanged_FiresOnceForAMoveAndNotForARepaintAtTheSameOffset()
    {
        var tree = FlatTree(1000, out var nodes);
        int raised = 0;
        tree.ScrollChanged += () => raised++;

        Render(tree);
        Assert.Equal(0, raised); // still at the top — nothing moved

        tree.ScrollIntoView(nodes[500]);
        Render(tree);
        Assert.Equal(1, raised);

        Render(tree);
        Assert.Equal(1, raised); // same offset, so no second raise
    }

    [Fact]
    public void ScrollChanged_FollowsTheWheelEaseAndStopsWhenItSettles()
    {
        using var clock = new SmoothScrollerClock();
        var tree = FlatTree(1000, out _);
        int raised = 0;
        tree.ScrollChanged += () => raised++;

        // The wheel only moves a target: the offset eases toward it over frames, so the event has to
        // come off the frame tick rather than the wheel alone.
        Assert.True(((IScrollable)tree).HandleScroll(-120, false));
        Assert.Equal(0, raised);

        for (int i = 0; i < 200 && tree.IsScrollAnimatingForTest; i++)
        {
            clock.Advance(16);
            ((IFrameTickable)tree).OnFrameTick(16);
        }

        Assert.True(raised > 0);
        Assert.True(tree.ScrollOffsetForTest > 0);

        int settled = raised;
        clock.Advance(16);
        ((IFrameTickable)tree).OnFrameTick(16);
        Assert.Equal(settled, raised);
    }

    [Fact]
    public void VisibleNodeCount_CountsFlattenedRowsNotDeclaredOnes()
    {
        var tree = FlatTree(1, out var nodes);
        nodes[0].Children.Add(new TreeNode { Text = "Child A" });
        nodes[0].Children.Add(new TreeNode { Text = "Child B" });
        tree.RefreshNodes();
        Assert.Equal(1, tree.VisibleNodeCount);

        nodes[0].IsExpanded = true;
        tree.RefreshNodes();
        Assert.Equal(3, tree.VisibleNodeCount);
    }

    [Fact]
    public void VisibleNodeAt_ResolvesTheVisibleWindowAndRejectsOutOfRange()
    {
        var tree = FlatTree(1000, out var nodes);
        tree.ScrollIntoView(nodes[500]);

        Assert.Same(nodes[tree.FirstVisibleIndex], tree.VisibleNodeAt(tree.FirstVisibleIndex));
        Assert.Same(nodes[tree.LastVisibleIndex], tree.VisibleNodeAt(tree.LastVisibleIndex));
        Assert.Null(tree.VisibleNodeAt(-1));
        Assert.Null(tree.VisibleNodeAt(tree.VisibleNodeCount));
    }
}
