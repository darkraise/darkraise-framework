using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// The tree reports the node under the pointer, not the flat index: a rebuild that keeps the node
/// is silent, and any scroll under a still pointer reports the row now under it — but not once the
/// pointer has left.
/// </summary>
[Collection("ThemeManager")]
public class TreeViewHoverTests
{
    public TreeViewHoverTests() => ThemeManager.Initialize();

    private static (TreeView Tree, List<TreeNode> Nodes, List<TreeNode?> Events) Tree(int count, int height = 200)
    {
        var tree = new TreeView
        {
            Width = 240,
            Height = height,
            NodeHeight = 20,
            ShowBorder = false,
        };
        var nodes = new List<TreeNode>();
        for (int i = 0; i < count; i++)
        {
            var node = new TreeNode { Text = $"node {i}" };
            nodes.Add(node);
            tree.Nodes.Add(node);
        }
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 240, height));
        var events = new List<TreeNode?>();
        tree.HoveredNodeChanged += events.Add;
        return (tree, nodes, events);
    }

    // A tree inside a window with a real router, so IsPointerWithin follows the pointer as it does live.
    private static (TreeView Tree, InputRouter Router, List<TreeNode?> Events) Routed()
    {
        var window = new Window { Width = 400, Height = 400 };
        var tree = new TreeView
        {
            Width = 200,
            Height = 200,
            NodeHeight = 28,
            ShowBorder = false,
        };
        for (int i = 0; i < 40; i++)
            tree.Nodes.Add(new TreeNode { Text = $"node {i}" });
        tree.RefreshNodes();
        window.Add(tree);
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        var events = new List<TreeNode?>();
        tree.HoveredNodeChanged += events.Add;
        return (tree, new InputRouter(window), events);
    }

    // At least one tick: a scroll that snaps rather than eases still reports on the next frame.
    private static void Settle(TreeView tree, SmoothScrollerClock clock)
    {
        int frames = 0;
        do
        {
            clock.Advance(16);
            ((IFrameTickable)tree).OnFrameTick(16);
        } while (tree.IsScrollAnimatingForTest && ++frames < 400);
    }

    [Fact]
    public void MovingOntoRows_RaisesOncePerNode()
    {
        var (tree, nodes, events) = Tree(3);

        tree.OnMouseMove(60, 5);
        tree.OnMouseMove(80, 12);
        tree.OnMouseMove(60, 25);

        Assert.Equal([nodes[0], nodes[1]], events);
    }

    [Fact]
    public void MovingBelowTheLastRow_RaisesNull()
    {
        var (tree, nodes, events) = Tree(2);

        tree.OnMouseMove(60, 5);
        tree.OnMouseMove(60, 150);

        Assert.Equal([nodes[0], null], events);
    }

    [Fact]
    public void Leaving_RaisesNull_OnlyWhenARowWasHovered()
    {
        var (tree, nodes, events) = Tree(2);

        tree.OnMouseLeave();
        tree.OnMouseMove(60, 5);
        tree.OnMouseLeave();

        Assert.Equal([nodes[0], null], events);
    }

    [Fact]
    public void RebuildKeepingTheHoveredNode_IsSilent()
    {
        var (tree, nodes, events) = Tree(3);
        tree.OnMouseMove(60, 25);

        tree.RefreshNodes();

        Assert.Equal([nodes[1]], events);
        Assert.Equal(1, tree.HoveredIndexForTest);
    }

    [Fact]
    public void RebuildMovingTheHoveredNode_FollowsIt()
    {
        var (tree, nodes, events) = Tree(3);
        tree.OnMouseMove(60, 25);

        tree.Nodes.RemoveAt(0);
        tree.RefreshNodes();

        Assert.Equal([nodes[1]], events);
        Assert.Equal(0, tree.HoveredIndexForTest);
    }

    [Fact]
    public void RebuildRemovingTheHoveredNode_RaisesNull()
    {
        var (tree, nodes, events) = Tree(3);
        tree.OnMouseMove(60, 25);

        tree.Nodes.Remove(nodes[1]);
        tree.RefreshNodes();

        Assert.Equal([nodes[1], null], events);
        Assert.Equal(-1, tree.HoveredIndexForTest);
    }

    [Fact]
    public void RowBounds_IsTheRowInControlCoordinates()
    {
        var (tree, nodes, _) = Tree(3);

        Assert.Equal(new Rectangle(0, 40, 240, 20), tree.RowBounds(nodes[2]));
    }

    [Fact]
    public void RowBounds_IsTheWholeRowForAPartlyVisibleRow()
    {
        var (tree, nodes, _) = Tree(40, height: 110);

        Assert.Equal(new Rectangle(0, 100, 240, 20), tree.RowBounds(nodes[5]));
        Assert.Null(tree.RowBounds(nodes[6]));
    }

    [Fact]
    public void RowBounds_IsNullForACollapsedChild()
    {
        var (tree, nodes, _) = Tree(2);
        var child = new TreeNode { Text = "child" };
        nodes[0].Children.Add(child);
        tree.RefreshNodes();

        Assert.Null(tree.RowBounds(child));
    }

    [Fact]
    public void RowBounds_IsNullForARowDepartingInACollapseSlide()
    {
        var (tree, folder) = TreeViewRevealTests.Build(expanded: true);
        var child = folder.Children[0];
        Assert.NotNull(tree.RowBounds(child));

        tree.ToggleNodeForTest(folder);
        TreeViewRevealTests.Tick(tree, 1f);

        Assert.True(tree.IsRevealLiveForTest);
        Assert.Null(tree.RowBounds(child));
    }

    [Fact]
    public void RowBounds_FollowsTheScrollOffset()
    {
        using var clock = new SmoothScrollerClock();
        var (tree, nodes, _) = Tree(40, height: 100);

        Assert.True(((IScrollable)tree).HandleScroll(-NativeConstants.WHEEL_DELTA, false));
        Settle(tree, clock);

        int offset = tree.ScrollOffsetForTest;
        Assert.True(offset >= 20);
        Assert.Null(tree.RowBounds(nodes[0]));
        Assert.Equal(new Rectangle(0, 5 * 20 - offset, 240, 20), tree.RowBounds(nodes[5]));
        Assert.Null(tree.RowBounds(nodes[39]));
    }

    [Fact]
    public void WheelScroll_ReportsTheRowUnderTheStillPointer()
    {
        using var clock = new SmoothScrollerClock();
        var (tree, router, events) = Routed();
        router.HandleMouseMove(100, 20);
        Assert.Same(tree.Nodes[0], Assert.Single(events));

        Assert.True(((IScrollable)tree).HandleScroll(-NativeConstants.WHEEL_DELTA, false));
        Settle(tree, clock);

        Assert.False(tree.IsScrollAnimatingForTest);
        int expected = (20 + tree.ScrollOffsetForTest) / 28;
        Assert.True(expected > 0);
        Assert.Same(tree.Nodes[expected], events[^1]);
    }

    [Fact]
    public void ProgrammaticScroll_ReportsTheRowUnderTheStillPointer()
    {
        using var clock = new SmoothScrollerClock();
        var (tree, router, events) = Routed();
        router.HandleMouseMove(100, 20);

        tree.ScrollIntoView(tree.Nodes[39]);
        Settle(tree, clock);

        int expected = (20 + tree.ScrollOffsetForTest) / 28;
        Assert.True(expected > 0);
        Assert.Same(tree.Nodes[expected], events[^1]);
    }

    [Fact]
    public void ScrollAfterThePointerLeft_RaisesNothing()
    {
        using var clock = new SmoothScrollerClock();
        var (tree, router, events) = Routed();
        router.HandleMouseMove(100, 20);
        router.HandleMouseMove(300, 300);
        Assert.Equal([tree.Nodes[0], null], events);

        Assert.True(((IScrollable)tree).HandleScroll(-NativeConstants.WHEEL_DELTA, false));
        Settle(tree, clock);

        Assert.True(tree.ScrollOffsetForTest > 0);
        Assert.Equal([tree.Nodes[0], null], events);
    }

    [Fact]
    public void RebuildRemovingTheHoveredNode_RaisesNullOnceTheScrollIsClamped()
    {
        using var clock = new SmoothScrollerClock();
        var (tree, nodes, events) = Tree(40, height: 100);
        tree.ScrollIntoView(nodes[39]);
        Settle(tree, clock);
        tree.OnMouseMove(60, 90);
        Assert.Same(nodes[39], events[^1]);
        int offsetSeen = -1;
        tree.HoveredNodeChanged += node =>
        {
            if (node is null)
                offsetSeen = tree.ScrollOffsetForTest;
        };

        for (int i = 39; i >= 10; i--)
            tree.Nodes.RemoveAt(i);
        tree.RefreshNodes();

        Assert.Null(events[^1]);
        Assert.Equal(100, offsetSeen);
    }

    [Fact]
    public void CollapseHidingTheHoveredNode_RaisesNullOnceTheScrollIsClamped()
    {
        using var clock = new SmoothScrollerClock();
        var (tree, nodes, events) = Tree(1, height: 100);
        for (int i = 0; i < 40; i++)
            nodes[0].Children.Add(new TreeNode { Text = $"child {i}" });
        nodes[0].IsExpanded = true;
        tree.RefreshNodes();
        tree.ScrollIntoView(nodes[0].Children[39]);
        Settle(tree, clock);
        tree.OnMouseMove(60, 90);
        Assert.Same(nodes[0].Children[39], events[^1]);
        int offsetSeen = -1;
        tree.HoveredNodeChanged += node =>
        {
            if (node is null)
                offsetSeen = tree.ScrollOffsetForTest;
        };

        tree.ToggleNodeForTest(nodes[0], animate: false);

        Assert.Null(events[^1]);
        Assert.Equal(0, offsetSeen);
    }

    [Fact]
    public void RowBounds_WithABorder_MatchesTheRowTheHitTestFinds()
    {
        var tree = new TreeView
        {
            Width = 240,
            Height = 200,
            NodeHeight = 20,
            ShowBorder = true,
        };
        var nodes = new List<TreeNode>();
        for (int i = 0; i < 5; i++)
        {
            var node = new TreeNode { Text = $"node {i}" };
            nodes.Add(node);
            tree.Nodes.Add(node);
        }
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 240, 200));
        var events = new List<TreeNode?>();
        tree.HoveredNodeChanged += events.Add;

        var bounds = tree.RowBounds(nodes[2]);

        Assert.Equal(new Rectangle(1, 41, 238, 20), bounds);
        tree.OnMouseMove(60, bounds!.Value.Y);
        Assert.Same(nodes[2], events[^1]);
        tree.OnMouseMove(60, bounds.Value.Y + bounds.Value.Height - 1);
        Assert.Same(nodes[2], events[^1]);
        tree.OnMouseMove(60, bounds.Value.Y - 1);
        Assert.Same(nodes[1], events[^1]);
    }

    [Fact]
    public void KeyboardScroll_MovesRowBoundsAndReportsTheRowUnderTheStillPointer()
    {
        using var clock = new SmoothScrollerClock();
        var (tree, router, events) = Routed();
        router.HandleMouseMove(100, 20);

        tree.OnKeyDown(0x22); // VK_NEXT
        tree.OnKeyDown(0x22);
        Settle(tree, clock);

        int offset = tree.ScrollOffsetForTest;
        Assert.True(offset > 0);
        var under = tree.Nodes[(20 + offset) / 28];
        Assert.Same(under, events[^1]);
        var bounds = tree.RowBounds(under);
        Assert.NotNull(bounds);
        Assert.InRange(20, bounds.Value.Y, bounds.Value.Y + bounds.Value.Height - 1);
    }

    [Fact]
    public void ScrollbarDrag_MovesRowBoundsAndRaisesScrollChanged()
    {
        var (tree, nodes, _) = Tree(40, height: 100);
        VisualTreeRenderer.Render(tree, new RecordingDrawingContext(), 240, 100);
        int scrolls = 0;
        tree.ScrollChanged += () => scrolls++;
        int stripX = 240 - ScrollbarPainter.StripWidth / 2;

        // Below the 14 px up-stepper, on the thumb at the top of the track.
        tree.OnMouseDown(MouseButton.Left, stripX, 20);
        tree.OnMouseMove(stripX, 60);
        tree.OnMouseUp(MouseButton.Left, stripX, 60);

        int offset = tree.ScrollOffsetForTest;
        Assert.True(offset > 0);
        Assert.True(scrolls > 0);
        int first = offset / 20 + 1;
        Assert.Equal(new Rectangle(0, first * 20 - offset, 240, 20), tree.RowBounds(nodes[first]));
    }
}
