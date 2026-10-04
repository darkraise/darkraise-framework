namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridProgrammaticChecksTests
{
    public DataGridProgrammaticChecksTests() => ThemeManager.Initialize();

    private sealed record Row(string Name);

    private static DataGrid MakeGrid(params string[] names)
    {
        var grid = new DataGrid
        {
            Width = 300,
            Height = 300,
            ShowSelectionColumn = true,
        };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o).Name,
            }
        );
        grid.ItemsSource = names.Select(n => (object)new Row(n)).ToList();
        return grid;
    }

    [Fact]
    public void SetChecked_ReplacesTheSet_AndRaisesOnce()
    {
        var grid = MakeGrid("a", "b", "c");
        int raised = 0;
        grid.CheckedChanged += _ => raised++;
        grid.SetChecked([0, 2]);
        Assert.Equal(["a", "c"], grid.CheckedItems.Select(o => ((Row)o).Name));
        Assert.Equal(1, raised);
        grid.SetChecked([1]);
        Assert.Equal(["b"], grid.CheckedItems.Select(o => ((Row)o).Name));
        Assert.Equal(2, raised);
    }

    [Fact]
    public void SetChecked_SameSet_RaisesNothing()
    {
        var grid = MakeGrid("a", "b");
        grid.SetChecked([1]);
        int raised = 0;
        grid.CheckedChanged += _ => raised++;
        grid.SetChecked([1]);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void SetChecked_IgnoresRowsOutOfRange()
    {
        var grid = MakeGrid("a", "b");
        grid.SetChecked([-1, 1, 5]);
        Assert.True(grid.IsChecked(1));
        Assert.Single(grid.CheckedItems);
    }

    [Fact]
    public void ClearChecked_EmptiesTheSet()
    {
        var grid = MakeGrid("a", "b");
        grid.SetChecked([0, 1]);
        grid.ClearChecked();
        Assert.Empty(grid.CheckedItems);
    }

    [Fact]
    public void DisplayOrder_IsSourceOrder_WhenUnsorted()
    {
        var grid = MakeGrid("b", "a", "c");
        Assert.Equal([0, 1, 2], grid.DisplayOrder);
    }

    [Fact]
    public void DisplayOrder_FollowsTheSort()
    {
        var grid = MakeGrid("b", "a", "c");
        var name = grid.Columns.Single(c => c.Header == "Name");
        grid.SortBy(name, SortDirection.Ascending);
        Assert.Equal([1, 0, 2], grid.DisplayOrder);
        grid.SortBy(name, SortDirection.Descending);
        Assert.Equal([2, 0, 1], grid.DisplayOrder);
    }

    [Fact]
    public void DisplayOrder_ResetsWithANewSource()
    {
        var grid = MakeGrid("b", "a");
        grid.SortBy(grid.Columns.Single(c => c.Header == "Name"), SortDirection.Ascending);
        grid.ItemsSource = new List<object> { new Row("z"), new Row("y") };
        Assert.Equal([0, 1], grid.DisplayOrder);
    }
}
