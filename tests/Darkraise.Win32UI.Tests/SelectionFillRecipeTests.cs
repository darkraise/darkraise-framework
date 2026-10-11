namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 3.1 (S-1, S-2, S-3, S-4, DR-25): option/list rows adopt the translucent <c>SelectionFill</c>
/// composite instead of a solid <c>Primary</c> fill, keep <c>Foreground</c> text, and pair selection
/// with a redundant non-color cue. Hover paints the neutral <c>Surface3</c> step BENEATH the fill.
/// </summary>
[Collection("ThemeManager")]
public class SelectionFillRecipeTests
{
    public SelectionFillRecipeTests() => ThemeManager.Initialize();

    // ── S-1: ComboBox option rows ──

    [Fact]
    public void ComboBox_SelectedRow_PaintsSelectionFill_ForegroundText_AndTrailingCheckGlyph()
    {
        var cb = new ComboBox();
        cb.Items.AddRange(["One", "Two", "Three"]);
        cb.SelectedIndex = 1;
        var list = new ComboBox.ComboBoxList(cb) { IsVisualNode = true };
        // Isolate selection from the constructor's default highlight (which mirrors SelectedIndex).
        list.HighlightedIndex = -1;
        list.ArrangeOverride(new Rectangle(0, 0, 200, 256));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(list, ctx, 200, 256);

        var tokens = ThemeManager.Current;

        // Exactly one selection fill, no hover fill — this row is selected but not highlighted.
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.SelectionFill);
        Assert.Equal(32, fill.Y); // row 1 at ControlHeight (32) per row
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.Surface3);

        // Text is never on-color — always Foreground, selected or not.
        var text = Assert.Single(ctx.Texts, t => t.Text == "Two");
        Assert.Equal(tokens.Foreground, text.Color);

        // Selection is never encoded by fill alone: a trailing Primary check glyph, right of the row midpoint.
        var check = Assert.Single(ctx.Rects, r => r.Op == "StrokePath" && r.Color == tokens.Primary.Base);
        Assert.True(check.X > 100, $"check glyph should be right-aligned, was at X={check.X}");
        Assert.InRange(check.Y, fill.Y, fill.Y + fill.H);

        // The label's reserved width must stop short of the glyph zone.
        var unselectedText = Assert.Single(ctx.Texts, t => t.Text == "One");
        Assert.True(text.W < unselectedText.W, "selected row's label must reserve room for the check glyph");
    }

    [Fact]
    public void ComboBox_SelectedAndHighlightedRow_PaintsSurface3BeforeSelectionFill()
    {
        var cb = new ComboBox();
        cb.Items.AddRange(["One", "Two", "Three"]);
        cb.SelectedIndex = 0; // ComboBoxList seeds _highlightedIndex = owner._selectedIndex in its ctor
        var list = new ComboBox.ComboBoxList(cb) { IsVisualNode = true };
        list.ArrangeOverride(new Rectangle(0, 0, 200, 256));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(list, ctx, 200, 256);

        var tokens = ThemeManager.Current;
        int surface3Index = ctx.Rects.FindIndex(r => r.Op == "FillRectangle" && r.Color == tokens.Surface3);
        int selectionIndex = ctx.Rects.FindIndex(r => r.Op == "FillRectangle" && r.Color == tokens.SelectionFill);

        Assert.True(surface3Index >= 0, "expected a Surface3 hover fill for the highlighted row");
        Assert.True(selectionIndex >= 0, "expected a SelectionFill for the selected row");
        Assert.True(surface3Index < selectionIndex, "hover step must be recorded BENEATH (before) the selection fill");
    }

    // ── S-2: ListBox rows ──

    private static ListBox MakeThreeItemList()
    {
        var lb = new ListBox
        {
            Width = 200,
            Height = 160,
            ItemHeight = 20,
        }; // stride 22
        lb.Items.AddRange(["A", "B", "C"]);
        return lb;
    }

    [Fact]
    public void ListBox_SelectedRow_PaintsSelectionFill_And_ForegroundText()
    {
        var lb = MakeThreeItemList();
        lb.SelectedIndex = 0;

        var ctx = new RecordingDrawingContext();
        lb.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 160));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Surface3);

        var text = Assert.Single(ctx.Texts, t => t.Text == "A");
        Assert.Equal(tokens.Foreground, text.Color);
    }

    [Fact]
    public void ListBox_SelectedAndHoveredRow_PaintsHoverStepBeforeSelectionFill()
    {
        // S-23: the row hover is host-relative (selection.md ListBox States) — Surface1 on the
        // page, not the blanket Surface3 the 2026-07-02 popover fix hardcoded for every host.
        var lb = MakeThreeItemList();
        lb.SelectedIndex = 0;
        lb.OnMouseMove(10, 10); // stride 22, topPad 2 → item 0 spans y in [2, 24)

        var ctx = new RecordingDrawingContext();
        lb.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 160));

        var tokens = ThemeManager.Current;
        int hoverIndex = ctx.Rects.FindIndex(r => r.Op == "FillRoundedRect" && r.Color == tokens.Surface1);
        int selectionIndex = ctx.Rects.FindIndex(r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);

        Assert.True(hoverIndex >= 0, "expected a Surface1 hover fill for the hovered row on a page host");
        Assert.True(selectionIndex >= 0, "expected a SelectionFill for the selected row");
        Assert.True(hoverIndex < selectionIndex, "hover step must be recorded BENEATH (before) the selection fill");
    }

    [Fact]
    public void ListBox_HoveredRow_InsidePopover_StepsToSurface3()
    {
        // The overlay case the old blanket recipe was written for still holds — via the seam.
        var lb = MakeThreeItemList();
        var popover = new Popover();
        popover.Add(lb);
        lb.OnMouseMove(10, 10);

        var ctx = new RecordingDrawingContext();
        lb.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 160));

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Surface3);
    }

    [Fact]
    public void ListBoxItemContext_Foreground_IsAlwaysForeground_RegardlessOfSelection()
    {
        var lb = MakeThreeItemList();
        lb.SelectedIndex = 0;

        var resolved = new Dictionary<int, Color>();
        lb.ItemTemplate = (ctx, itemCtx) =>
        {
            resolved[itemCtx.Index] = itemCtx.Foreground;
            itemCtx.DrawIcon(ctx, IconKind.Check, itemCtx.Bounds.X, itemCtx.Bounds.Y, 16f);
        };

        var ctx = new RecordingDrawingContext();
        lb.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 160));

        var tokens = ThemeManager.Current;
        Assert.Equal(tokens.Foreground, resolved[0]); // selected row
        Assert.Equal(tokens.Foreground, resolved[1]); // unselected row

        // DrawIcon's default-color overload must resolve through Foreground too — no on-color branch left.
        Assert.All(ctx.Rects.Where(r => r.Op == "StrokePath"), r => Assert.Equal(tokens.Foreground, r.Color));
    }

    // ── S-3 / S-4: MultiSelect rows ──

    [Fact]
    public void MultiSelect_CheckedRow_PaintsSelectionFill_AndCheckGlyphUsesPrimaryForeground()
    {
        var ms = new MultiSelect();
        ms.Items.AddRange(["Red", "Green", "Blue"]);
        ms.Select(1); // default _highlightedIndex is 0, so row 1 is selected but NOT highlighted
        var list = new MultiSelect.MultiSelectList(ms) { IsVisualNode = true };
        list.ArrangeOverride(new Rectangle(0, 0, 200, 256));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(list, ctx, 200, 256);

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.SelectionFill);

        // The checked indicator itself is a binary-value fill — stays solid Primary.Base, untouched.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Primary.Base);

        // Glyph color resolves through Primary.Foreground, not a hardcoded white — holds on bright accents.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == tokens.Primary.Foreground);
        var hardcodedWhite = Color.FromArgb(255, 255, 255, 255);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.Color == hardcodedWhite);
    }

    [Fact]
    public void MultiSelect_CheckedAndHighlightedRow_PaintsSurface3BeforeSelectionFill()
    {
        var ms = new MultiSelect();
        ms.Items.AddRange(["Red", "Green", "Blue"]);
        ms.Select(0); // default _highlightedIndex is 0 too — same row is both checked and highlighted
        var list = new MultiSelect.MultiSelectList(ms) { IsVisualNode = true };
        list.ArrangeOverride(new Rectangle(0, 0, 200, 256));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(list, ctx, 200, 256);

        var tokens = ThemeManager.Current;
        int surface3Index = ctx.Rects.FindIndex(r => r.Op == "FillRectangle" && r.Color == tokens.Surface3);
        int selectionIndex = ctx.Rects.FindIndex(r => r.Op == "FillRectangle" && r.Color == tokens.SelectionFill);

        Assert.True(surface3Index >= 0, "expected a Surface3 hover fill for the highlighted row");
        Assert.True(selectionIndex >= 0, "expected a SelectionFill for the checked row");
        Assert.True(surface3Index < selectionIndex, "hover step must be recorded BENEATH (before) the selection fill");
    }

    // ── DR-25: TimePicker column ListBoxes (regression pin for date-time.md's table) ──

    [Fact]
    public void TimePicker_ColumnListBoxes_SelectedRow_UsesSelectionFillAndForegroundNumerals()
    {
        var tp = new TimePicker();
        tp.EnsurePopoverForTest();
        var hourList = tp.HourListForTest!;
        hourList.SelectedIndex = 5;
        hourList.IsVisualNode = true;
        hourList.ArrangeOverride(new Rectangle(0, 0, hourList.Width, hourList.Height));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(hourList, ctx, hourList.Width, hourList.Height);

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Primary.Base);

        var text = Assert.Single(ctx.Texts, t => t.Text == "05");
        Assert.Equal(tokens.Foreground, text.Color);
    }

    // ── T-2.6: SelectionFillFor(ColorSet) generalizes the SelectionFill recipe to any variant ──

    [Fact]
    public void SelectionFillFor_Primary_EqualsSelectionFillToken()
    {
        var tokens = ThemeManager.Current;
        Assert.Equal(tokens.SelectionFill, ThemeTokens.SelectionFillFor(tokens.Primary));
    }
}
