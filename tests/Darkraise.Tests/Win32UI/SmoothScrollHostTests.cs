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
        using var clock = new SmoothScrollerClock();
        var list = new ListBox { Width = 200, Height = 100 };
        for (int i = 0; i < 100; i++)
            list.Items.Add($"item {i}");

        IScrollable s = list;
        Assert.True(s.HandleScroll(-NativeConstants.WHEEL_DELTA, horizontal: false)); // one detent down
        int afterWheel = list.ScrollOffsetForTest; // elapsed 0 -> still 0
        clock.Advance(16);
        ((IFrameTickable)list).OnFrameTick(16);
        int afterOneFrame = list.ScrollOffsetForTest;

        Assert.Equal(0, afterWheel); // target set, not yet moved
        Assert.True(afterOneFrame > 0); // eased part-way after a frame
        for (int i = 0; i < 200 && list.IsScrollAnimatingForTest; i++)
        {
            clock.Advance(16);
            ((IFrameTickable)list).OnFrameTick(16);
        }
        Assert.True(list.ScrollOffsetForTest > afterOneFrame); // converged further
    }

    [Fact]
    public void TreeView_Wheel_EasesScroll_AndKeepsChevronAnimationAlive()
    {
        using var clock = new SmoothScrollerClock();
        // The chevron now turns with the folder's reveal, which needs a frame scheduler and a laid-out tree.
        var tree = new TreeView { IsVisualNode = true };
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        tree.OwnerWindow = window;
        tree.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 200, 80));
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

        // Tick both to completion through the single multiplexed OnFrameTick. The chevron
        // advances from the deltaMs; the scroll advances from the clock.
        for (int i = 0; i < 300 && (tree.IsScrollAnimatingForTest || tree.IsArrowAnimatingForTest); i++)
        {
            clock.Advance(16);
            ((IFrameTickable)tree).OnFrameTick(16);
        }

        Assert.False(tree.IsScrollAnimatingForTest); // scroll settled (not killed by the chevron path)
        Assert.False(tree.IsArrowAnimatingForTest); // chevron settled (not killed by the scroll path)
    }

    [Fact]
    public void DataGrid_Wheel_EasesScroll_AndCoexistsWithSortAnimation()
    {
        var grid = new DataGrid { Width = 300, Height = 100 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => o?.ToString() ?? "",
            }
        );
        grid.ItemsSource = Enumerable.Range(0, 100).Select(i => (object)$"r{i}").ToList();

        using var clock = new SmoothScrollerClock();
        grid.SortColumnForTest(0, SortDirection.Ascending); // arms a sort fade
        IScrollable s = grid;
        Assert.True(s.HandleScroll(-NativeConstants.WHEEL_DELTA, horizontal: false));
        clock.Advance(16);
        grid.TickSortForTest(16); // one shared frame
        Assert.True(grid.ScrollOffsetForTest > 0);

        // The sort angle/opacity stay frame-delta-based via TickSortForTest; the scroll
        // advances from the clock.
        for (int i = 0; i < 300 && (grid.IsScrollAnimatingForTest || grid.IsSortAnimatingForTest); i++)
        {
            clock.Advance(16);
            grid.TickSortForTest(16);
        }
        Assert.False(grid.IsScrollAnimatingForTest);
        Assert.False(grid.IsSortAnimatingForTest);
    }

    [Fact]
    public void ComboBoxList_Wheel_EasesScroll()
    {
        using var clock = new SmoothScrollerClock();
        var combo = new ComboBox();
        for (int i = 0; i < 40; i++)
            combo.Items.Add($"opt {i}");
        var list = combo.CreateDropdownListForTest(); // internal seam

        IScrollable s = list;
        Assert.True(s.HandleScroll(-NativeConstants.WHEEL_DELTA, horizontal: false));
        clock.Advance(16);
        ((IFrameTickable)list).OnFrameTick(16);
        Assert.True(list.ScrollOffsetForTest > 0);
        for (int i = 0; i < 200 && list.IsScrollAnimatingForTest; i++)
        {
            clock.Advance(16);
            ((IFrameTickable)list).OnFrameTick(16);
        }
        Assert.False(list.IsScrollAnimatingForTest);
    }

    [Fact]
    public void MultiSelectList_Wheel_EasesScroll()
    {
        using var clock = new SmoothScrollerClock();
        var ms = new MultiSelect();
        for (int i = 0; i < 40; i++)
            ms.Items.Add($"tag {i}");
        var list = ms.CreateDropdownListForTest();

        IScrollable s = list;
        Assert.True(s.HandleScroll(-NativeConstants.WHEEL_DELTA, horizontal: false));
        clock.Advance(16);
        ((IFrameTickable)list).OnFrameTick(16);
        Assert.True(list.ScrollOffsetForTest > 0);
        for (int i = 0; i < 200 && list.IsScrollAnimatingForTest; i++)
        {
            clock.Advance(16);
            ((IFrameTickable)list).OnFrameTick(16);
        }
        Assert.False(list.IsScrollAnimatingForTest);
    }

    [Fact]
    public void CodeDisplay_Wheel_EasesVerticalScroll()
    {
        using var clock = new SmoothScrollerClock();
        var code = new CodeDisplay { Width = 300, Height = 120 };
        code.Code = string.Join("\n", Enumerable.Range(0, 200).Select(i => $"line {i}")); // the property is Code, not Text
        code.LayoutForTest(); // forces EnsureInputLayout → populates _maxScrollY

        IScrollable s = code;
        Assert.True(s.HandleScroll(-NativeConstants.WHEEL_DELTA, horizontal: false));
        clock.Advance(16);
        ((IFrameTickable)code).OnFrameTick(16);
        Assert.True(code.ScrollYForTest > 0);
        for (int i = 0; i < 300 && code.IsScrollAnimatingForTest; i++)
        {
            clock.Advance(16);
            ((IFrameTickable)code).OnFrameTick(16);
        }
        Assert.False(code.IsScrollAnimatingForTest);
    }
}
