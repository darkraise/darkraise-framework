namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewVirtualizationTests
{
    public TreeViewVirtualizationTests() => ThemeManager.Initialize();

    private const int W = 220;
    private const int H = 200;
    private const int NodeH = 24;

    // Border insets ViewHeight by 1px per side, so a 200px tree shows 198 / 24 = 8 whole rows below
    // the top row: the on-screen window at offset 0 is rows [0, 8].
    private const int LastRowAtTop = 8;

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

    private static RecordingDrawingContext Render(TreeView t)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(t, ctx, W, H);
        return ctx;
    }

    private static int NodeIndex(string label) => int.Parse(label["Node ".Length..], CultureInfo.InvariantCulture);

    [Fact]
    public void LargeTree_PaintsOnlyTheVisibleWindow()
    {
        var tree = FlatTree(1000, out _);
        var ctx = Render(tree);

        var painted = ctx
            .Texts.Where(t => t.Text.StartsWith("Node ", StringComparison.Ordinal))
            .Select(t => NodeIndex(t.Text))
            .OrderBy(i => i)
            .ToList();

        // Painting is windowed: the rows drawn are exactly the declared visible range, not all 1000.
        var expected = Enumerable.Range(tree.FirstVisibleIndex, tree.LastVisibleIndex - tree.FirstVisibleIndex + 1);
        Assert.Equal(expected, painted);
        Assert.DoesNotContain(999, painted);
    }

    [Fact]
    public void VisibleRange_AtTop_SpansViewportRows()
    {
        var tree = FlatTree(1000, out _);
        Assert.Equal(0, tree.FirstVisibleIndex);
        Assert.Equal(LastRowAtTop, tree.LastVisibleIndex);
    }

    [Fact]
    public void VisibleRange_ClampsToLastRow_WhenScrolledToBottom()
    {
        var tree = FlatTree(1000, out var nodes);

        tree.ScrollIntoView(nodes[999]);

        Assert.Equal(999, tree.LastVisibleIndex);
        Assert.True(tree.FirstVisibleIndex > 0, "scrolled-to-bottom window must start below the first row");
    }

    [Fact]
    public void EmptyTree_VisibleRange_IsMinusOne()
    {
        var tree = FlatTree(0, out _);
        Assert.Equal(-1, tree.FirstVisibleIndex);
        Assert.Equal(-1, tree.LastVisibleIndex);
    }

    [Fact]
    public void ScrollIntoView_RevealsOffscreenNode()
    {
        var tree = FlatTree(1000, out var nodes);
        Assert.True(500 > tree.LastVisibleIndex, "node 500 must start off-screen");

        tree.ScrollIntoView(nodes[500]);

        Assert.InRange(500, tree.FirstVisibleIndex, tree.LastVisibleIndex);
    }

    [Fact]
    public void FlatIndex_MatchesPosition_AndUpdatesAfterCollapse()
    {
        var c0 = new TreeNode { Text = "c0" };
        var c1 = new TreeNode { Text = "c1" };
        var c2 = new TreeNode { Text = "c2" };
        var root0 = new TreeNode { Text = "r0", IsExpanded = true };
        root0.Children.Add(c0);
        root0.Children.Add(c1);
        root0.Children.Add(c2);
        var root1 = new TreeNode { Text = "r1" };

        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
        };
        tree.Nodes.Add(root0);
        tree.Nodes.Add(root1);
        tree.RefreshNodes();

        // Flattened: r0(0) c0(1) c1(2) c2(3) r1(4).
        Assert.Equal(0, tree.IndexOfFlatForTest(root0));
        Assert.Equal(3, tree.IndexOfFlatForTest(c2));
        Assert.Equal(4, tree.IndexOfFlatForTest(root1));

        tree.ToggleNodeForTest(root0); // collapse: children leave the flat list, r1 shifts up.

        Assert.Equal(0, tree.IndexOfFlatForTest(root0));
        Assert.Equal(-1, tree.IndexOfFlatForTest(c2));
        Assert.Equal(1, tree.IndexOfFlatForTest(root1));
    }

    [Fact]
    public void FlatIndex_ReturnsMinusOne_ForNodeNotInTree()
    {
        var tree = FlatTree(3, out _);
        Assert.Equal(-1, tree.IndexOfFlatForTest(new TreeNode { Text = "orphan" }));
    }

    [Fact]
    public void KeyboardDown_OnLargeTree_MovesToNextFlatNode()
    {
        var tree = FlatTree(1000, out var nodes);
        tree.SelectedNode = nodes[500];

        tree.HandleKeyForTest(0x28, ctrl: false, shift: false); // VK_DOWN

        Assert.Same(nodes[501], tree.SelectedNode);
    }
}
