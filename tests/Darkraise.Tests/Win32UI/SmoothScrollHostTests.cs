namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SmoothScrollHostTests
{
    public SmoothScrollHostTests() => ThemeManager.Initialize();

    [Fact]
    public void ListBox_Wheel_EasesScrollOverFrames()
    {
        var list = new ListBox { Width = 200, Height = 100 };
        for (int i = 0; i < 100; i++)
            list.Items.Add($"item {i}");

        IScrollable s = list;
        Assert.True(s.HandleScroll(-NativeConstants.WHEEL_DELTA, horizontal: false)); // one detent down
        int afterWheel = list.ScrollOffsetForTest;
        ((IFrameTickable)list).OnFrameTick(16);
        int afterOneFrame = list.ScrollOffsetForTest;

        Assert.Equal(0, afterWheel); // target set, not yet moved
        Assert.True(afterOneFrame > 0); // eased part-way after a frame
        for (int i = 0; i < 200 && list.IsScrollAnimatingForTest; i++)
            ((IFrameTickable)list).OnFrameTick(16);
        Assert.True(list.ScrollOffsetForTest > afterOneFrame); // converged further
    }

    [Fact]
    public void TreeView_Wheel_EasesScroll_AndKeepsChevronAnimationAlive()
    {
        var tree = new TreeView { Width = 200, Height = 80 };
        var parent = new TreeNode { Text = "parent" };
        parent.Children.Add(new TreeNode { Text = "child" });
        tree.Nodes.Add(parent);
        for (int i = 0; i < 60; i++)
            tree.Nodes.Add(new TreeNode { Text = $"node {i}" }); // TreeNode has no string ctor — use the initializer
        tree.RebuildForTest();

        IScrollable s = tree;
        Assert.True(s.HandleScroll(-NativeConstants.WHEEL_DELTA, horizontal: false)); // arm scroll
        tree.ToggleNodeForTest(parent); // arm chevron (expand parent, spins disclosure arrow)

        Assert.True(tree.IsScrollAnimatingForTest); // both animating concurrently
        Assert.True(tree.IsArrowAnimatingForTest);

        // Tick both to completion through the single multiplexed OnFrameTick.
        for (int i = 0; i < 300 && (tree.IsScrollAnimatingForTest || tree.IsArrowAnimatingForTest); i++)
            ((IFrameTickable)tree).OnFrameTick(16);

        Assert.False(tree.IsScrollAnimatingForTest); // scroll settled (not killed by the chevron path)
        Assert.False(tree.IsArrowAnimatingForTest); // chevron settled (not killed by the scroll path)
    }
}
