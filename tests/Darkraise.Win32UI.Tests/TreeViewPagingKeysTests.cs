namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// PageUp/PageDown move the keyboard cursor by one viewport of rows and let the viewport follow,
/// mirroring DataGrid's own paging (data.md:81) and ScrollViewer's key map (containers.md:613).
/// Home/End were already implemented and are covered here so the whole extent-and-page family is
/// pinned in one place.
/// </summary>
[Collection("ThemeManager")]
public class TreeViewPagingKeysTests
{
    public TreeViewPagingKeysTests() => ThemeManager.Initialize();

    private const int W = 220;
    private const int H = 240;
    private const int NodeH = 24;

    // ShowBorder off so the viewport is exactly H: the page size is then H / NodeH with no border
    // inset to reason about, and every offset below is arithmetic a reader can check by hand.
    private const int Page = H / NodeH;

    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkHome = 0x24;
    private const int VkEnd = 0x23;

    private static TreeView FlatTree(int count, out List<TreeNode> nodes)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
            ShowBorder = false,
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

    [Fact]
    public void PageDown_MovesTheCursorOneViewportAndTheOffsetFollows()
    {
        var tree = FlatTree(200, out var nodes);
        tree.SelectedNode = nodes[0];
        Assert.Equal(0, tree.ScrollOffsetForTest);

        tree.HandleKeyForTest(VkPageDown, ctrl: false, shift: false);

        // A whole viewport of rows, not one row and not the whole list.
        Assert.Same(nodes[Page], tree.SelectedNode);
        // Row 10 spans 240..264 against a 0..240 viewport, so the minimum reveal is 24px.
        Assert.Equal((Page + 1) * NodeH - H, tree.ScrollOffsetForTest);

        tree.HandleKeyForTest(VkPageDown, ctrl: false, shift: false);
        Assert.Same(nodes[Page * 2], tree.SelectedNode);
        Assert.Equal((Page * 2 + 1) * NodeH - H, tree.ScrollOffsetForTest);
    }

    [Fact]
    public void PageUp_MovesTheCursorBackOneViewportAndTheOffsetFollows()
    {
        var tree = FlatTree(200, out var nodes);
        // Paged into position rather than assigned: assigning SelectedNode selects without scrolling,
        // so the viewport would still be at the top and PageUp would have nothing to scroll back from.
        tree.SelectedNode = nodes[0];
        for (int i = 0; i < 3; i++)
            tree.HandleKeyForTest(VkPageDown, ctrl: false, shift: false);
        Assert.Same(nodes[Page * 3], tree.SelectedNode);
        int deep = tree.ScrollOffsetForTest;
        Assert.True(deep > 0);

        tree.HandleKeyForTest(VkPageUp, ctrl: false, shift: false);

        Assert.Same(nodes[Page * 2], tree.SelectedNode);
        // Scrolling back reveals the row's TOP edge, so the offset is the row's own top.
        Assert.Equal(Page * 2 * NodeH, tree.ScrollOffsetForTest);
        Assert.True(tree.ScrollOffsetForTest < deep);
    }

    [Fact]
    public void Paging_ClampsAtBothEndsInsteadOfRunningOffTheList()
    {
        var tree = FlatTree(200, out var nodes);

        tree.SelectedNode = nodes[0];
        tree.HandleKeyForTest(VkPageUp, ctrl: false, shift: false);
        Assert.Same(nodes[0], tree.SelectedNode);
        Assert.Equal(0, tree.ScrollOffsetForTest);

        tree.SelectedNode = nodes[^1];
        tree.HandleKeyForTest(VkPageDown, ctrl: false, shift: false);
        Assert.Same(nodes[^1], tree.SelectedNode);
    }

    [Fact]
    public void PageDown_WithNoCursorLandsOnTheFirstRow()
    {
        var tree = FlatTree(200, out var nodes);
        Assert.Null(tree.SelectedNode);

        // Mirrors VK_DOWN and DataGrid.MoveFocus: the first key press with no cursor establishes
        // one at the top rather than jumping a page from an imaginary position.
        tree.HandleKeyForTest(VkPageDown, ctrl: false, shift: false);
        Assert.Same(nodes[0], tree.SelectedNode);
    }

    [Fact]
    public void ShiftPageDown_ExtendsTheSelectionFromTheAnchor()
    {
        var tree = FlatTree(200, out var nodes);
        tree.SelectionMode = TreeSelectionMode.Extended;
        // Through a real click: only that path sets the range anchor, and Shift extends from the
        // anchor, so a plain SelectedNode assignment would leave nothing to extend from.
        tree.SelectFromClickForTest(nodes[0], ctrl: false, shift: false);

        tree.HandleKeyForTest(VkPageDown, ctrl: false, shift: true);

        Assert.Same(nodes[Page], tree.SelectedNode);
        Assert.Equal(Page + 1, tree.SelectedNodes.Count);
        Assert.Contains(nodes[0], tree.SelectedNodes);
        Assert.Contains(nodes[Page], tree.SelectedNodes);
    }

    /// <summary>
    /// A MeasureToContent tree reports its full content height and never scrolls internally — it
    /// defers scrolling to its host ScrollViewer. Its own Height is therefore the whole list, not a
    /// viewport, so a page computed from it would be the entire list and paging would degenerate into
    /// End. It must decline the key instead, so InputRouter.BubbleKeyDown carries it to the host that
    /// does own the viewport, which is how such a tree already paged before paging existed here.
    /// </summary>
    [Fact]
    public void MeasureToContentTree_DeclinesPagingSoItsHostViewportHandlesIt()
    {
        var tree = FlatTree(200, out var nodes);
        tree.MeasureToContent = true;
        tree.SelectedNode = nodes[0];

        Assert.False(tree.OnKeyDown(VkPageDown));
        Assert.False(tree.OnKeyDown(VkPageUp));
        Assert.Same(nodes[0], tree.SelectedNode);
    }

    [Fact]
    public void HomeAndEnd_JumpToTheExtents()
    {
        var tree = FlatTree(200, out var nodes);
        tree.SelectedNode = nodes[0];

        tree.HandleKeyForTest(VkEnd, ctrl: false, shift: false);
        Assert.Same(nodes[^1], tree.SelectedNode);
        Assert.Equal(200 * NodeH - H, tree.ScrollOffsetForTest);

        tree.HandleKeyForTest(VkHome, ctrl: false, shift: false);
        Assert.Same(nodes[0], tree.SelectedNode);
        Assert.Equal(0, tree.ScrollOffsetForTest);
    }
}
