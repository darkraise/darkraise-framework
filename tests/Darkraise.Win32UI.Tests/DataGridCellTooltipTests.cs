namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridCellTooltipTests
{
    public DataGridCellTooltipTests() => ThemeManager.Initialize();

    // Two columns of 150: the first names the row and has a tooltip, the second has none.
    private static DataGrid Grid()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = item => (string)item,
                TooltipGetter = item => "full " + (string)item,
            }
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Other",
                Flex = 1,
                ValueGetter = _ => "x",
            }
        );
        grid.ItemsSource = new List<object> { "a", "b" };
        grid.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(1, 1, 298, 198));
        return grid;
    }

    private static int RowY(DataGrid grid, int row) => grid.HeaderHeight + grid.RowHeight * row + grid.RowHeight / 2;

    [Fact]
    public void HoveringACell_ShowsItsColumnsTooltip_PerRow()
    {
        var grid = Grid();

        grid.RouteMouseMoveForTest(20, RowY(grid, 0));
        Assert.Equal("full a", grid.CellTooltipForTest?.Text);
        Assert.Same(grid, grid.CellTooltipForTest!.Target);
        Assert.True(
            grid.CellTooltipForTest.IsHoverPendingForTest || grid.CellTooltipForTest.IsOpen,
            "the pointer is already in the grid, so the dwell must start now"
        );

        grid.RouteMouseMoveForTest(20, RowY(grid, 1));
        Assert.Equal("full b", grid.CellTooltipForTest.Text);
    }

    [Fact]
    public void ACellWithoutATooltip_TheHeader_AndLeaving_DetachIt()
    {
        var grid = Grid();

        grid.RouteMouseMoveForTest(20, RowY(grid, 0));
        grid.RouteMouseMoveForTest(250, RowY(grid, 0));
        Assert.Null(grid.CellTooltipForTest!.Target);

        grid.RouteMouseMoveForTest(20, RowY(grid, 0));
        grid.RouteMouseMoveForTest(20, grid.HeaderHeight / 2);
        Assert.Null(grid.CellTooltipForTest.Target);

        grid.RouteMouseMoveForTest(20, RowY(grid, 0));
        grid.OnMouseLeave();
        Assert.Null(grid.CellTooltipForTest.Target);
    }
}
