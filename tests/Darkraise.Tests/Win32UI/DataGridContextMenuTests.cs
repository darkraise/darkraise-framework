namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridContextMenuTests
{
    public DataGridContextMenuTests() => ThemeManager.Initialize();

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

    [Fact]
    public void Context_CarriesCellRowColumnAndData()
    {
        var grid = MakeGrid();
        var ctx = grid.BuildCellContextForTest(2, 1);

        Assert.Same(grid, ctx.Grid);
        Assert.Equal(2, ctx.RowIndex);
        Assert.Equal(1, ctx.ColumnIndex);
        Assert.Same(grid.Columns[1], ctx.Column);
        Assert.Equal("R2", ctx.CellValue); // the Role cell of row 2
        Assert.Equal("N2", ((Row)ctx.RowItem!).Name); // the row item
        Assert.Equal(5, ctx.Items.Count); // the entire grid data
    }

    [Fact]
    public void Context_SortedGrid_UsesSourceRow()
    {
        var grid = MakeGrid();
        grid.SortColumnForTest(0, SortDirection.Descending); // display order reversed
        var ctx = grid.BuildCellContextForTest(0, 0); // top display row == last source row
        Assert.Equal(4, ctx.RowIndex); // source index, not display
        Assert.Equal("N4", ((Row)ctx.RowItem!).Name);
    }

    [Fact]
    public void RightClick_FiresEvent_AndInvokesBuilder_WithSameContext()
    {
        var grid = MakeGrid();
        DataGridCellContext? fromEvent = null,
            fromBuilder = null;
        grid.CellRightClicked += c => fromEvent = c;
        grid.CellContextMenu = c =>
        {
            fromBuilder = c;
            return null;
        };

        grid.OnMouseDown(MouseButton.Right, 50, 1 + grid.HeaderHeight + grid.RowHeight + 5); // row 1, column 0

        Assert.NotNull(fromEvent);
        Assert.NotNull(fromBuilder);
        Assert.Same(fromEvent, fromBuilder);
        Assert.Equal(1, fromEvent!.RowIndex);
        Assert.Equal(0, fromEvent.ColumnIndex);
    }

    [Fact]
    public void RightClick_SelectsRowUnderCursor()
    {
        var grid = MakeGrid();
        grid.OnMouseDown(MouseButton.Right, 50, 1 + grid.HeaderHeight + grid.RowHeight + 5); // row 1
        Assert.Equal(1, grid.SelectedIndex);
    }

    [Fact]
    public void RightClick_InsideMultiSelection_KeepsSelection()
    {
        var grid = MakeGrid();
        grid.SelectionMode = DataGridSelectionMode.Multiple;
        grid.SelectRows(0, 1, 2);
        grid.OnMouseDown(MouseButton.Right, 50, 1 + grid.HeaderHeight + grid.RowHeight + 5); // row 1, already selected
        Assert.Equal(3, grid.SelectedRows.Count); // selection preserved
    }

    [Fact]
    public void RightClick_BelowRows_ReportsNoRow()
    {
        var grid = MakeGrid(2);
        int reported = -99;
        grid.RowRightClicked += i => reported = i;
        grid.OnMouseDown(MouseButton.Right, 50, 1 + grid.HeaderHeight + 5 * grid.RowHeight); // well below 2 rows
        Assert.Equal(-1, reported);
    }
}
