namespace Darkraise.Win32UI.Tests;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridRowClickTests
{
    public DataGridRowClickTests() => ThemeManager.Initialize();

    private sealed record Row(string Name, int Rank);

    private static DataGrid MakeGrid()
    {
        var grid = new DataGrid { Width = 400, Height = 300 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o).Name,
                SortKey = o => ((Row)o).Name,
            }
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Rank",
                Flex = 1,
                ValueGetter = o => ((Row)o).Rank.ToString(CultureInfo.InvariantCulture),
                SortKey = o => ((Row)o).Rank,
            }
        );
        grid.ItemsSource = new List<object> { new Row("alpha", 3), new Row("bravo", 1), new Row("charlie", 2) };
        return grid;
    }

    private static int RowY(DataGrid grid, int displayRow) =>
        grid.HeaderHeight + displayRow * grid.RowHeight + grid.RowHeight / 2;

    [Fact]
    public void SinglePress_OnBodyRow_RaisesRowClickedWithSourceIndex()
    {
        var grid = MakeGrid();
        var clicked = new List<int>();
        var doubled = new List<int>();
        grid.RowClicked += clicked.Add;
        grid.RowDoubleClicked += doubled.Add;

        grid.RouteLeftClickForTest(20, RowY(grid, 1));

        Assert.Equal(new[] { 1 }, clicked);
        Assert.Empty(doubled);
        Assert.Equal(new[] { 1 }, grid.SelectedRows);
    }

    [Fact]
    public void TwoPresses_OnTheSameCell_RaiseClickedThenDoubleClicked()
    {
        var grid = MakeGrid();
        var events = new List<string>();
        grid.RowClicked += i => events.Add($"click {i}");
        grid.RowDoubleClicked += i => events.Add($"double {i}");

        grid.RouteLeftClickForTest(20, RowY(grid, 2));
        grid.RouteLeftClickForTest(20, RowY(grid, 2));

        Assert.Equal(new[] { "click 2", "double 2" }, events);
    }

    [Fact]
    public void AfterASort_TheEventsCarryTheSourceIndex()
    {
        var grid = MakeGrid();
        grid.SortBy(1, SortDirection.Ascending); // Rank asc: bravo (src 1), charlie (src 2), alpha (src 0)
        var clicked = new List<int>();
        var doubled = new List<int>();
        grid.RowClicked += clicked.Add;
        grid.RowDoubleClicked += doubled.Add;

        grid.RouteLeftClickForTest(20, RowY(grid, 0));
        grid.RouteLeftClickForTest(20, RowY(grid, 0));

        Assert.Equal(new[] { 1 }, clicked);
        Assert.Equal(new[] { 1 }, doubled);
    }

    [Fact]
    public void HeaderAndEmptySpace_RaiseNeither()
    {
        var grid = MakeGrid();
        int raised = 0;
        grid.RowClicked += _ => raised++;
        grid.RowDoubleClicked += _ => raised++;

        grid.RouteLeftClickForTest(20, grid.HeaderHeight / 2);
        grid.RouteLeftClickForTest(20, RowY(grid, 5));

        Assert.Equal(0, raised);
    }

    [Fact]
    public void AFocusableHostedControl_OwnsThePress()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(new DataGridColumn { Header = "Sel" }.WithCellControl(_ => new CheckBox()));
        grid.ItemsSource = new List<object> { new Row("alpha", 1) };
        grid.PaintContentForTest(new RecordingDrawingContext(), new Darkraise.Win32UI.Layout.Rectangle(1, 1, 298, 198));
        int raised = 0;
        grid.RowClicked += _ => raised++;

        grid.RouteLeftClickForTest(20, grid.HeaderHeight + grid.RowHeight / 2);

        Assert.Equal(0, raised);
    }
}
