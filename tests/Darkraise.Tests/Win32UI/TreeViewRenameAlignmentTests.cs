namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The F2 rename editor and the hosted-content cells must land on the same content column the label paints
/// in. The checkbox column reserves a fixed slot for every node when enabled, so any consumer of that column
/// which forgets it sits a whole checkbox to the left of the text it is supposed to be replacing.
/// </summary>
[Collection("ThemeManager")]
public class TreeViewRenameAlignmentTests
{
    public TreeViewRenameAlignmentTests() => ThemeManager.Initialize();

    private const int W = 220;
    private const int H = 200;

    private static TreeView Tree(bool checkBoxes)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = 24,
            ShowCheckBoxes = checkBoxes,
        };
        tree.Nodes.Add(new TreeNode { Text = "Alpha" });
        tree.Nodes.Add(new TreeNode { Text = "Beta" });
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));
        return tree;
    }

    /// <summary>The x the first node's label actually paints at.</summary>
    private static float PaintedLabelX(TreeView tree)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(tree, ctx, W, H);
        return ctx.Texts.Single(t => t.Text == "Alpha").X;
    }

    [Fact]
    public void RenameRect_AlignsWithTheLabel_WithoutCheckBoxes()
    {
        var tree = Tree(checkBoxes: false);
        Assert.Equal(PaintedLabelX(tree), tree.RenameRectForTest(0)!.Value.X);
    }

    [Fact]
    public void RenameRect_AlignsWithTheLabel_WithCheckBoxes()
    {
        var tree = Tree(checkBoxes: true);
        Assert.Equal(PaintedLabelX(tree), tree.RenameRectForTest(0)!.Value.X);
    }

    [Fact]
    public void CheckBoxColumn_ShiftsTheRenameRectRight()
    {
        Assert.True(
            Tree(checkBoxes: true).RenameRectForTest(0)!.Value.X > Tree(checkBoxes: false).RenameRectForTest(0)!.Value.X,
            "enabling the checkbox column must move the rename editor right by the reserved column"
        );
    }

    [Fact]
    public void HostedContentRect_AlignsWithTheLabel_WithCheckBoxes()
    {
        var tree = Tree(checkBoxes: true);
        Assert.Equal(PaintedLabelX(tree), tree.ContentRectForIndexForTest(0).X);
    }
}
