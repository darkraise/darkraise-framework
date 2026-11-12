namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewDragDropTests
{
    public TreeViewDragDropTests() => ThemeManager.Initialize();

    // Row geometry: border 1 + i*24. Row centers: 13, 37, 61, 85. x=50 avoids the arrow area.
    private static TreeView DragTree(out List<TreeNode> nodes, int n = 4)
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 300,
            NodeHeight = 24,
            AllowDragDrop = true,
        };
        nodes = [];
        for (int i = 0; i < n; i++)
        {
            var node = new TreeNode { Text = $"N{i}" };
            nodes.Add(node);
            tree.Nodes.Add(node);
        }
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 300));
        return tree;
    }

    private static (InputRouter Router, TreeView Tree) InWindow()
    {
        var window = new Window { Width = 400, Height = 400 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var tree = DragTree(out _);
        window.Add(tree);
        return (router, tree);
    }

    [Fact]
    public void A_hover_after_a_lost_press_does_not_start_a_drag()
    {
        var (held, heldTree) = InWindow();
        held.HandleMouseDown(MouseButton.Left, 50, 13);
        held.HandleMouseMove(50, 60);

        var (lost, lostTree) = InWindow();
        lost.HandleMouseDown(MouseButton.Left, 50, 13);
        lost.HandleCaptureLost();
        lost.HandleMouseMove(50, 60);

        Assert.True(heldTree.IsDraggingForTest);
        Assert.False(lostTree.IsDraggingForTest);
    }

    [Fact]
    public void A_hover_after_a_press_handed_to_a_popup_does_not_start_a_drag()
    {
        var (router, tree) = InWindow();

        router.HandleMouseDown(MouseButton.Left, 50, 13);
        router.NotifyCaptureHandedOff();
        router.HandleMouseMove(50, 60);

        Assert.False(tree.IsDraggingForTest);
    }

    /// <summary>
    /// One pixel on each axis: the tolerance is the system's <c>SM_CXDRAG</c>/<c>SM_CYDRAG</c>
    /// halved, which a user can configure, and <c>SystemDragThreshold</c> only guarantees it is at
    /// least 1. A move of 1 is inside any threshold the helper can produce, so this does not depend
    /// on the host machine.
    /// </summary>
    [Fact]
    public void Drag_BelowThreshold_DoesNotStart()
    {
        var tree = DragTree(out _);
        tree.OnMouseDown(MouseButton.Left, 50, 13);
        tree.OnMouseMove(51, 14);
        Assert.False(tree.IsDraggingForTest);
    }

    [Fact]
    public void Drag_AboveThreshold_Starts()
    {
        var tree = DragTree(out _);
        tree.OnMouseDown(MouseButton.Left, 50, 13);
        tree.OnMouseMove(50, 37);
        Assert.True(tree.IsDraggingForTest);
    }

    [Fact]
    public void Drag_Disabled_DoesNotStart()
    {
        var tree = DragTree(out _);
        tree.AllowDragDrop = false;
        tree.OnMouseDown(MouseButton.Left, 50, 13);
        tree.OnMouseMove(50, 60);
        Assert.False(tree.IsDraggingForTest);
    }

    [Fact]
    public void DropPosition_TopThird_IsBefore()
    {
        var tree = DragTree(out _);
        tree.OnMouseDown(MouseButton.Left, 50, 13);
        tree.OnMouseMove(50, 51); // row 2 top third
        Assert.Equal(TreeDropPosition.Before, tree.DropPositionForTest);
    }

    [Fact]
    public void DropPosition_Middle_IsInto()
    {
        var tree = DragTree(out _);
        tree.OnMouseDown(MouseButton.Left, 50, 13);
        tree.OnMouseMove(50, 61); // row 2 center
        Assert.Equal(TreeDropPosition.Into, tree.DropPositionForTest);
    }

    [Fact]
    public void Drop_OntoDescendant_IsNoOp()
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 300,
            NodeHeight = 24,
            AllowDragDrop = true,
        };
        var child = new TreeNode { Text = "Child" };
        var root = new TreeNode { Text = "Root", IsExpanded = true };
        root.Children.Add(child);
        tree.Nodes.Add(root);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 300));

        bool dropped = false;
        tree.NodeDropped += _ => dropped = true;

        tree.OnMouseDown(MouseButton.Left, 50, 13); // press root
        tree.OnMouseMove(50, 37); // drag onto child (its descendant)
        tree.OnMouseUp(MouseButton.Left, 50, 37);

        Assert.False(dropped);
    }

    [Fact]
    public void Drop_FiresDropping_ThenDropped()
    {
        var tree = DragTree(out _);
        bool dropping = false,
            dropped = false;
        tree.NodeDropping += _ => dropping = true;
        tree.NodeDropped += _ => dropped = true;

        tree.OnMouseDown(MouseButton.Left, 50, 13); // N0
        tree.OnMouseMove(50, 37); // onto N1
        tree.OnMouseUp(MouseButton.Left, 50, 37);

        Assert.True(dropping);
        Assert.True(dropped);
    }

    [Fact]
    public void Drop_Vetoed_DoesNotFireDropped()
    {
        var tree = DragTree(out _);
        tree.NodeDropping += a => a.Cancel = true;
        bool dropped = false;
        tree.NodeDropped += _ => dropped = true;

        tree.OnMouseDown(MouseButton.Left, 50, 13);
        tree.OnMouseMove(50, 37);
        tree.OnMouseUp(MouseButton.Left, 50, 37);

        Assert.False(dropped);
    }

    [Fact]
    public void MoveNode_Into_MovesUnderTarget()
    {
        var tree = DragTree(out var nodes, 3);
        tree.MoveNode(nodes[0], nodes[1], TreeDropPosition.Into);

        Assert.Contains(nodes[0], nodes[1].Children);
        Assert.DoesNotContain(nodes[0], tree.Nodes);
    }

    [Fact]
    public void MoveNode_After_ReordersSiblings()
    {
        var tree = DragTree(out var nodes, 3); // N0, N1, N2
        tree.MoveNode(nodes[0], nodes[2], TreeDropPosition.After);

        Assert.Equal(new[] { nodes[1], nodes[2], nodes[0] }, tree.Nodes);
    }
}
