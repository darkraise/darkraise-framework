namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewCheckboxTests
{
    public TreeViewCheckboxTests() => ThemeManager.Initialize();

    private const int W = 220;
    private const int H = 200;
    private const int NodeH = 24;

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    // A checkbox-enabled tree: one expanded root with `childCount` leaf children.
    private static TreeView TreeWithChildren(int childCount, out TreeNode root, out List<TreeNode> children)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
            ShowCheckBoxes = true,
        };
        root = new TreeNode { Text = "Root", IsExpanded = true };
        children = [];
        for (int i = 0; i < childCount; i++)
        {
            var c = new TreeNode { Text = $"Child{i}" };
            root.Children.Add(c);
            children.Add(c);
        }
        tree.Nodes.Add(root);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));
        return tree;
    }

    private static RecordingDrawingContext Render(Control c)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(c, ctx, W, H);
        return ctx;
    }

    [Fact]
    public void CheckboxClick_TogglesCheck_WithoutChangingSelection()
    {
        var tree = TreeWithChildren(2, out var root, out var children);
        tree.SelectedNode = root; // highlight the root row

        // Child0 is row 1 (level 1 → indent 20). Checkbox column local-x = 20 + 16 + 4 = 40..56; row center y = 36.
        tree.OnMouseDown(MouseButton.Left, 48, 36);

        Assert.True(children[0].IsChecked);
        Assert.Equal(TreeNodeCheckState.Indeterminate, root.CheckState); // one of two children checked
        Assert.Same(root, tree.SelectedNode); // highlight selection untouched
        Assert.False(children[0].IsSelected); // checking did not select the row
    }

    [Fact]
    public void RecursiveCheck_ChecksAllDescendants_AndPopulatesCheckedNodes()
    {
        var tree = TreeWithChildren(3, out var root, out var children);
        tree.SetChecked(root, true);

        Assert.Equal(TreeNodeCheckState.Checked, root.CheckState);
        Assert.All(children, c => Assert.True(c.IsChecked));

        var checkedNodes = tree.CheckedNodes;
        Assert.Equal(4, checkedNodes.Count); // root + 3 children
        Assert.Contains(root, checkedNodes);
    }

    [Fact]
    public void PartialChildren_MakeParentIndeterminate()
    {
        var tree = TreeWithChildren(2, out var root, out var children);
        tree.SetChecked(children[0], true);

        Assert.Equal(TreeNodeCheckState.Checked, children[0].CheckState);
        Assert.Equal(TreeNodeCheckState.Unchecked, children[1].CheckState);
        Assert.Equal(TreeNodeCheckState.Indeterminate, root.CheckState);
        Assert.DoesNotContain(root, tree.CheckedNodes); // indeterminate is not "checked"
    }

    [Fact]
    public void UncheckParent_ClearsSubtree()
    {
        var tree = TreeWithChildren(2, out var root, out var children);
        tree.SetChecked(root, true);
        tree.SetChecked(root, false);

        Assert.Equal(TreeNodeCheckState.Unchecked, root.CheckState);
        Assert.All(children, c => Assert.False(c.IsChecked));
        Assert.Empty(tree.CheckedNodes);
    }

    [Fact]
    public void TogglingIndeterminateParent_ChecksWholeSubtree()
    {
        var tree = TreeWithChildren(2, out var root, out var children);
        tree.SetChecked(children[0], true); // root → Indeterminate
        Assert.Equal(TreeNodeCheckState.Indeterminate, root.CheckState);

        tree.ToggleCheckForTest(root); // indeterminate → fully checked

        Assert.Equal(TreeNodeCheckState.Checked, root.CheckState);
        Assert.All(children, c => Assert.True(c.IsChecked));
    }

    [Fact]
    public void Space_TogglesHighlightedNodeCheckbox()
    {
        var tree = TreeWithChildren(2, out _, out var children);
        tree.SelectedNode = children[0];

        tree.HandleKeyForTest(0x20, ctrl: false, shift: false); // VK_SPACE
        Assert.True(children[0].IsChecked);

        tree.HandleKeyForTest(0x20, ctrl: false, shift: false);
        Assert.False(children[0].IsChecked);
    }

    [Fact]
    public void NodeCheckStateChanged_FiresForEachChangedNode()
    {
        var tree = TreeWithChildren(2, out var root, out var children);
        var changed = new List<TreeNode>();
        tree.NodeCheckStateChanged += changed.Add;

        tree.SetChecked(root, true); // root + both children change

        Assert.Equal(3, changed.Count);
        Assert.Contains(root, changed);
        Assert.Contains(children[0], changed);
        Assert.Contains(children[1], changed);
    }

    [Fact]
    public void NonCheckableNode_IgnoresCheckClick()
    {
        var tree = TreeWithChildren(2, out var root, out var children);
        children[0].IsCheckable = false;

        tree.OnMouseDown(MouseButton.Left, 48, 36); // child0's checkbox column

        Assert.False(children[0].IsChecked);
        Assert.Same(children[0], tree.SelectedNode); // falls through to a normal row selection
    }

    [Fact]
    public void Checked_Node_PaintsPrimaryGlyph()
    {
        var tree = TreeWithChildren(1, out var root, out _);
        tree.SetChecked(root, true);
        var ctx = Render(tree);

        var primary = ThemeManager.Current.Primary.Base;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 16 && r.H == 16 && SameRgb(r.Color, primary));
    }

    [Fact]
    public void CheckBoxes_Off_PaintsNoGlyph_And_ShiftsLabelWhenOn()
    {
        var off = Leaf(showCheckBoxes: false);
        var on = Leaf(showCheckBoxes: true);
        var offCtx = Render(off);
        var onCtx = Render(on);

        // No 16x16 checkbox glyph when off; an unchecked glyph (bordered box) appears when on.
        Assert.DoesNotContain(
            offCtx.Rects,
            r => (r.Op == "FillRoundedRectWithBorder" || r.Op == "FillRoundedRect") && r.W == 16 && r.H == 16
        );
        Assert.Contains(onCtx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.W == 16 && r.H == 16);

        // The label shifts right to make room for the checkbox column.
        var offX = Assert.Single(offCtx.Texts, t => t.Text == "Alpha").X;
        var onX = Assert.Single(onCtx.Texts, t => t.Text == "Alpha").X;
        Assert.True(onX > offX, $"label should shift right with checkboxes (off {offX}, on {onX})");
    }

    private static TreeView Leaf(bool showCheckBoxes)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
            ShowCheckBoxes = showCheckBoxes,
        };
        tree.Nodes.Add(new TreeNode { Text = "Alpha" });
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));
        return tree;
    }

    // ── Size ramp (ControlSize) ──
    // Geometry reference, same as CheckboxClick_TogglesCheck_WithoutChangingSelection documents:
    // a level-1 node indents 20, the arrow area is 16 and the lead gap 4, so the box column starts
    // at x = 40. At Md it is 16 wide (40..56); a wider ramp step must widen that span.

    [Fact]
    public void CheckBoxSize_DefaultsToMd_ReproducingThePreRampColumn()
    {
        var tree = TreeWithChildren(2, out _, out var children);

        Assert.Equal(ControlSize.Md, tree.CheckBoxSize);

        tree.OnMouseDown(MouseButton.Left, 57, 36); // one past the 16px box's right edge
        Assert.False(children[0].IsChecked);

        tree.OnMouseDown(MouseButton.Left, 48, 36); // inside it
        Assert.True(children[0].IsChecked);
    }

    [Fact]
    public void CheckBoxSize_Lg_WidensTheBoxAndItsHitArea()
    {
        var tree = TreeWithChildren(2, out _, out var children);
        tree.CheckBoxSize = ControlSize.Lg;

        // Md's box ended at 56, so this x misses there and must hit once the ramp widens the box.
        tree.OnMouseDown(MouseButton.Left, 57, 36);

        Assert.True(children[0].IsChecked);
    }

    [Fact]
    public void CheckBoxSize_Lg_ShiftsNodeContentRight()
    {
        var md = TreeWithChildren(1, out _, out _);
        var lg = TreeWithChildren(1, out _, out _);
        lg.CheckBoxSize = ControlSize.Lg;

        float mdX = Assert.Single(Render(md).Texts, t => t.Text == "Child0").X;
        float lgX = Assert.Single(Render(lg).Texts, t => t.Text == "Child0").X;

        // A bigger box AND its bigger gap both push the content column right.
        Assert.True(lgX > mdX, $"expected the Lg content column right of Md's, got {lgX} vs {mdX}");
    }

    [Fact]
    public void CheckBoxSize_Sm_NarrowsTheBox()
    {
        var tree = TreeWithChildren(2, out _, out var children);
        tree.CheckBoxSize = ControlSize.Sm;

        tree.OnMouseDown(MouseButton.Left, 55, 36); // inside Md's box, past Sm's narrower one

        Assert.False(children[0].IsChecked);
    }


    // ── ContentIndent ──
    // A leading inset for the whole row column stack. Paint and hit-testing must move together: the
    // row's background still spans the full width (so a flush, edge-to-edge tree keeps full-bleed
    // hover), only the glyphs and label start further in.

    [Fact]
    public void ContentIndent_DefaultsToZero_LeavingGeometryUnchanged()
    {
        var tree = TreeWithChildren(2, out _, out var children);

        Assert.Equal(0, tree.ContentIndent);

        tree.OnMouseDown(MouseButton.Left, 48, 36); // child0's checkbox at the un-inset column
        Assert.True(children[0].IsChecked);
    }

    [Fact]
    public void ContentIndent_ShiftsTheCheckboxHitArea()
    {
        var tree = TreeWithChildren(2, out _, out var children);
        tree.ContentIndent = 12;

        tree.OnMouseDown(MouseButton.Left, 48, 36); // where the box used to be
        Assert.False(children[0].IsChecked);

        tree.OnMouseDown(MouseButton.Left, 60, 36); // where it is now
        Assert.True(children[0].IsChecked);
    }

    [Fact]
    public void ContentIndent_ShiftsTheExpanderHitArea()
    {
        var tree = TreeWithChildren(2, out var root, out _);
        tree.ContentIndent = 12;
        Assert.True(root.IsExpanded);

        tree.OnMouseDown(MouseButton.Left, 4, 12); // the un-inset chevron column, now empty
        Assert.True(root.IsExpanded);

        tree.OnMouseDown(MouseButton.Left, 16, 12); // the chevron's new column
        Assert.False(root.IsExpanded);
    }

    [Fact]
    public void ContentIndent_ShiftsPaintedContentByTheSameAmount()
    {
        var plain = TreeWithChildren(1, out _, out _);
        var inset = TreeWithChildren(1, out _, out _);
        inset.ContentIndent = 12;

        float plainX = Assert.Single(Render(plain).Texts, t => t.Text == "Child0").X;
        float insetX = Assert.Single(Render(inset).Texts, t => t.Text == "Child0").X;

        Assert.Equal(12f, insetX - plainX);
    }

}
