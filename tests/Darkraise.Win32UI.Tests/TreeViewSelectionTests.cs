namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewSelectionTests
{
    public TreeViewSelectionTests() => ThemeManager.Initialize();

    private static TreeView Flat(int n, TreeSelectionMode mode, out List<TreeNode> nodes)
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 300,
            NodeHeight = 24,
            SelectionMode = mode,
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

    [Fact]
    public void Extended_CtrlClick_TogglesMembership()
    {
        var tree = Flat(5, TreeSelectionMode.Extended, out var nodes);
        tree.SelectFromClickForTest(nodes[0], ctrl: false, shift: false);
        tree.SelectFromClickForTest(nodes[2], ctrl: true, shift: false);

        Assert.Equal(2, tree.SelectedNodes.Count);
        Assert.Contains(nodes[0], tree.SelectedNodes);
        Assert.Contains(nodes[2], tree.SelectedNodes);

        tree.SelectFromClickForTest(nodes[2], ctrl: true, shift: false); // toggle off
        Assert.Single(tree.SelectedNodes);
        Assert.Contains(nodes[0], tree.SelectedNodes);
        Assert.False(nodes[2].IsSelected);
    }

    [Fact]
    public void TheSelectionIsHandedOutReadOnly_AndStaysLive()
    {
        var tree = Flat(3, TreeSelectionMode.Extended, out var nodes);
        IReadOnlyList<TreeNode>? raised = null;
        tree.SelectionChangedMulti += selected => raised = selected;
        var held = tree.SelectedNodes;

        tree.SelectFromClickForTest(nodes[1], ctrl: false, shift: false);

        Assert.True(((ICollection<TreeNode>)held).IsReadOnly);
        Assert.False(held is List<TreeNode>);
        Assert.NotNull(raised);
        Assert.True(((ICollection<TreeNode>)raised).IsReadOnly);
        Assert.Equal(new[] { nodes[1] }, held); // the reference taken before the change sees it
    }

    /// <summary>
    /// The press path takes its modifiers from its ARGUMENTS, not from the process-wide Win32 key-state
    /// table.
    ///
    /// <para>
    /// <b>Why that is worth a test.</b> <c>GetKeyState</c> answers for the whole process and is set by
    /// real input from ANY process, so a headless test clicking one row saw TWO selected whenever
    /// something on the machine had Ctrl latched. That is not a hypothetical: darkfoto's GuiVerify
    /// harness holds Ctrl through <c>SendInput</c> and releases it in a <c>finally</c> that an abnormal
    /// exit skips, and darkfoto serialised its whole app suite around the collision before this seam
    /// existed.
    /// </para>
    ///
    /// <para>
    /// <b>What <see cref="TreeView.SelectFromClickForTest"/> above cannot prove.</b> It enters BELOW the
    /// key-state read, so it passes identically whether or not the real handler consults the keyboard.
    /// These two press through <see cref="TreeView.PressNode"/>, which is the path a real click takes.
    /// </para>
    /// </summary>
    [Fact]
    public void Press_TakesItsModifiersFromTheCaller_NotTheKeyboard()
    {
        var tree = Flat(5, TreeSelectionMode.Extended, out var nodes);

        // Row i spans y in [i*24, (i+1)*24); x=150 clears the chevron column and there are no checkboxes.
        tree.PressNode(MouseButton.Left, 150, 12, ctrl: false, shift: false);
        tree.PressNode(MouseButton.Left, 150, 60, ctrl: true, shift: false);

        Assert.Equal(2, tree.SelectedNodes.Count);
        Assert.Contains(nodes[0], tree.SelectedNodes);
        Assert.Contains(nodes[2], tree.SelectedNodes);

        // The arm that went red under a latched Ctrl: a plain click must REPLACE, whatever the machine's
        // keyboard happens to be holding while this test runs.
        tree.PressNode(MouseButton.Left, 150, 84, ctrl: false, shift: false);

        Assert.Same(nodes[3], Assert.Single(tree.SelectedNodes));
    }

    [Fact]
    public void NodeClicked_IsRaisedEvenForTheRowThatIsAlreadySelected()
    {
        var tree = Flat(3, TreeSelectionMode.One, out var nodes);
        var clicked = new List<TreeNode>();
        int selectionChanges = 0;
        tree.NodeClicked += clicked.Add;
        tree.SelectionChanged += _ => selectionChanges++;

        tree.PressNode(MouseButton.Left, 150, 36, ctrl: false, shift: false);
        tree.PressNode(MouseButton.Left, 150, 36, ctrl: false, shift: false);

        Assert.Equal([nodes[1], nodes[1]], clicked);
        Assert.Equal(1, selectionChanges);
    }

    [Fact]
    public void NodeClicked_IsNotRaisedForARightPress()
    {
        var tree = Flat(3, TreeSelectionMode.One, out _);
        int clicks = 0;
        tree.NodeClicked += _ => clicks++;

        tree.PressNode(MouseButton.Right, 150, 36, ctrl: false, shift: false);

        Assert.Equal(0, clicks);
    }

    [Fact]
    public void Press_ShiftRangesFromTheAnchor_ThroughTheRealClickPath()
    {
        var tree = Flat(5, TreeSelectionMode.Extended, out var nodes);

        tree.PressNode(MouseButton.Left, 150, 36, ctrl: false, shift: false); // anchor at row 1
        tree.PressNode(MouseButton.Left, 150, 84, ctrl: false, shift: true); // range 1..3

        Assert.Equal(3, tree.SelectedNodes.Count);
        Assert.Contains(nodes[1], tree.SelectedNodes);
        Assert.Contains(nodes[2], tree.SelectedNodes);
        Assert.Contains(nodes[3], tree.SelectedNodes);
    }

    [Fact]
    public void Extended_ShiftClick_SelectsRange()
    {
        var tree = Flat(5, TreeSelectionMode.Extended, out var nodes);
        tree.SelectFromClickForTest(nodes[1], ctrl: false, shift: false); // anchor
        tree.SelectFromClickForTest(nodes[3], ctrl: false, shift: true); // range 1..3

        Assert.Equal(3, tree.SelectedNodes.Count);
        Assert.Contains(nodes[1], tree.SelectedNodes);
        Assert.Contains(nodes[2], tree.SelectedNodes);
        Assert.Contains(nodes[3], tree.SelectedNodes);
        Assert.Same(nodes[3], tree.SelectedNode);
    }

    [Fact]
    public void CtrlA_SelectsAllVisible()
    {
        var tree = Flat(4, TreeSelectionMode.Extended, out var nodes);
        tree.HandleKeyForTest(0x41, ctrl: true, shift: false);

        Assert.Equal(4, tree.SelectedNodes.Count);
        Assert.All(nodes, n => Assert.True(n.IsSelected));
    }

    [Fact]
    public void ShiftArrow_ExtendsSelection()
    {
        var tree = Flat(5, TreeSelectionMode.Extended, out var nodes);
        tree.SelectFromClickForTest(nodes[1], ctrl: false, shift: false); // anchor at 1
        tree.HandleKeyForTest(0x28, ctrl: false, shift: true); // Shift+Down → 1..2

        Assert.Equal(2, tree.SelectedNodes.Count);
        Assert.Contains(nodes[1], tree.SelectedNodes);
        Assert.Contains(nodes[2], tree.SelectedNodes);
    }

    [Fact]
    public void Single_IgnoresModifiers()
    {
        var tree = Flat(5, TreeSelectionMode.One, out var nodes);
        tree.SelectFromClickForTest(nodes[0], ctrl: false, shift: false);
        tree.SelectFromClickForTest(nodes[2], ctrl: true, shift: false); // ctrl ignored

        Assert.Single(tree.SelectedNodes);
        Assert.Same(nodes[2], tree.SelectedNode);

        tree.HandleKeyForTest(0x41, ctrl: true, shift: false); // Ctrl+A no-op in Single
        Assert.Single(tree.SelectedNodes);
    }

    [Fact]
    public void SelectedNode_StaysInSync_WithSet()
    {
        var tree = Flat(5, TreeSelectionMode.Extended, out var nodes);
        tree.SelectFromClickForTest(nodes[0], ctrl: false, shift: false);
        tree.SelectFromClickForTest(nodes[1], ctrl: true, shift: false); // n0, n1

        tree.SelectedNode = nodes[3]; // setting the primary collapses to a single selection

        Assert.Single(tree.SelectedNodes);
        Assert.Same(nodes[3], tree.SelectedNode);
        Assert.Contains(nodes[3], tree.SelectedNodes);
        Assert.False(nodes[0].IsSelected);
    }

    [Fact]
    public void SelectionChangedMulti_Fires_OnExtendedChange()
    {
        var tree = Flat(5, TreeSelectionMode.Extended, out var nodes);
        int count = 0;
        tree.SelectionChangedMulti += _ => count++;
        tree.SelectFromClickForTest(nodes[0], ctrl: false, shift: false);
        tree.SelectFromClickForTest(nodes[2], ctrl: true, shift: false);

        Assert.True(count >= 2);
    }

    [Fact]
    public void RightClick_SelectsNode_AndInvokesContextMenuHook()
    {
        var tree = Flat(4, TreeSelectionMode.One, out var nodes);
        TreeNode? menuFor = null;
        tree.NodeContextMenu = n =>
        {
            menuFor = n;
            return null; // no menu to show (headless), but the hook still runs
        };

        // Row 1 center: NodeHeight 24, no border on a 200x300 tree → y = 24 + 12 = 36.
        tree.OnMouseDown(MouseButton.Right, 40, 36);

        Assert.Same(nodes[1], tree.SelectedNode);
        Assert.Same(nodes[1], menuFor);
        Assert.Same(nodes[1], tree.LastContextNodeForTest);
    }

    [Fact]
    public void RightClick_OverMultiSelection_KeepsSelection()
    {
        var tree = Flat(4, TreeSelectionMode.Extended, out var nodes);
        tree.SelectFromClickForTest(nodes[0], ctrl: false, shift: false);
        tree.SelectFromClickForTest(nodes[1], ctrl: true, shift: false); // {0,1}

        tree.OnMouseDown(MouseButton.Right, 40, 12); // right-click row 0 (inside the selection)

        Assert.Equal(2, tree.SelectedNodes.Count); // selection preserved
    }

    // ── SelectionStyle: current-node cue variants (T-4.8) ──

    private const int StyleW = 200;
    private const int StyleH = 200;
    private const int StyleNodeH = 24;

    private static TreeView StyledTree(TreeSelectionStyle style, out TreeNode selected)
    {
        var tree = new TreeView
        {
            Width = StyleW,
            Height = StyleH,
            NodeHeight = StyleNodeH,
            SelectionStyle = style,
        };
        var a = new TreeNode { Text = "Alpha" };
        var b = new TreeNode { Text = "Beta" };
        tree.Nodes.Add(a);
        tree.Nodes.Add(b);
        tree.RefreshNodes();
        tree.SelectedNode = b;
        selected = b;
        tree.IsVisualNode = true;
        tree.IsFocused = true;
        tree.IsFocusVisible = true; // keyboard focus: the current-node cue shows only then
        tree.ArrangeOverride(new Rectangle(0, 0, StyleW, StyleH));
        return tree;
    }

    private static RecordingDrawingContext Render(Control c)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(c, ctx, StyleW, StyleH);
        return ctx;
    }

    [Fact]
    public void Outlined_IsDefault()
    {
        var tree = new TreeView();
        Assert.Equal(TreeSelectionStyle.Outlined, tree.SelectionStyle);
    }

    [Fact]
    public void Outlined_PaintsFill_AndBorderFocusOutline()
    {
        var tree = StyledTree(TreeSelectionStyle.Outlined, out _);
        var ctx = Render(tree);

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.BorderFocus && r.Thickness == 1f);
        // BorderFocus and Primary.Base share the same RGB (differ only in alpha under this theme), so
        // this must check the FILL op specifically — a bare color match would also catch the outline.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Primary.Base);
    }

    [Fact]
    public void Filled_PaintsFill_ButNoOutlineStroke()
    {
        var tree = StyledTree(TreeSelectionStyle.Filled, out _);
        var ctx = Render(tree);

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.BorderFocus && r.H == StyleNodeH);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Primary.Base);
    }

    [Fact]
    public void LeftIndicator_PaintsFill_PlusPrimaryBarAtLeftEdge_NoOutline()
    {
        var tree = StyledTree(TreeSelectionStyle.LeftIndicator, out _);
        var ctx = Render(tree);

        var tokens = ThemeManager.Current;
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        var bar = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Primary.Base);

        Assert.Equal(fill.X, bar.X); // the bar sits at the pill's own left edge (contentArea.X)
        Assert.True(bar.W < fill.W, "the indicator bar must be much narrower than the full-width pill");
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.BorderFocus && r.H == StyleNodeH);
    }

    [Fact]
    public void LeftIndicator_Bar_OnlyOnPrimaryNode_NotOtherSelectedMembers()
    {
        // Multi-select: the fill paints on every selected row, but the current-node bar (like the
        // outline it replaces) marks only the primary/current node — data.md's "current ≠ selected".
        var tree = new TreeView
        {
            Width = StyleW,
            Height = StyleH,
            NodeHeight = StyleNodeH,
            SelectionMode = TreeSelectionMode.Extended,
            SelectionStyle = TreeSelectionStyle.LeftIndicator,
        };
        var a = new TreeNode { Text = "Alpha" };
        var b = new TreeNode { Text = "Beta" };
        tree.Nodes.Add(a);
        tree.Nodes.Add(b);
        tree.RefreshNodes();
        tree.SelectFromClickForTest(a, ctrl: false, shift: false);
        tree.SelectFromClickForTest(b, ctrl: true, shift: false); // a, b both selected; b is primary
        tree.IsVisualNode = true;
        tree.IsFocused = true;
        tree.IsFocusVisible = true; // keyboard focus: the current-node cue shows only then
        tree.ArrangeOverride(new Rectangle(0, 0, StyleW, StyleH));

        var ctx = Render(tree);
        var tokens = ThemeManager.Current;

        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill));
        Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Primary.Base);
    }

    [Fact]
    public void Unfocused_NoCue_ForAnyStyle()
    {
        var tree = StyledTree(TreeSelectionStyle.LeftIndicator, out _);
        tree.IsFocused = false;
        tree.IsFocusVisible = false;
        var ctx = Render(tree);

        var tokens = ThemeManager.Current;
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Primary.Base);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.BorderFocus && r.H == StyleNodeH);
    }

    // ── SelectionVariant: recolours the fill + current-node cue via the shared 14% recipe (T-4.9) ──

    [Fact]
    public void SelectionVariant_DefaultsToDefault()
    {
        var tree = new TreeView();
        Assert.Equal(SemanticVariant.Default, tree.SelectionVariant);
    }

    [Theory]
    [InlineData(SemanticVariant.Accent)]
    [InlineData(SemanticVariant.Destructive)]
    [InlineData(SemanticVariant.Warning)]
    [InlineData(SemanticVariant.Success)]
    [InlineData(SemanticVariant.Info)]
    public void Variant_RecoloursFill_ToSelectionFillForItsColorSet(SemanticVariant variant)
    {
        var tree = StyledTree(TreeSelectionStyle.Outlined, out _);
        tree.SelectionVariant = variant;
        var ctx = Render(tree);

        var tokens = ThemeManager.Current;
        var expected = ThemeTokens.SelectionFillFor(variant.Colors(tokens)!);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == expected);
    }

    [Fact]
    public void Default_KeepsPlainSelectionFill_ByteIdentical()
    {
        var tree = StyledTree(TreeSelectionStyle.Outlined, out _);
        Assert.Equal(SemanticVariant.Default, tree.SelectionVariant);
        var ctx = Render(tree);

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
    }

    [Theory]
    [InlineData(SemanticVariant.Accent)]
    [InlineData(SemanticVariant.Destructive)]
    [InlineData(SemanticVariant.Warning)]
    [InlineData(SemanticVariant.Success)]
    [InlineData(SemanticVariant.Info)]
    public void Variant_Outlined_TintsStroke_ToColorSetBase(SemanticVariant variant)
    {
        var tree = StyledTree(TreeSelectionStyle.Outlined, out _);
        tree.SelectionVariant = variant;
        var ctx = Render(tree);

        var tokens = ThemeManager.Current;
        var expected = variant.Colors(tokens)!.Base;
        // Accent's ColorSet IS Primary, so its Base legitimately equals BorderFocus (== Primary.Base) —
        // only non-Accent variants prove the outline actually moved off the neutral token.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == expected && r.Thickness == 1f);
        if (variant != SemanticVariant.Accent)
            Assert.DoesNotContain(
                ctx.Rects,
                r => r.Op == "DrawRoundedRect" && r.Color == tokens.BorderFocus && r.H == StyleNodeH
            );
    }

    [Theory]
    [InlineData(SemanticVariant.Accent)]
    [InlineData(SemanticVariant.Destructive)]
    [InlineData(SemanticVariant.Warning)]
    [InlineData(SemanticVariant.Success)]
    [InlineData(SemanticVariant.Info)]
    public void Variant_LeftIndicator_TintsBar_ToColorSetBase(SemanticVariant variant)
    {
        var tree = StyledTree(TreeSelectionStyle.LeftIndicator, out _);
        tree.SelectionVariant = variant;
        var ctx = Render(tree);

        var tokens = ThemeManager.Current;
        var expected = variant.Colors(tokens)!.Base;
        var fill = Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.Color == ThemeTokens.SelectionFillFor(variant.Colors(tokens)!)
        );
        var bar = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == expected);
        Assert.True(bar.W < fill.W, "the indicator bar must be much narrower than the full-width pill");
    }

    [Fact]
    public void Custom_BehavesLikeDefault_NoRecolour()
    {
        var tree = StyledTree(TreeSelectionStyle.Outlined, out _);
        tree.SelectionVariant = SemanticVariant.Custom;
        var ctx = Render(tree);

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.BorderFocus && r.H == StyleNodeH);
    }
}
