namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridScrollOnSelectTests
{
    public DataGridScrollOnSelectTests() => ThemeManager.Initialize();

    // A short grid over many rows so the content overflows and MaxScroll > 0.
    private static DataGrid ScrollableGrid()
    {
        var grid = new DataGrid { Width = 200, Height = 100 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "N",
                Flex = 1,
                ValueGetter = o => (string)o,
            }
        );
        var rows = new List<object>();
        for (int i = 0; i < 30; i++)
            rows.Add($"r{i}");
        grid.ItemsSource = rows;
        return grid;
    }

    [Fact]
    public void SelectRows_SelectAll_DoesNotScroll()
    {
        var grid = ScrollableGrid();
        Assert.Equal(0, grid.ScrollOffsetForTest);

        grid.SelectRows(Enumerable.Range(0, 30).ToArray()); // header select-all

        Assert.Equal(0, grid.ScrollOffsetForTest); // stays at the current scroll position
        Assert.Equal(30, grid.SelectedRows.Count); // selection still applied
    }

    [Fact]
    public void SelectRows_SingleFarRow_DoesNotScroll()
    {
        var grid = ScrollableGrid();
        grid.SelectRows(29);
        Assert.Equal(0, grid.ScrollOffsetForTest);
        Assert.Equal(new[] { 29 }, grid.SelectedRows);
    }
}
