namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Layout;

public class GridLayoutMarginTests
{
    private static GridLayout AutoGrid(int columns)
    {
        var grid = new GridLayout();
        for (int i = 0; i < columns; i++)
            grid.ColumnDefinitions.Add(GridDefinition.Auto);
        grid.RowDefinitions.Add(GridDefinition.Auto);
        return grid;
    }

    [Fact]
    public void AnAutoCell_SizesToTheChildPlusItsMargin()
    {
        var grid = AutoGrid(1);
        var child = new LayoutProbe(40, 30) { Margin = new Margin(5, 6, 7, 8) };
        grid.SetPosition(child, 0, 0);

        var size = grid.Measure([child], new Size(400, 300), Padding.Zero);

        Assert.Equal(new Size(52, 44), size);
        Assert.Equal(new Size(40, 286), child.LastAvailable);
    }

    [Fact]
    public void AnAutoCell_PlacesTheChildInsideItsMargin()
    {
        var grid = AutoGrid(1);
        var child = new LayoutProbe(40, 30) { Margin = new Margin(5, 6, 7, 8) };
        grid.SetPosition(child, 0, 0);

        grid.Arrange([child], new Rectangle(0, 0, 400, 300), Padding.Zero);

        Assert.Equal(new Rectangle(5, 6, 40, 30), child.ArrangedBounds);
    }

    [Fact]
    public void ASpannedChild_SizesItsStartTrack_AndSitsInsideItsMarginAcrossTheSpan()
    {
        var grid = AutoGrid(2);
        var child = new LayoutProbe(30, 10) { Margin = new Margin(10, 0, 10, 0) };
        grid.SetPosition(child, 0, 0, rowSpan: 1, colSpan: 2);

        var size = grid.Measure([child], new Size(400, 300), Padding.Zero);
        Assert.Equal(new Size(50, 10), size);
        Assert.Equal(new Size(30, 300), child.LastAvailable);

        grid.Arrange([child], new Rectangle(0, 0, 400, 300), Padding.Zero);
        Assert.Equal(new Rectangle(10, 0, 30, 10), child.ArrangedBounds);
    }

    [Fact]
    public void APixelCell_DeflatesItsChildByTheMargin()
    {
        var grid = new GridLayout();
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(100));
        grid.RowDefinitions.Add(GridDefinition.Pixel(50));
        var child = new LayoutProbe(10, 10) { Margin = new Margin(4) };
        grid.SetPosition(child, 0, 0);

        grid.Arrange([child], new Rectangle(0, 0, 100, 50), Padding.Zero);

        Assert.Equal(new Rectangle(4, 4, 92, 42), child.ArrangedBounds);
    }

    [Fact]
    public void AnUnboundedStarTrack_SizesToTheChildPlusItsMargin_AndStaysUnbounded()
    {
        var grid = new GridLayout();
        grid.ColumnDefinitions.Add(GridDefinition.Star());
        grid.RowDefinitions.Add(GridDefinition.Pixel(40));
        var child = new LayoutProbe(40, 30) { Margin = new Margin(5) };
        grid.SetPosition(child, 0, 0);

        var size = grid.Measure([child], new Size(int.MaxValue, 300), Padding.Zero);

        Assert.Equal(new Size(50, 40), size);
        Assert.Equal(new Size(int.MaxValue, 290), child.LastAvailable);
    }
}
