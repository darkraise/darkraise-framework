namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridAlignmentTests
{
    public DataGridAlignmentTests() => ThemeManager.Initialize();

    private sealed class Todo
    {
        public string Title { get; set; } = "";
        public bool Done { get; set; }
    }

    private static DataGrid TextGrid(DataGridColumn col, int rows = 2)
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(col);
        var data = new List<object>();
        for (int i = 0; i < rows; i++)
            data.Add($"r{i}");
        grid.ItemsSource = data;
        return grid;
    }

    private static RecordingDrawingContext Paint(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx;
    }

    [Fact]
    public void Alignment_DefaultsToLeft()
    {
        var col = new DataGridColumn { Header = "Name", ValueGetter = o => (string)o };
        Assert.Equal(DataGridColumnAlignment.Left, col.Alignment);
        Assert.Null(col.HeaderAlignment);
    }

    [Fact]
    public void HeaderText_LeftAligned_ByDefault()
    {
        var ctx = Paint(TextGrid(new DataGridColumn { Header = "Name", ValueGetter = o => (string)o }));
        var header = Assert.Single(ctx.Texts, t => t.Text == "Name");
        Assert.Equal(0, header.HAlign);
    }

    [Fact]
    public void HeaderText_CenterAligned()
    {
        var col = new DataGridColumn
        {
            Header = "Name",
            ValueGetter = o => (string)o,
            Alignment = DataGridColumnAlignment.Center,
        };
        var header = Assert.Single(Paint(TextGrid(col)).Texts, t => t.Text == "Name");
        Assert.Equal(1, header.HAlign);
    }

    // At rest (unsorted, unhovered) the chevron reservation is zero on both sides, so a centred
    // header's text-rect box is unchanged from the pre-fix, one-sided formula: the two formulas
    // only diverge once sortReserve > 0.
    [Fact]
    public void HeaderText_CenterAligned_RestBox_MatchesUnsortedColumn()
    {
        var col = new DataGridColumn
        {
            Header = "Name",
            Flex = 1,
            ValueGetter = o => (string)o,
            Alignment = DataGridColumnAlignment.Center,
        };
        var header = Assert.Single(Paint(TextGrid(col)).Texts, t => t.Text == "Name");
        Assert.Equal(13f, header.X, 0.01f); // originX(1) + CellPaddingH(12)
        Assert.Equal(274f, header.W, 0.01f); // cw(298) - CellPaddingH*2(24)
    }

    // Sorting a CENTERED column must reserve the chevron slot symmetrically — the box shrinks by
    // sortReserve on BOTH sides so its midpoint (x + w/2) stays at cw/2, unlike the one-sided
    // reservation Left/Right keep. Values: CellPaddingH=12, SortIconSize=14 → sortReserve=18.
    [Fact]
    public void HeaderText_CenterAligned_Sorted_ReservesSymmetrically_CentreUnmoved()
    {
        var col = new DataGridColumn
        {
            Header = "Name",
            Flex = 1,
            ValueGetter = o => (string)o,
            Alignment = DataGridColumnAlignment.Center,
        };
        var grid = TextGrid(col);
        float restCentre = Assert.Single(Paint(grid).Texts, t => t.Text == "Name") is var restText
            ? restText.X + restText.W / 2f
            : 0f;

        grid.SortColumnForTest(0, SortDirection.Ascending);
        grid.TickSortForTest(1000);
        var sorted = Assert.Single(Paint(grid).Texts, t => t.Text == "Name");

        Assert.Equal(31f, sorted.X, 0.01f); // originX(1) + CellPaddingH(12) + sortReserve(18)
        Assert.Equal(238f, sorted.W, 0.01f); // cw(298) - CellPaddingH*2(24) - sortReserve*2(36)
        Assert.Equal(restCentre, sorted.X + sorted.W / 2f, 0.01f); // centre pinned across sort
    }

    // Left/Right stay one-sided when sorted — only the far edge from the anchor moves, exactly as
    // before this fix. Pins the box unchanged so a regression widening the reservation to both
    // sides for non-centered columns would be caught here.
    [Theory]
    [InlineData(DataGridColumnAlignment.Left)]
    [InlineData(DataGridColumnAlignment.Right)]
    public void HeaderText_LeftOrRightAligned_Sorted_StaysOneSided(DataGridColumnAlignment alignment)
    {
        var col = new DataGridColumn
        {
            Header = "Name",
            Flex = 1,
            ValueGetter = o => (string)o,
            HeaderAlignment = alignment,
        };
        var grid = TextGrid(col);
        grid.SortColumnForTest(0, SortDirection.Ascending);
        grid.TickSortForTest(1000);
        var sorted = Assert.Single(Paint(grid).Texts, t => t.Text == "Name");

        Assert.Equal(13f, sorted.X, 0.01f); // originX(1) + CellPaddingH(12), unreserved on the left
        Assert.Equal(256f, sorted.W, 0.01f); // cw(298) - CellPaddingH*2(24) - sortReserve(18)
    }

    [Fact]
    public void HeaderText_RightAligned()
    {
        var col = new DataGridColumn
        {
            Header = "Name",
            ValueGetter = o => (string)o,
            Alignment = DataGridColumnAlignment.Right,
        };
        var header = Assert.Single(Paint(TextGrid(col)).Texts, t => t.Text == "Name");
        Assert.Equal(2, header.HAlign);
    }

    [Fact]
    public void HeaderAlignment_OverridesAlignment_ForHeaderOnly()
    {
        var col = new DataGridColumn
        {
            Header = "Name",
            ValueGetter = o => ((string)o).ToUpperInvariant(),
            Alignment = DataGridColumnAlignment.Left,
            HeaderAlignment = DataGridColumnAlignment.Right,
        };
        var ctx = Paint(TextGrid(col));
        Assert.Equal(2, Assert.Single(ctx.Texts, t => t.Text == "Name").HAlign); // header right
        Assert.Contains(ctx.Texts, t => t.Text == "R0" && t.HAlign == 0); // cells stay left
    }

    [Fact]
    public void CellText_FollowsAlignment()
    {
        var col = new DataGridColumn
        {
            Header = "Name",
            ValueGetter = o => ((string)o).ToUpperInvariant(),
            Alignment = DataGridColumnAlignment.Right,
        };
        var ctx = Paint(TextGrid(col));
        Assert.Contains(ctx.Texts, t => t.Text == "R0" && t.HAlign == 2);
    }

    [Fact]
    public void CellText_TrimsToEllipsis()
    {
        var col = new DataGridColumn { Header = "Name", ValueGetter = o => ((string)o).ToUpperInvariant() };
        Assert.Contains(Paint(TextGrid(col)).Texts, t => t.Text == "R0" && t.Trim);
    }

    [Fact]
    public void HeaderText_TrimsToEllipsis()
    {
        var col = new DataGridColumn { Header = "Name", ValueGetter = o => (string)o };
        Assert.True(Assert.Single(Paint(TextGrid(col)).Texts, t => t.Text == "Name").Trim);
    }

    [Fact]
    public void Aligned_SetsBoth_AndReturnsSelf()
    {
        var col = new DataGridColumn();
        var same = col.Aligned(DataGridColumnAlignment.Center, DataGridColumnAlignment.Right);
        Assert.Same(col, same);
        Assert.Equal(DataGridColumnAlignment.Center, col.Alignment);
        Assert.Equal(DataGridColumnAlignment.Right, col.HeaderAlignment);
    }

    [Fact]
    public void Aligned_HeaderDefaultsToFollowCells()
    {
        var col = new DataGridColumn().Aligned(DataGridColumnAlignment.Right);
        Assert.Equal(DataGridColumnAlignment.Right, col.Alignment);
        Assert.Null(col.HeaderAlignment); // null → follows Alignment
    }

    private static DataGrid CheckboxGrid(DataGridColumnAlignment align, out List<Todo> rows)
    {
        rows = new List<Todo>
        {
            new() { Title = "A", Done = false },
        };
        var grid = new DataGrid { Width = 300, Height = 200 };
        var col = DataGridColumn.Checkbox<Todo>("Done", t => t.Done, (t, v) => t.Done = v, width: 80);
        col.Alignment = align;
        grid.Columns.Add(col);
        grid.ItemsSource = rows;
        return grid;
    }

    [Fact]
    public void CheckboxGlyph_ShiftsRight_WithRightAlignment()
    {
        // Single 80px checkbox column at originX=1: Right glyph x = 1 + 80 - SpacingMd(12) - 16 = 53.
        var ctx = Paint(CheckboxGrid(DataGridColumnAlignment.Right, out _));
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Y >= 36 && System.Math.Abs(r.X - 53) < 2f);
    }

    [Fact]
    public void CheckboxGlyph_HitTest_FollowsRightAlignment()
    {
        var grid = CheckboxGrid(DataGridColumnAlignment.Right, out var rows);
        int rowY = 1 + grid.HeaderHeight + grid.RowHeight / 2;

        grid.OnMouseDown(MouseButton.Left, 15, rowY); // old left-glyph position
        Assert.False(rows[0].Done); // not toggled — glyph moved right

        grid.OnMouseDown(MouseButton.Left, 60, rowY); // inside the right-aligned glyph (53..69)
        Assert.True(rows[0].Done); // toggled
    }

    // ── DataGrid-5/7: CellPadding/HeaderPadding must not double-inset the grid-managed
    // selection column — PaintSelectAllHeader/PaintSelectionCell center on the raw cell width and
    // never consult CellPaddingH/HeaderPaddingH. ──

    private static DataGrid SelectionColumnGrid(out List<Todo> rows)
    {
        rows = [new Todo { Title = "A", Done = false }];
        var grid = new DataGrid
        {
            Width = 300,
            Height = 200,
            ShowSelectionColumn = true,
        };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Title",
                Flex = 1,
                ValueGetter = o => ((Todo)o).Title,
            }
        );
        grid.ItemsSource = rows;
        return grid;
    }

    [Fact]
    public void SelectAllHeaderCheckbox_IgnoresCellAndHeaderPaddingOverrides()
    {
        var grid = SelectionColumnGrid(out _);
        var baseline = Paint(grid).Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y < 36);

        grid.CellPadding = 40;
        grid.HeaderPadding = 40;
        var overridden = Paint(grid).Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y < 36);

        Assert.True(System.Math.Abs(baseline.X - overridden.X) < 1f);
    }

    [Fact]
    public void SelectionColumnCheckbox_IgnoresCellPaddingOverride()
    {
        var grid = SelectionColumnGrid(out _);
        var baseline = Paint(grid).Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y >= 36);

        grid.CellPadding = 40;
        var overridden = Paint(grid).Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y >= 36);

        Assert.True(System.Math.Abs(baseline.X - overridden.X) < 1f);
    }
}
