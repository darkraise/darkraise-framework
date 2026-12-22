using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// A row whose name or description the tree cuts short offers them whole in a tooltip (unity-materials UI-2 and UX-2,
/// model-inspector: a material's path and a load note readable in a narrow pane). Rows are 20 high from y 0.
/// </summary>
[Collection("ThemeManager")]
public class TreeViewRowTooltipTests
{
    private const string LongName = "The material 'Painted' is remapped to a GUID no file of the project has";

    public TreeViewRowTooltipTests() => ThemeManager.Initialize();

    [Fact]
    public void ARowWhoseNameIsCut_OffersItWholeInATooltip_AndARowShownWholeOffersNone()
    {
        var tree = Tree(width: 160, new TreeNode { Text = LongName }, new TreeNode { Text = "Short" });
        try
        {
            tree.OnMouseMove(40, 10);
            Assert.Equal(LongName, tree.RowTooltipForTest?.Text);
            Assert.Same(tree, tree.RowTooltipForTest!.Target);

            tree.OnMouseMove(40, 30);
            Assert.Null(tree.RowTooltipForTest.Target);
        }
        finally
        {
            Tooltip.ResetWarmChainForTest();
        }
    }

    [Fact]
    public void ARowWhoseDescriptionIsCutOrHidden_OffersNameAndDescriptionOnTwoLines()
    {
        var cut = new TreeNode { Text = "Painted", Description = "Assets/Props/Crates/Materials/crate-painted.mat · Opaque" };
        var tree = Tree(width: 200, cut);
        try
        {
            tree.OnMouseMove(40, 10);
            Assert.Equal("Painted\nAssets/Props/Crates/Materials/crate-painted.mat · Opaque", tree.RowTooltipForTest?.Text);
        }
        finally
        {
            Tooltip.ResetWarmChainForTest();
        }
    }

    [Fact]
    public void AWideEnoughTree_OffersNoTooltip()
    {
        var tree = Tree(width: 1200, new TreeNode { Text = LongName, Description = "Assets/crate-painted.mat" });

        tree.OnMouseMove(40, 10);

        Assert.Null(tree.RowTooltipForTest?.Target);
    }

    [Fact]
    public void NarrowingTheTree_UnderARestingPointer_AttachesTheTooltipOnTheNextPaint()
    {
        var tree = Tree(width: 1200, new TreeNode { Text = LongName });
        try
        {
            tree.OnMouseMove(40, 10);
            Assert.Null(tree.RowTooltipForTest?.Target);

            tree.Width = 160;
            tree.ArrangeOverride(new Rectangle(0, 0, 160, 200));
            Paint(tree, 160);

            Assert.Equal(LongName, tree.RowTooltipForTest?.Text);
        }
        finally
        {
            Tooltip.ResetWarmChainForTest();
        }
    }

    [Fact]
    public void LeavingOrDisablingTheTree_DetachesTheTooltip()
    {
        var tree = Tree(width: 160, new TreeNode { Text = LongName });
        try
        {
            tree.OnMouseMove(40, 10);
            Assert.NotNull(tree.RowTooltipForTest?.Target);
            tree.OnMouseLeave();
            Assert.Null(tree.RowTooltipForTest!.Target);

            tree.OnMouseMove(40, 10);
            Assert.NotNull(tree.RowTooltipForTest.Target);
            tree.Enabled = false;
            Assert.Null(tree.RowTooltipForTest.Target);
        }
        finally
        {
            Tooltip.ResetWarmChainForTest();
        }
    }

    [Fact]
    public void WithoutAShownWindow_TheTooltipNeverAttaches()
    {
        var tree = Tree(width: 160, new TreeNode { Text = LongName });
        tree.RowTooltipWithoutWindowForTest = false;

        tree.OnMouseMove(40, 10);

        Assert.Null(tree.RowTooltipForTest);
    }

    [Fact]
    public void ATreeWithTrimmedTooltips_ShowsOnlyTheNodesOwnTooltip_OnACutRow()
    {
        // ShowsTrimmedTooltips (EP-10) and the row tooltip both answer a cut name; the opted-in tree shows one tip.
        var tree = Tree(width: 160, new TreeNode { Text = LongName, Tooltip = "refs/heads/" + LongName });
        try
        {
            tree.ShowsTrimmedTooltips = true;
            tree.OnMouseMove(40, 10);

            Assert.Null(tree.RowTooltipForTest?.Target);
            Assert.Same(tree, tree.TrimmedTooltipForTest?.Target);
            Assert.Equal("refs/heads/" + LongName, tree.TrimmedTooltipForTest!.Text);

            tree.ShowsTrimmedTooltips = false;
            tree.OnMouseMove(41, 10);

            Assert.Same(tree, tree.RowTooltipForTest?.Target);
            Assert.Equal(LongName, tree.RowTooltipForTest!.Text);
        }
        finally
        {
            Tooltip.ResetWarmChainForTest();
        }
    }

    private static TreeView Tree(int width, params TreeNode[] nodes)
    {
        Tooltip.ResetWarmChainForTest();
        var tree = new TreeView
        {
            Width = width,
            Height = 200,
            NodeHeight = 20,
            ShowBorder = false,
            RowTooltipWithoutWindowForTest = true,
        };
        tree.Nodes.AddRange(nodes);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, width, 200));
        Paint(tree, width); // the tree learns which rows it cuts by painting them
        return tree;
    }

    private static void Paint(TreeView tree, int width) =>
        tree.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, width, 200));
}
