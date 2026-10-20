namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridVerticalOffsetTests
{
    public DataGridVerticalOffsetTests() => ThemeManager.Initialize();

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

    private static void Paint(DataGrid grid) =>
        VisualTreeRenderer.Render(grid, new RecordingDrawingContext(), grid.Width, grid.Height);

    [Fact]
    public void VerticalOffset_IsTheScrollOffset()
    {
        var grid = Grid(50);
        Assert.Equal(0, grid.VerticalOffset);
        grid.ScrollIntoView(40);
        Assert.True(grid.VerticalOffset > 0);
        Assert.Equal(grid.ScrollOffsetForTest, grid.VerticalOffset);
    }

    [Fact]
    public void SettingIt_JumpsThereWithoutAnimation()
    {
        var grid = Grid(50);
        grid.VerticalOffset = 500;
        Assert.Equal(500, grid.VerticalOffset);
        Assert.False(grid.IsScrollAnimatingForTest);
    }

    [Fact]
    public void SettingIt_ClampsToTheScrollRange()
    {
        var grid = Grid(50);
        grid.ScrollIntoView(49);
        var max = grid.VerticalOffset;
        grid.VerticalOffset = 0;
        grid.VerticalOffset = max + 1000;
        Assert.Equal(max, grid.VerticalOffset);
        grid.VerticalOffset = -5;
        Assert.Equal(0, grid.VerticalOffset);
    }

    [Fact]
    public void SetBeforeTheGridHasALayout_ItIsAppliedClampedOnTheFirstPaint()
    {
        var grid = Grid(50, height: 0);
        grid.VerticalOffset = 500;
        Assert.Equal(0, grid.VerticalOffset);
        grid.Height = 200;
        Paint(grid);
        Assert.Equal(500, grid.VerticalOffset);

        var far = Grid(50, height: 0);
        far.VerticalOffset = 100_000;
        far.Height = 200;
        Paint(far);
        var applied = far.VerticalOffset;
        far.ScrollIntoView(49);
        Assert.Equal(applied, far.VerticalOffset);
    }

    [Fact]
    public void ANewItemsSource_DropsAnOffsetStillWaiting()
    {
        var grid = Grid(50, height: 0);
        grid.VerticalOffset = 500;
        grid.ItemsSource = Enumerable.Range(0, 50).Select(i => new Row($"M{i}")).ToList();
        grid.Height = 200;
        Paint(grid);
        Assert.Equal(0, grid.VerticalOffset);
    }

    [Fact]
    public void TheNewerOfAWaitingOffsetAndAWaitingRow_Wins()
    {
        var offsetLast = Grid(50, height: 0);
        offsetLast.ScrollIntoView(40);
        offsetLast.VerticalOffset = 36;
        offsetLast.Height = 200;
        Paint(offsetLast);
        Assert.Equal(36, offsetLast.VerticalOffset);

        var rowLast = Grid(50, height: 0);
        rowLast.VerticalOffset = 36;
        rowLast.ScrollIntoView(40);
        rowLast.Height = 200;
        Paint(rowLast);
        Assert.True(rowLast.VerticalOffset > 36);
        Assert.True(40 * rowLast.RowHeight >= rowLast.VerticalOffset);
    }
}
