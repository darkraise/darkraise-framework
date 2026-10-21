namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewRenderTests
{
    public TreeViewRenderTests() => ThemeManager.Initialize();

    private const int W = 220;
    private const int H = 200;
    private const int NodeH = 24;

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    private static RecordingDrawingContext Render(Control c) => RenderInternal(c);

    private static RecordingDrawingContext RenderInternal(Control c)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(c, ctx, W, H);
        return ctx;
    }

    private static TreeView Tree(bool focused, out TreeNode selected, Action<TreeView>? configure = null)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
        };
        var a = new TreeNode { Text = "Alpha" };
        var b = new TreeNode { Text = "Beta" };
        var c = new TreeNode { Text = "Gamma" };
        tree.Nodes.Add(a);
        tree.Nodes.Add(b);
        tree.Nodes.Add(c);
        configure?.Invoke(tree);
        tree.RefreshNodes();
        tree.SelectedNode = b;
        selected = b;
        tree.IsVisualNode = true;
        tree.IsFocused = focused;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));
        return tree;
    }

    [Fact]
    public void Selected_Focused_UsesSelectionFill()
    {
        var tree = Tree(focused: true, out _);
        var ctx = Render(tree);

        var expected = ThemeManager.Current.SelectionFill;
        // Row fills are rounded (matching the cursor outline) — never a square FillRectangle.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, expected));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, expected));
    }

    [Fact]
    public void Selected_Unfocused_KeepsSelectionFill()
    {
        // Deliberate visible change: TreeView no longer drops the accent when unfocused — the constant
        // SelectionFill paints regardless of focus (only the current-node cursor outline is focus-gated).
        var tree = Tree(focused: false, out _);
        var ctx = Render(tree);

        var expected = ThemeManager.Current.SelectionFill;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, expected));
    }

    [Fact]
    public void Hover_Fill_IsRounded_NotSquare()
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
        };
        tree.Nodes.Add(new TreeNode { Text = "Alpha" });
        tree.Nodes.Add(new TreeNode { Text = "Beta" });
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));

        tree.OnMouseMove(40, NodeH + NodeH / 2); // hover row 1 (no selection)
        var ctx = Render(tree);

        var surface2 = ThemeManager.Current.Surface2;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, surface2));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, surface2));
    }

    [Fact]
    public void SelectionFill_And_CursorOutline_ShareBounds()
    {
        // The rounded fill underlies the 1px cursor outline exactly, so no square corners poke out
        // behind the selection emphasis.
        var tree = Tree(focused: true, out _);
        tree.IsFocusVisible = true;
        var ctx = Render(tree);

        // Exact Color equality (not SameRgb) — SelectionFill and BorderFocus share Primary.Base's RGB,
        // differing only in alpha, and the focused control's own accent-colored chrome (full alpha)
        // would otherwise collide with an RGB-only match.
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.SelectionFill);
        var outline = Assert.Single(
            ctx.Rects,
            r => r.Op == "DrawRoundedRect" && r.Color == ThemeManager.Current.BorderFocus && r.Thickness == 1f && r.H == NodeH
        );
        Assert.Equal(fill.X, outline.X);
        Assert.Equal(fill.Y, outline.Y);
        Assert.Equal(fill.W, outline.W);
        Assert.Equal(fill.H, outline.H);
    }

    [Fact]
    public void SelectedText_NotInverted()
    {
        var tree = Tree(focused: true, out var selected);
        var ctx = Render(tree);

        var fg = ThemeManager.Current.Foreground;
        var inverted = ThemeManager.Current.Primary.Foreground;
        var label = Assert.Single(ctx.Texts, t => t.Text == selected.Text);
        Assert.True(SameRgb(label.Color, fg), "selected label should use the normal foreground");
        Assert.False(
            SameRgb(label.Color, inverted) && !SameRgb(fg, inverted),
            "selected label must not invert to Primary.Foreground"
        );
    }

    [Fact]
    public void KeyboardFocused_CursorOutline_IsDrawn()
    {
        var tree = Tree(focused: true, out _);
        tree.IsFocusVisible = true;
        var ctx = Render(tree);

        var focus = ThemeManager.Current.BorderFocus;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, focus) && r.Thickness == 1f);
    }

    [Fact]
    public void MouseFocus_DrawsNoCursorOutline()
    {
        var tree = Tree(focused: true, out _); // IsFocused only — pointer-style focus
        var ctx = Render(tree);

        var focus = ThemeManager.Current.BorderFocus;
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, focus) && r.Thickness == 1f);
    }

    [Fact]
    public void AnArrowKey_AfterMouseFocus_ShowsTheCursorOutline()
    {
        var tree = Tree(focused: true, out _);

        tree.OnKeyDown(0x28); // VK_DOWN
        var ctx = Render(tree);

        Assert.True(tree.IsFocusVisible);
        var focus = ThemeManager.Current.BorderFocus;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, focus) && r.Thickness == 1f);
    }

    [Fact]
    public void Unfocused_NoCursorOutline()
    {
        var tree = Tree(focused: false, out _);
        var ctx = Render(tree);

        var focus = ThemeManager.Current.BorderFocus;
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, focus) && r.Thickness == 1f);
    }

    [Fact]
    public void Unfocused_CueOptOut_DrawsNoOutline()
    {
        // ShowCurrentNodeCueUnfocused defaults to false — every existing TreeView consumer keeps
        // today's behaviour (mirrors Unfocused_NoCursorOutline above; kept separate so the opt-in pair
        // reads as one self-contained proof of the toggle).
        var tree = Tree(focused: false, out _, t => t.ShowCurrentNodeCueUnfocused = false);
        var ctx = Render(tree);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Thickness == 1f);
    }

    [Fact]
    public void Unfocused_CueOptIn_DrawsDeemphasisedOutline()
    {
        var tree = Tree(focused: false, out _, t => t.ShowCurrentNodeCueUnfocused = true);
        var ctx = Render(tree);

        var border = ThemeManager.Current.Border;
        var focus = ThemeManager.Current.BorderFocus;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, border) && r.Thickness == 1f);
        // De-emphasised means Border, not the full-strength focus colour.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, focus) && r.Thickness == 1f);
    }

    [Fact]
    public void Focused_CueOptIn_StaysFullStrength()
    {
        // Opting in must not change the FOCUSED render — still BorderFocus, not the de-emphasised Border.
        var tree = Tree(focused: true, out _, t => t.ShowCurrentNodeCueUnfocused = true);
        tree.IsFocusVisible = true;
        var ctx = Render(tree);

        var focus = ThemeManager.Current.BorderFocus;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, focus) && r.Thickness == 1f);
    }

    [Fact]
    public void Border_RespectsThemeRadius_WhenShown()
    {
        var tree = new TreeView { Width = W, Height = H };
        tree.IsVisualNode = true;
        var style = tree.CurrentBoxStyle;

        Assert.True(style.Radius.HasRounding);
        // D-27 (data.md): "Frame: 1px Border, RadiusLg".
        Assert.Equal(ThemeManager.Current.RadiusLg, style.Radius.TopLeft);
    }

    [Fact]
    public void Border_NoRadius_WhenFlush()
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            ShowBorder = false,
        };
        tree.IsVisualNode = true;
        Assert.False(tree.CurrentBoxStyle.Radius.HasRounding);
    }

    [Fact]
    public void Content_ClippedToRoundedInnerRect_WhenBordered()
    {
        var tree = Tree(focused: false, out _);
        var ctx = Render(tree);

        float innerRadius = Math.Max(ThemeManager.Current.RadiusLg - 1f, 0f);
        Assert.Contains(ctx.RoundedClips, c => Math.Abs(c.Radius - innerRadius) < 0.01f);
    }

    // ── Structured content (Task 3) ──

    private static TreeView ContentLeaf(string text, Action<TreeNode>? configure)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
        };
        var n = new TreeNode { Text = text };
        configure?.Invoke(n);
        tree.Nodes.Add(n);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));
        return tree;
    }

    [Fact]
    public void Node_WithIcon_StrokesGlyph()
    {
        var tree = ContentLeaf("Alpha", n => n.Icon = IconKind.Folder);
        Assert.Contains(Render(tree).Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Node_WithIcon_ShiftsLabelRight()
    {
        var withIcon = ContentLeaf("Alpha", n => n.Icon = IconKind.Folder);
        var without = ContentLeaf("Alpha", null);
        var x1 = Assert.Single(Render(withIcon).Texts, t => t.Text == "Alpha").X;
        var x2 = Assert.Single(Render(without).Texts, t => t.Text == "Alpha").X;
        Assert.True(x1 > x2, $"icon node label X {x1} should be right of plain label X {x2}");
    }

    [Fact]
    public void Node_Decoration_Badge_DrawsRightAligned()
    {
        var tree = ContentLeaf("Alpha", n => n.TrailingDecorations.Add(TreeDecoration.Badge("M", SemanticVariant.Warning)));
        var ctx = Render(tree);

        var warn = ThemeManager.Current.Warning.Base;
        var pill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, warn));
        // Badge sits in the right half of the row.
        Assert.True(pill.X > W / 2, $"badge X {pill.X} should be right-aligned");
        Assert.Contains(ctx.Texts, t => t.Text == "M");
    }

    [Fact]
    public void Node_PaintContent_TakesPrecedenceOverStructured()
    {
        var sentinel = Color.FromArgb(255, 1, 2, 3);
        var tree = ContentLeaf(
            "Alpha",
            n =>
            {
                n.Icon = IconKind.Folder; // would stroke a glyph if structured ran
                n.PaintContent = (c, cx) => c.FillRectangle(cx.Bounds.X, cx.Bounds.Y, 10, 10, sentinel);
            }
        );
        var ctx = Render(tree);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, sentinel));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath"); // structured icon suppressed
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "Alpha"); // structured label suppressed
    }

    // ── Indent guides (Task 4) ──

    private static TreeView Nested(bool guides)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
            IndentSize = 20,
            ShowIndentGuides = guides,
        };
        var grandchild = new TreeNode { Text = "Grandchild" };
        var child = new TreeNode { Text = "Child", IsExpanded = true };
        child.Children.Add(grandchild);
        var root = new TreeNode { Text = "Root", IsExpanded = true };
        root.Children.Add(child);
        tree.Nodes.Add(root);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));
        return tree;
    }

    [Fact]
    public void IndentGuides_DrawnPerLevel_WhenEnabled()
    {
        var ctx = Render(Nested(guides: true));
        var border = ThemeManager.Current.Border;
        // Border X = 1. Guides at x = 1 + d*20 + 8 → depth 0 = 9, depth 1 = 29, each snapped to the
        // pixel centre: a 1px stroke on the integer itself straddles two pixel columns at half
        // coverage and draws the rail as a soft 2px line.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.W == 0 && r.X == 9.5f && SameRgb(r.Color, border));
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.W == 0 && r.X == 29.5f && SameRgb(r.Color, border));
    }

    /// <summary>Every guide sits on a half-pixel, whatever the indent works out to — the property the
    /// crispness depends on, rather than the two coordinates the case above happens to produce.</summary>
    [Fact]
    public void IndentGuides_SitOnPixelCentres()
    {
        var ctx = Render(Nested(guides: true));

        var guides = ctx.Rects.Where(r => r.Op == "DrawLine" && r.W == 0).ToList();
        Assert.NotEmpty(guides);
        Assert.All(guides, r => Assert.Equal(0.5f, r.X - MathF.Floor(r.X)));
    }

    [Fact]
    public void IndentGuides_Absent_WhenDisabled()
    {
        var ctx = Render(Nested(guides: false));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.W == 0);
    }

    [Fact]
    public void HoverAction_Click_InvokesCallback()
    {
        bool clicked = false;
        var tree = ContentLeaf(
            "Alpha",
            n => n.Actions.Add(new TreeNodeAction { Icon = IconKind.Folder, OnClick = _ => clicked = true })
        );
        int chipX = W - 12; // inside the right-edge action chip
        int rowY = NodeH / 2; // first row
        tree.OnMouseMove(chipX, rowY); // hover so the action paints
        Render(tree); // populates the action hit zones
        tree.OnMouseDown(MouseButton.Left, chipX, rowY);

        Assert.True(clicked);
    }

    [Fact]
    public void GlobalItemTemplate_UsedWhenNoPerNodePaint()
    {
        var sentinel = Color.FromArgb(255, 9, 8, 7);
        var tree = ContentLeaf("Alpha", n => n.Icon = IconKind.Folder);
        tree.ItemTemplate = (c, cx) => c.FillRectangle(cx.Bounds.X, cx.Bounds.Y, 10, 10, sentinel);
        var ctx = Render(tree);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, sentinel));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    // ── D-27: the frame border never recolors on mouse focus; only the §6 ring marks keyboard focus ──

    [Fact]
    public void Frame_MouseFocus_BorderStaysNeutral_NoRing()
    {
        var tree = Tree(focused: true, out _); // IsFocused only — pointer-style focus
        var style = tree.CurrentBoxStyle;
        Assert.Equal(ThemeManager.Current.Border, style.BorderColor);
        Assert.Null(style.FocusRing);
    }

    [Fact]
    public void Frame_KeyboardFocus_RingOnly_BorderStillNeutral()
    {
        var tree = Tree(focused: true, out _);
        tree.IsFocusVisible = true;
        var style = tree.CurrentBoxStyle;
        Assert.Equal(ThemeManager.Current.Border, style.BorderColor);
        Assert.NotNull(style.FocusRing);
    }

    [Fact]
    public void ItalicNode_DrawsItsLabelSlanted_AndLeavesItsNeighboursUpright()
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
        };
        tree.Nodes.Add(new TreeNode { Text = "Alpha", Italic = true });
        tree.Nodes.Add(new TreeNode { Text = "Beta" });
        tree.RefreshNodes();

        var ctx = Render(tree);

        Assert.Contains(ctx.Texts, t => t.Text == "Alpha" && (t.FontStyle & 2) == 2);
        Assert.Contains(ctx.Texts, t => t.Text == "Beta" && (t.FontStyle & 2) == 0);
    }
}
