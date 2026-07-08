namespace Darkraise.Tests.Win32UI;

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
        Assert.Equal(44, g.Columns[0].Width);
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
        Assert.Single(g.Columns.Where(c => c.IsSelectionColumn));
        Assert.True(g.Columns[0].IsSelectionColumn);
    }

    [Fact]
    public void EffectiveHighlight_FalseWhenColumnOn()
    {
        var g = MakeGrid();
        Assert.True(g.EffectiveShowSelectionHighlight); // default: highlight on, no column
        g.ShowSelectionColumn = true;
        Assert.False(g.EffectiveShowSelectionHighlight);
    }

    [Fact]
    public void AllRowsSelected_And_NoRowsSelected_TrackSelection()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        Assert.False(g.AllRowsSelected);
        Assert.True(g.NoRowsSelected);

        g.SelectRows(0, 1, 2);
        Assert.True(g.AllRowsSelected);
        Assert.False(g.NoRowsSelected);

        g.SelectRows(0);
        Assert.False(g.AllRowsSelected);
        Assert.False(g.NoRowsSelected);
    }

    [Fact]
    public void ToggleRowSelection_AddsThenRemoves()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.ToggleRowSelection(1);
        Assert.Contains(1, g.SelectedRows);
        g.ToggleRowSelection(1);
        Assert.DoesNotContain(1, g.SelectedRows);
    }

    [Fact]
    public void ToggleSelectAll_CyclesAllThenNone()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.ToggleSelectAll();
        Assert.Equal(3, g.SelectedRows.Count);
        g.ToggleSelectAll();
        Assert.Empty(g.SelectedRows);
    }

    [Fact]
    public void SelectionGlyphCount_TracksSelection()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        var primary = ThemeManager.Current.Primary.Base;

        var ctx0 = new RecordingDrawingContext();
        g.PaintContentForTest(ctx0, new Rectangle(1, 1, 298, 398));
        Assert.Equal(0, ctx0.Rects.Count(r => r.Op == "FillRoundedRect" && SameRgb(r.Color, primary)));

        g.SelectRows(1);
        var ctx1 = new RecordingDrawingContext();
        g.PaintContentForTest(ctx1, new Rectangle(1, 1, 298, 398));
        // Header indeterminate glyph (1 of 3 selected) + row 1 checked glyph = 2 filled primary rounded rects.
        Assert.Equal(2, ctx1.Rects.Count(r => r.Op == "FillRoundedRect" && SameRgb(r.Color, primary)));
    }

    [Fact]
    public void RowFill_NotPaintedWhenColumnOn()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;

        var none = new RecordingDrawingContext();
        g.PaintContentForTest(none, new Rectangle(1, 1, 298, 398));
        int baseline = none.Rects.Count(r => r.Op == "FillRoundedRectTopBottom");

        g.SelectRows(1);
        var sel = new RecordingDrawingContext();
        g.PaintContentForTest(sel, new Rectangle(1, 1, 298, 398));
        // Selecting a row adds NO row-selection fill (only the header background uses this op).
        Assert.Equal(baseline, sel.Rects.Count(r => r.Op == "FillRoundedRectTopBottom"));
    }

    [Fact]
    public void SelectionOutline_SuppressedWhenColumnOn()
    {
        var withColumn = MakeGrid(3);
        withColumn.ShowSelectionColumn = true;
        withColumn.SelectRows(1);
        var a = new RecordingDrawingContext();
        withColumn.PaintForegroundForTest(a, new Rectangle(1, 1, 298, 398));
        Assert.Equal(0, a.Rects.Count(r => r.Op == "DrawRoundedRect"));

        var plain = MakeGrid(3); // highlight on, no selection column → outline shows
        plain.SelectRows(1);
        var b = new RecordingDrawingContext();
        plain.PaintForegroundForTest(b, new Rectangle(1, 1, 298, 398));
        Assert.True(b.Rects.Count(r => r.Op == "DrawRoundedRect") > 0);
    }

    [Fact]
    public void ClickSelectionCell_TogglesRow()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.RouteLeftClickForTest(23, 55); // selection cell of display row 0
        Assert.Contains(0, g.SelectedRows);
        g.RouteLeftClickForTest(23, 55);
        Assert.DoesNotContain(0, g.SelectedRows);
    }

    [Fact]
    public void ClickSelectAllHeader_CyclesAllThenNone()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.RouteLeftClickForTest(23, 19); // select-all header cell
        Assert.Equal(3, g.SelectedRows.Count);
        g.RouteLeftClickForTest(23, 19);
        Assert.Empty(g.SelectedRows);
    }

    [Fact]
    public void SpaceOnFocusedSelectionCell_TogglesRow()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.SetFocusedCellForTest(0, 0); // display row 0, selection column
        g.RouteKeyDownForTest(0x20); // VK_SPACE
        Assert.Contains(0, g.SelectedRows);
        g.RouteKeyDownForTest(0x20);
        Assert.DoesNotContain(0, g.SelectedRows);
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
