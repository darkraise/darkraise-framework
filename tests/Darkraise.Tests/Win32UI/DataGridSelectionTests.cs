namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridSelectionTests
{
    public DataGridSelectionTests() => ThemeManager.Initialize();

    private sealed record Row(string Name, string Role);

    private static DataGrid MakeGrid(int rows = 5)
    {
        var grid = new DataGrid { Width = 300, Height = 400 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o!).Name,
            }
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Flex = 1,
                ValueGetter = o => ((Row)o!).Role,
            }
        );
        var data = new List<Row>();
        for (int i = 0; i < rows; i++)
            data.Add(new Row($"N{i}", $"R{i}"));
        grid.ItemsSource = data;
        return grid;
    }

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    [Fact]
    public void Defaults_SingleRowAlternating()
    {
        var g = new DataGrid();
        Assert.Equal(DataGridSelectionMode.Single, g.SelectionMode);
        Assert.Equal(DataGridSelectionUnit.Row, g.SelectionUnit);
        Assert.True(g.AlternativeMode);
    }

    // Programmatic selection must render the focus-outline border (OnPaintForeground), not just the
    // fill — matching a click. The border is gated on a focused cell, which these setters must set.
    [Fact]
    public void SelectedIndex_Set_FocusesRow()
    {
        var g = MakeGrid();
        g.SelectedIndex = 1;
        Assert.Equal((1, 0), g.FocusedCellForTest!.Value);
    }

    [Fact]
    public void SelectedIndex_Set_RendersSelectionOutline()
    {
        var g = MakeGrid();
        g.SelectedIndex = 1;
        var ctx = new RecordingDrawingContext();
        g.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 398));
        var primary = ThemeManager.Current.Primary.Base;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, primary));
    }

    [Fact]
    public void SelectRows_FocusesPrimaryRow()
    {
        var g = MakeGrid();
        g.SelectionMode = DataGridSelectionMode.Multiple;
        g.SelectRows(1, 2, 4);
        Assert.NotNull(g.FocusedCellForTest);
        Assert.Equal(4, g.FocusedCellForTest!.Value.Row); // primary = last valid row
    }

    [Fact]
    public void SelectedIndex_Negative_ClearsFocus()
    {
        var g = MakeGrid();
        g.SelectedIndex = 1;
        g.SelectedIndex = -1;
        Assert.Null(g.FocusedCellForTest);
    }

    private static int CountSelectionOutlines(DataGrid g)
    {
        var ctx = new RecordingDrawingContext();
        g.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 398));
        var primary = ThemeManager.Current.Primary.Base;
        return ctx.Rects.Count(r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, primary));
    }

    [Fact]
    public void MultipleSelection_OutlinesEverySelectedRow()
    {
        var g = MakeGrid(); // 5 rows
        g.SelectionMode = DataGridSelectionMode.Multiple;
        g.SelectRows(1, 2, 4); // run [1,2] + [4] → two outlines, not one (and not zero)
        Assert.Equal(2, CountSelectionOutlines(g));
    }

    [Fact]
    public void MultipleSelection_ContiguousRows_MergeIntoOneOutline()
    {
        var g = MakeGrid();
        g.SelectionMode = DataGridSelectionMode.Multiple;
        g.SelectRows(1, 2, 3); // contiguous → ONE continuous outline (no internal lines)
        Assert.Equal(1, CountSelectionOutlines(g));
    }

    [Fact]
    public void Single_Row_ReplacesSelection()
    {
        var g = MakeGrid();
        g.ApplySelectionForTest(1, 0);
        Assert.Equal(new[] { 1 }, g.SelectedRows);

        g.ApplySelectionForTest(3, 0); // no modifier → replaces
        Assert.Equal(new[] { 3 }, g.SelectedRows);
        Assert.Equal(3, g.SelectedIndex);
    }

    [Fact]
    public void Multiple_Row_CtrlClickToggles()
    {
        var g = MakeGrid();
        g.SelectionMode = DataGridSelectionMode.Multiple;
        g.ApplySelectionForTest(1, 0);
        g.ApplySelectionForTest(3, 0, ctrl: true);
        Assert.Equal(new[] { 1, 3 }, g.SelectedRows);

        g.ApplySelectionForTest(1, 0, ctrl: true); // toggle the first off
        Assert.Equal(new[] { 3 }, g.SelectedRows);
    }

    [Fact]
    public void Multiple_Row_ShiftClickSelectsRange()
    {
        var g = MakeGrid();
        g.SelectionMode = DataGridSelectionMode.Multiple;
        g.ApplySelectionForTest(1, 0); // anchor
        g.ApplySelectionForTest(4, 0, shift: true);
        Assert.Equal(new[] { 1, 2, 3, 4 }, g.SelectedRows);
    }

    [Fact]
    public void SingleMode_IgnoresCtrl()
    {
        var g = MakeGrid(); // Single
        g.ApplySelectionForTest(0, 0);
        g.ApplySelectionForTest(2, 0, ctrl: true); // ctrl ignored in Single → replaces
        Assert.Equal(new[] { 2 }, g.SelectedRows);
    }

    [Fact]
    public void Cell_Unit_SelectsSingleCell()
    {
        var g = MakeGrid();
        g.SelectionUnit = DataGridSelectionUnit.Cell;
        g.ApplySelectionForTest(2, 1);
        Assert.Equal(new[] { (2, 1) }, g.SelectedCells);
        Assert.Empty(g.SelectedRows);
    }

    [Fact]
    public void Cell_Unit_MultipleCtrl()
    {
        var g = MakeGrid();
        g.SelectionUnit = DataGridSelectionUnit.Cell;
        g.SelectionMode = DataGridSelectionMode.Multiple;
        g.ApplySelectionForTest(0, 0);
        g.ApplySelectionForTest(1, 1, ctrl: true);
        Assert.Equal(2, g.SelectedCells.Count);
        Assert.Contains((0, 0), g.SelectedCells);
        Assert.Contains((1, 1), g.SelectedCells);
    }

    [Fact]
    public void Column_Unit_SelectsColumn()
    {
        var g = MakeGrid();
        g.SelectionUnit = DataGridSelectionUnit.Column;
        g.ApplySelectionForTest(0, 1);
        Assert.Equal(new[] { 1 }, g.SelectedColumns);
        Assert.Empty(g.SelectedRows);
    }

    [Fact]
    public void Column_Unit_ShiftRange()
    {
        var g = MakeGrid();
        g.SelectionUnit = DataGridSelectionUnit.Column;
        g.SelectionMode = DataGridSelectionMode.Multiple;
        g.ApplySelectionForTest(0, 0); // anchor col 0
        g.ApplySelectionForTest(0, 1, shift: true);
        Assert.Equal(new[] { 0, 1 }, g.SelectedColumns);
    }

    [Fact]
    public void SelectedItems_ReturnsBoundRows()
    {
        var g = MakeGrid();
        g.SelectionMode = DataGridSelectionMode.Multiple;
        g.ApplySelectionForTest(0, 0);
        g.ApplySelectionForTest(2, 0, ctrl: true);
        Assert.Equal(2, g.SelectedItems.Count);
    }

    [Fact]
    public void SelectedIndex_CollapsesMultiToSingleRow()
    {
        var g = MakeGrid();
        g.SelectionMode = DataGridSelectionMode.Multiple;
        g.ApplySelectionForTest(0, 0);
        g.ApplySelectionForTest(2, 0, ctrl: true);
        Assert.Equal(2, g.SelectedRows.Count);

        g.SelectedIndex = 4;
        Assert.Equal(new[] { 4 }, g.SelectedRows);
        Assert.Equal(4, g.SelectedIndex);
    }

    [Fact]
    public void SelectionChanged_FiresWithPrimaryRow()
    {
        var g = MakeGrid();
        int fired = -99;
        g.SelectionChanged += i => fired = i;
        g.ApplySelectionForTest(2, 0);
        Assert.Equal(2, fired);
    }

    [Fact]
    public void AlternativeMode_Off_PaintsNoStripes()
    {
        var g = MakeGrid(6);
        g.AlternativeMode = false;
        var ctx = new RecordingDrawingContext();
        g.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 398));
        var stripe = ThemeManager.Current.Surface1;
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, stripe));
    }

    [Fact]
    public void MultipleRows_PaintsOneFillPerSelectedRow()
    {
        var g = MakeGrid(5);
        g.SelectionMode = DataGridSelectionMode.Multiple;
        g.SelectRows(0, 2, 4);
        var ctx = new RecordingDrawingContext();
        g.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 398));
        var sel = Color.Lerp(ThemeManager.Current.Surface3, ThemeManager.Current.Primary.Base, 0.28f);
        int fills = ctx.Rects.Count(r => r.Op == "FillRoundedRectTopBottom" && SameRgb(r.Color, sel));
        Assert.Equal(3, fills);
    }

    [Fact]
    public void Column_PaintsOneCellFillPerVisibleRow()
    {
        var g = MakeGrid(5);
        g.SelectionUnit = DataGridSelectionUnit.Column;
        g.SelectColumn(1);
        var ctx = new RecordingDrawingContext();
        g.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 398));
        var sel = Color.Lerp(ThemeManager.Current.Surface3, ThemeManager.Current.Primary.Base, 0.28f);
        int fills = ctx.Rects.Count(r => r.Op == "FillRoundedRectTopBottom" && SameRgb(r.Color, sel));
        Assert.Equal(5, fills); // one cell fill per visible row in the selected column
    }

    [Fact]
    public void AlternativeMode_On_PaintsStripes()
    {
        var g = MakeGrid(6); // default AlternativeMode == true
        var ctx = new RecordingDrawingContext();
        g.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 398));
        var stripe = ThemeManager.Current.Surface1;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, stripe));
    }

    [Fact]
    public void FocusOutline_RowUnit_SpansFullWidth()
    {
        var g = MakeGrid(5); // SelectionUnit defaults to Row
        g.SetFocusedCellForTest(1, 0);
        var ctx = new RecordingDrawingContext();
        g.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 398));
        // Row outline spans the whole grid width (~296), not a single ~149px column.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Thickness == 1f && r.W > 250);
    }

    [Fact]
    public void FocusOutline_CellUnit_SpansOneCell()
    {
        var g = MakeGrid(5);
        g.SelectionUnit = DataGridSelectionUnit.Cell;
        g.SetFocusedCellForTest(1, 0);
        var ctx = new RecordingDrawingContext();
        g.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 398));
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Thickness == 1f && r.W < 200);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Thickness == 1f && r.W > 250);
    }

    [Fact]
    public void FocusOutline_ColumnUnit_SpansRows()
    {
        var g = MakeGrid(5);
        g.SelectionUnit = DataGridSelectionUnit.Column;
        g.SetFocusedCellForTest(0, 1);
        var ctx = new RecordingDrawingContext();
        g.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 398));
        // Column outline is tall (5 rows × 36 ≈ 180), spanning the data rows, not one 36px cell.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Thickness == 1f && r.H > 100);
    }
}
