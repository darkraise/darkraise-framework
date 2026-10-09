namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridSelectionColumnTests
{
    public DataGridSelectionColumnTests() => ThemeManager.Initialize();

    private sealed record Row(string Name, string Role);

    private static List<Row> Rows(int n) => Enumerable.Range(0, n).Select(i => new Row($"Name{i}", $"Role{i}")).ToList();

    private static DataGrid MakeGrid(int rows = 3)
    {
        var g = new DataGrid { Width = 300, Height = 400 };
        g.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o).Name,
            }
        );
        g.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Flex = 1,
                ValueGetter = o => ((Row)o).Role,
            }
        );
        g.ItemsSource = Rows(rows);
        return g;
    }

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    [Fact]
    public void Enabling_InsertsMarkerColumnAtIndexZero()
    {
        var g = MakeGrid();
        g.ShowSelectionColumn = true;
        Assert.Equal(3, g.Columns.Count);
        Assert.True(g.Columns[0].IsSelectionColumn);
        Assert.Equal(ThemeManager.Current.Cell, g.Columns[0].Width); // data.md: fixed 32px (Cell)
    }

    [Fact]
    public void Disabling_RemovesMarkerColumn()
    {
        var g = MakeGrid();
        g.ShowSelectionColumn = true;
        g.ShowSelectionColumn = false;
        Assert.Equal(2, g.Columns.Count);
        Assert.DoesNotContain(g.Columns, c => c.IsSelectionColumn);
    }

    [Fact]
    public void Enabling_ForcesMultipleSelectionMode()
    {
        var g = MakeGrid();
        Assert.Equal(DataGridSelectionMode.Single, g.SelectionMode);
        g.ShowSelectionColumn = true;
        Assert.Equal(DataGridSelectionMode.Multiple, g.SelectionMode);
    }

    [Fact]
    public void Enabling_ForcesRowSelectionUnit()
    {
        var g = MakeGrid();
        g.SelectionUnit = DataGridSelectionUnit.Cell;
        g.ShowSelectionColumn = true;
        Assert.Equal(DataGridSelectionUnit.Row, g.SelectionUnit);
    }

    [Fact]
    public void Reconcile_IsIdempotent_AcrossRepaints()
    {
        var g = MakeGrid();
        g.ShowSelectionColumn = true;
        var ctx = new RecordingDrawingContext();
        g.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 398));
        g.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 398));
        Assert.Single(g.Columns, c => c.IsSelectionColumn);
        Assert.True(g.Columns[0].IsSelectionColumn);
    }

    [Fact]
    public void AllRowsChecked_And_NoRowsChecked_TrackCheckedSet()
    {
        // G9: the tri-state header reads its OWN checked set, not row selection.
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        Assert.False(g.AllRowsChecked);
        Assert.True(g.NoRowsChecked);

        g.ToggleRowCheck(0);
        g.ToggleRowCheck(1);
        g.ToggleRowCheck(2);
        Assert.True(g.AllRowsChecked);
        Assert.False(g.NoRowsChecked);

        g.ToggleRowCheck(1);
        g.ToggleRowCheck(2);
        Assert.False(g.AllRowsChecked);
        Assert.False(g.NoRowsChecked);
    }

    [Fact]
    public void ToggleRowCheck_AddsThenRemoves()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.ToggleRowCheck(1);
        Assert.True(g.IsChecked(1));
        g.ToggleRowCheck(1);
        Assert.False(g.IsChecked(1));
    }

    [Fact]
    public void ToggleCheckAll_CyclesAllThenNone()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.ToggleCheckAll();
        Assert.Equal(3, g.CheckedItems.Count);
        g.ToggleCheckAll();
        Assert.Empty(g.CheckedItems);
    }

    [Fact]
    public void SelectionGlyphCount_TracksCheckedSet()
    {
        // G9: the checkbox glyphs read the checked set, not row selection — SelectRows must NOT move them.
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        var primary = ThemeManager.Current.Primary.Base;

        var ctx0 = new RecordingDrawingContext();
        g.PaintContentForTest(ctx0, new Rectangle(1, 1, 298, 398));
        Assert.Equal(0, ctx0.Rects.Count(r => r.Op == "FillRoundedRect" && SameRgb(r.Color, primary)));

        g.ToggleRowCheck(1);
        var ctx1 = new RecordingDrawingContext();
        g.PaintContentForTest(ctx1, new Rectangle(1, 1, 298, 398));
        // Header indeterminate glyph (1 of 3 checked) + row 1 checked glyph = 2 filled primary rounded rects.
        Assert.Equal(2, ctx1.Rects.Count(r => r.Op == "FillRoundedRect" && SameRgb(r.Color, primary)));
    }

    [Fact]
    public void RowFill_PaintsWhenColumnOn_OnSelectedRow()
    {
        // G9: SelectionFill and the current-row focus outline paint regardless of the column.
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        var tokens = ThemeManager.Current;

        var none = new RecordingDrawingContext();
        g.PaintContentForTest(none, new Rectangle(1, 1, 298, 398));
        Assert.DoesNotContain(none.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.SelectionFill));

        g.SelectRows(1);
        var sel = new RecordingDrawingContext();
        g.PaintContentForTest(sel, new Rectangle(1, 1, 298, 398));
        Assert.Contains(sel.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.SelectionFill));
    }

    [Fact]
    public void SelectionOutline_PaintsWhenColumnOn()
    {
        // G9: the checkbox column no longer suppresses the current-row focus outline — without it the
        // keyboard cursor would be invisible while the column is showing.
        var withColumn = MakeGrid(3);
        withColumn.ShowSelectionColumn = true;
        withColumn.SelectRows(1);
        var a = new RecordingDrawingContext();
        withColumn.PaintForegroundForTest(a, new Rectangle(1, 1, 298, 398));

        var plain = MakeGrid(3); // no selection column, for comparison
        plain.SelectRows(1);
        var b = new RecordingDrawingContext();
        plain.PaintForegroundForTest(b, new Rectangle(1, 1, 298, 398));

        int withColumnOutlines = a.Rects.Count(r => r.Op == "DrawRectangle");
        int plainOutlines = b.Rects.Count(r => r.Op == "DrawRectangle");
        Assert.True(withColumnOutlines > 0);
        Assert.Equal(plainOutlines, withColumnOutlines);
    }

    [Fact]
    public void ClickSelectionCell_TogglesChecked_NotRowSelection()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.RouteLeftClickForTest(16, 55); // checkbox cell of display row 0 (column width = Tokens.Cell, 32px)
        Assert.True(g.IsChecked(0));
        Assert.Empty(g.SelectedRows); // a checkbox click never touches row selection

        g.RouteLeftClickForTest(16, 55);
        Assert.False(g.IsChecked(0));
    }

    [Fact]
    public void ClickSelectAllHeader_CyclesAllThenNone()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.RouteLeftClickForTest(16, 19); // select-all header cell
        Assert.Equal(3, g.CheckedItems.Count);
        Assert.Empty(g.SelectedRows);

        g.RouteLeftClickForTest(16, 19);
        Assert.Empty(g.CheckedItems);
    }

    [Fact]
    public void SpaceOnFocusedSelectionCell_TogglesChecked()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.SetFocusedCellForTest(0, 0); // display row 0, selection column
        g.RouteKeyDownForTest(0x20); // VK_SPACE
        Assert.True(g.IsChecked(0));
        g.RouteKeyDownForTest(0x20);
        Assert.False(g.IsChecked(0));
    }

    [Fact]
    public void SelectionUnit_RejectsNonRowValue_WhileColumnActive()
    {
        var g = MakeGrid();
        g.ShowSelectionColumn = true;
        g.SelectionUnit = DataGridSelectionUnit.Cell;
        Assert.Equal(DataGridSelectionUnit.Row, g.SelectionUnit); // rejected — the column requires Row
    }

    [Fact]
    public void SelectionMode_RejectsNonMultipleValue_WhileColumnActive()
    {
        var g = MakeGrid();
        g.ShowSelectionColumn = true;
        g.SelectionMode = DataGridSelectionMode.Single;
        Assert.Equal(DataGridSelectionMode.Multiple, g.SelectionMode); // rejected — the column requires Multiple
    }

    [Fact]
    public void SelectionUnitAndMode_AcceptAnyValue_AfterColumnDisabled()
    {
        var g = MakeGrid();
        g.ShowSelectionColumn = true;
        g.ShowSelectionColumn = false;
        g.SelectionUnit = DataGridSelectionUnit.Cell;
        g.SelectionMode = DataGridSelectionMode.Single;
        Assert.Equal(DataGridSelectionUnit.Cell, g.SelectionUnit);
        Assert.Equal(DataGridSelectionMode.Single, g.SelectionMode);
    }

    [Fact]
    public void EnablingColumn_ShiftsEstablishedSortColumnIndex()
    {
        var g = MakeGrid(3);
        g.SortColumnForTest(1, SortDirection.Ascending); // sort "Role" (index 1) before the column exists
        Assert.Equal(1, g.SortColumnIndexForTest);

        g.ShowSelectionColumn = true; // marker inserted at 0 → Role shifts to index 2
        Assert.Equal(2, g.SortColumnIndexForTest);
        Assert.Equal(SortDirection.Ascending, g.Columns[2].SortDirection);
    }

    [Fact]
    public void DisablingColumn_UnshiftsSortColumnIndex()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.SortColumnForTest(2, SortDirection.Ascending); // "Role" now at index 2
        Assert.Equal(2, g.SortColumnIndexForTest);

        g.ShowSelectionColumn = false; // marker removed → Role back to index 1
        Assert.Equal(1, g.SortColumnIndexForTest);
    }

    [Fact]
    public void EnablingColumn_ShiftsFocusedColumnIndex()
    {
        var g = MakeGrid(3);
        g.SetFocusedCellForTest(0, 1); // focus data column 1
        g.ShowSelectionColumn = true; // marker at 0 → focus shifts to column 2
        Assert.Equal((0, 2), g.FocusedCellForTest!.Value);
    }

    [Fact]
    public void Builder_SelectionColumn_EnablesBuiltInColumn()
    {
        var g = new DataGridBuilder()
            .Columns(
                new DataGridColumn
                {
                    Header = "Name",
                    Flex = 1,
                    ValueGetter = o => (string)o,
                }
            )
            .SelectionColumn()
            .Build();
        Assert.True(g.ShowSelectionColumn);
        Assert.True(g.Columns[0].IsSelectionColumn);
    }

    [Fact]
    public void Builder_SelectAllHeader_TogglesFlag()
    {
        var g = new DataGridBuilder().SelectAllHeader(false).Build();
        Assert.False(g.ShowSelectAllHeader);
    }
}
