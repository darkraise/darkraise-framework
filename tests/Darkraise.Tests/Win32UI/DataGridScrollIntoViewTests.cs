namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridScrollIntoViewTests
{
    public DataGridScrollIntoViewTests() => ThemeManager.Initialize();

    private sealed record Row(string Name);

    private static DataGrid Grid(int rows, int height = 200)
    {
        var grid = new DataGrid { Width = 300, Height = height };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o!).Name,
            }
        );
        grid.ItemsSource = Enumerable.Range(0, rows).Select(i => new Row($"N{i}")).ToList();
        return grid;
    }

    [Fact]
    public void ARowBelowTheView_ScrollsIntoIt()
    {
        var grid = Grid(50);
        grid.ScrollIntoView(40);
        Assert.True(grid.ScrollOffsetForTest > 0);
        Assert.True(40 * grid.RowHeight >= grid.ScrollOffsetForTest);
        Assert.True(41 * grid.RowHeight <= grid.ScrollOffsetForTest + 200);
    }

    [Fact]
    public void AVisibleRow_LeavesTheScrollAlone()
    {
        var grid = Grid(50);
        grid.ScrollIntoView(1);
        Assert.Equal(0, grid.ScrollOffsetForTest);
    }

    [Fact]
    public void AGridWithNoHeight_ScrollsOnItsFirstPaintWithOne()
    {
        // A tab body asked to show a row before its first layout: the request must survive until the grid has a size.
        var grid = Grid(50, height: 0);
        grid.ScrollIntoView(40);
        Assert.Equal(0, grid.ScrollOffsetForTest);
        grid.Height = 200;
        VisualTreeRenderer.Render(grid, new RecordingDrawingContext(), grid.Width, grid.Height);
        Assert.True(grid.ScrollOffsetForTest > 0);
        Assert.True(40 * grid.RowHeight >= grid.ScrollOffsetForTest);
    }
}
