namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 3.2 (D-1, D-2, D-3/G9): DataGrid and TreeView selection adopt the same translucent
/// <c>SelectionFill</c> composite as Task 3.1's option rows, with hover painted BENEATH it (never
/// suppressed), outlines restricted to the focus-visible current unit (<c>BorderFocus</c>, not a
/// per-unit <c>Primary</c> outline), TreeView multi-select painting every member, and the DataGrid
/// checkbox selection column fully decoupled from row selection (G9).
/// </summary>
[Collection("ThemeManager")]
public class DataSurfaceSelectionFillTests
{
    public DataSurfaceSelectionFillTests() => ThemeManager.Initialize();

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    // ── D-1: DataGrid ──

    private static DataGrid MakeGrid(int rows = 4)
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => (string)o,
            }
        );
        var data = new List<object>();
        for (int i = 0; i < rows; i++)
            data.Add($"r{i}");
        grid.ItemsSource = data;
        return grid;
    }

    [Fact]
    public void DataGrid_SelectedRow_PaintsSelectionFill_NotRounded()
    {
        var grid = MakeGrid();
        grid.SelectRows(0);

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.SelectionFill) && r.Y >= 36);
        // The old pre-blended, rounded chip fill must be gone — data.md's DataGrid recipe never rounds
        // row selection (only TreeView's inset pill does).
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectTopBottom" && r.Y >= 36);
    }

    [Fact]
    public void DataGrid_SelectedAndHoveredRow_PaintsSurface2BeneathSelectionFill()
    {
        var grid = MakeGrid();
        grid.SelectRows(0);
        grid.RouteMouseMoveForTest(20, grid.HeaderHeight + grid.RowHeight / 2); // hover row 0 (selected)

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));

        var tokens = ThemeManager.Current;
        int hoverIndex = ctx.Rects.FindIndex(r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.Surface2));
        int fillIndex = ctx.Rects.FindIndex(r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.SelectionFill));

        Assert.True(hoverIndex >= 0, "expected the neutral Surface2 hover step on the selected row");
        Assert.True(fillIndex >= 0, "expected the constant SelectionFill on the selected row");
        Assert.True(hoverIndex < fillIndex, "hover step must be recorded BENEATH (before) the selection fill");
    }

    [Fact]
    public void DataGrid_FocusOutline_UsesBorderFocus_AndIsSquare()
    {
        var grid = MakeGrid();
        grid.SelectedIndex = 1;

        var ctx = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRectangle" && SameRgb(r.Color, tokens.BorderFocus) && r.Thickness == 1f);
        // The old rounded per-unit outline (DrawRoundedRect + the 4f SelectionRadius) is retired —
        // data.md doesn't sanction rounding for DataGrid row selection (unlike TreeView's inset pill).
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect");
    }

    [Fact]
    public void DataGrid_MultiSelection_OutlinesOnlyTheCurrentRow()
    {
        var grid = MakeGrid();
        grid.SelectionMode = DataGridSelectionMode.Multiple;
        grid.SelectRows(0, 1, 2); // contiguous multi-selection; old code merged these into one outline too,
        // but now only the current (last-focused) row gets an outline at all — the others get fill only.

        var ctx = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));

        var tokens = ThemeManager.Current;
        Assert.Equal(1, ctx.Rects.Count(r => r.Op == "DrawRectangle" && SameRgb(r.Color, tokens.BorderFocus)));

        // All three rows still show the fill.
        var fillCtx = new RecordingDrawingContext();
        grid.PaintContentForTest(fillCtx, new Rectangle(1, 1, 298, 198));
        Assert.Equal(3, fillCtx.Rects.Count(r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.SelectionFill)));
    }

    // ── D-2: TreeView multi-select ──

    private static TreeView MakeExtendedTree(out List<TreeNode> nodes, int count = 3)
    {
        var tree = new TreeView
        {
            Width = 220,
            Height = 200,
            NodeHeight = 24,
            SelectionMode = TreeSelectionMode.Extended,
        };
        nodes = [];
        for (int i = 0; i < count; i++)
        {
            var n = new TreeNode { Text = $"N{i}" };
            nodes.Add(n);
            tree.Nodes.Add(n);
        }
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 220, 200));
        return tree;
    }

    private static RecordingDrawingContext RenderTree(TreeView tree)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(tree, ctx, 220, 200);
        return ctx;
    }

    [Fact]
    public void TreeView_MultiSelect_PaintsSelectionFill_OnEveryMember()
    {
        var tree = MakeExtendedTree(out var nodes);
        tree.SelectFromClickForTest(nodes[0], ctrl: false, shift: false);
        tree.SelectFromClickForTest(nodes[2], ctrl: true, shift: false); // {0, 2}

        var ctx = RenderTree(tree);
        var tokens = ThemeManager.Current;
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillRoundedRect" && SameRgb(r.Color, tokens.SelectionFill)));
    }

    [Fact]
    public void TreeView_UnfocusedSelected_KeepsAccentSelectionFill()
    {
        var tree = MakeExtendedTree(out var nodes, count: 1);
        tree.SelectFromClickForTest(nodes[0], ctrl: false, shift: false);
        tree.IsFocused = false;

        var ctx = RenderTree(tree);
        var tokens = ThemeManager.Current;
        // TreeView no longer drops the accent when unfocused — the fill stays SelectionFill either way.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, tokens.SelectionFill));
    }

    [Fact]
    public void TreeView_MultiSelect_FocusOutline_OnlyOnCurrentNode_UsesBorderFocus()
    {
        var tree = MakeExtendedTree(out var nodes);
        tree.SelectFromClickForTest(nodes[0], ctrl: false, shift: false);
        tree.SelectFromClickForTest(nodes[2], ctrl: true, shift: false); // primary/current = nodes[2]
        tree.IsFocused = true;
        tree.IsFocusVisible = true;

        var ctx = RenderTree(tree);
        var tokens = ThemeManager.Current;
        var outline = Assert.Single(
            ctx.Rects,
            // A row's outline, not the frame's keyboard-focus ring round the whole tree.
            r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, tokens.BorderFocus) && r.Thickness == 1f && r.H < tree.Height
        );
        // nodes[2] is row index 2 → Y = BorderWidth(1) + 2 * 24 = 49. Only the current node gets an
        // outline — nodes[0] is also selected (fill only) but must not draw a second one.
        Assert.Equal(49, outline.Y);
    }

    // ── D-3 / G9: selection column decoupling ──

    private sealed record CheckRow(string Name);

    private static DataGrid MakeCheckColumnGrid(int rows = 3)
    {
        var g = new DataGrid { Width = 300, Height = 300 };
        g.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((CheckRow)o).Name,
            }
        );
        g.ItemsSource = Enumerable.Range(0, rows).Select(i => new CheckRow($"N{i}")).ToList();
        g.ShowSelectionColumn = true;
        return g;
    }

    [Fact]
    public void SelectionColumn_CheckingRow_DoesNotChangeRowSelection()
    {
        var g = MakeCheckColumnGrid();
        g.RouteLeftClickForTest(16, 1 + g.HeaderHeight + g.RowHeight / 2); // checkbox cell, row 0

        Assert.True(g.IsChecked(0));
        Assert.Empty(g.SelectedRows); // row selection untouched by a checkbox click
    }

    [Fact]
    public void SelectionColumn_SelectingRow_DoesNotCheckIt()
    {
        var g = MakeCheckColumnGrid();
        g.SelectRows(0);

        Assert.Contains(0, g.SelectedRows);
        Assert.False(g.IsChecked(0)); // row selection never implies "checked"
    }

    [Fact]
    public void SelectionColumn_RowFill_PaintsRegardlessOfColumn()
    {
        var g = MakeCheckColumnGrid();
        g.SelectRows(0);

        var ctx = new RecordingDrawingContext();
        g.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 298));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.SelectionFill));
    }

    [Fact]
    public void SelectionColumn_FocusOutline_PaintsRegardlessOfColumn()
    {
        var g = MakeCheckColumnGrid();
        g.SelectRows(0);

        var ctx = new RecordingDrawingContext();
        g.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 298));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRectangle" && SameRgb(r.Color, tokens.BorderFocus));
    }

    [Fact]
    public void SelectionColumn_Width_DefaultsToTokensCell()
    {
        var g = MakeCheckColumnGrid();
        Assert.Equal(ThemeManager.Current.Cell, g.Columns[0].Width);
    }

    [Fact]
    public void SelectionColumn_CheckedSet_ClearsWhenItemsSourceChanges()
    {
        // The checked set is keyed to source indices — a full ItemsSource swap must not leave it
        // pointing at unrelated rows in the new list.
        var g = MakeCheckColumnGrid();
        g.ToggleRowCheck(0);
        Assert.Single(g.CheckedItems);

        g.ItemsSource = Enumerable.Range(0, 5).Select(i => (object)new CheckRow($"M{i}")).ToList();
        Assert.Empty(g.CheckedItems);
    }

    [Fact]
    public void SelectionColumn_Active_RejectsNonRowSelectionUnit()
    {
        var g = MakeCheckColumnGrid();
        g.SelectionUnit = DataGridSelectionUnit.Cell; // attempted change while the column is active
        Assert.Equal(DataGridSelectionUnit.Row, g.SelectionUnit);
    }

    [Fact]
    public void SelectionColumn_Active_RejectsNonMultipleSelectionMode()
    {
        var g = MakeCheckColumnGrid();
        g.SelectionMode = DataGridSelectionMode.One; // attempted change while the column is active
        Assert.Equal(DataGridSelectionMode.Multiple, g.SelectionMode);
    }

    [Fact]
    public void SelectionColumn_Inactive_AllowsAnySelectionUnitAndMode()
    {
        var g = MakeGrid();
        g.SelectionUnit = DataGridSelectionUnit.Cell;
        g.SelectionMode = DataGridSelectionMode.Multiple;
        Assert.Equal(DataGridSelectionUnit.Cell, g.SelectionUnit);
        Assert.Equal(DataGridSelectionMode.Multiple, g.SelectionMode);
    }

    [Fact]
    public void SelectionColumn_CheckedChanged_FiresWithCheckedItems()
    {
        var g = MakeCheckColumnGrid();
        IReadOnlyList<object>? seen = null;
        g.CheckedChanged += items => seen = items;

        g.RouteLeftClickForTest(16, 1 + g.HeaderHeight + g.RowHeight / 2); // checkbox cell, row 0

        Assert.NotNull(seen);
        Assert.Single(seen!);
        Assert.Equal("N0", ((CheckRow)seen![0]).Name);
    }

    [Fact]
    public void SelectionColumn_HeaderTriState_ChecksThenUnchecksAll()
    {
        var g = MakeCheckColumnGrid(3);
        g.RouteLeftClickForTest(16, 1 + g.HeaderHeight / 2); // select-all header cell

        Assert.Equal(3, g.CheckedItems.Count);

        g.RouteLeftClickForTest(16, 1 + g.HeaderHeight / 2);
        Assert.Empty(g.CheckedItems);
    }

    // ── T-2.6: SelectionFillFor(ColorSet) — foundation for TreeView selection colour variants (T-4.9) ──

    [Fact]
    public void SelectionFillFor_Destructive_Is14PercentDestructiveBase_AndDiffersFromPrimary()
    {
        var tokens = ThemeManager.Current;
        var expected = tokens.Destructive.Base.WithAlpha(36);
        var actual = ThemeTokens.SelectionFillFor(tokens.Destructive);

        Assert.Equal(expected, actual);
        Assert.NotEqual(ThemeTokens.SelectionFillFor(tokens.Primary), actual);
    }
}
