namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;

/// <summary>Unbounded measure guard (CL-7) for the equal-column <see cref="Grid"/> primitive.</summary>
public class GridPrimitiveMeasureTests
{
    [Fact]
    public void MeasureOverride_Unbounded_ReturnsNaturalWidthFromColumnContent()
    {
        var grid = new Grid { Cols = Grid.GridCols.Cols2, Gap = Grid.GridGap.None };
        grid.Add(new Marker { FixedMeasure = new Size(50, 20) }); // row0 col0
        grid.Add(new Marker { FixedMeasure = new Size(80, 25) }); // row0 col1
        grid.Add(new Marker { FixedMeasure = new Size(60, 15) }); // row1 col0 (wraps)

        var size = grid.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        // col0 natural width = max(50, 60) = 60; col1 natural width = 80 (only one child there)
        Assert.Equal(60 + 80, size.Width);
        Assert.Equal(40, size.Height); // row heights unaffected by the width guard: 25 (row0) + 15 (row1)
    }

    [Fact]
    public void MeasureOverride_Bounded_ReturnsContentWidthFromAvailable_Unaffected()
    {
        var grid = new Grid { Cols = Grid.GridCols.Cols2, Gap = Grid.GridGap.None };
        grid.Add(new Marker { FixedMeasure = new Size(50, 20) });
        grid.Add(new Marker { FixedMeasure = new Size(80, 25) });

        var size = grid.MeasureOverride(new Size(300, 500));

        Assert.Equal(300, size.Width); // bounded: fills the available width exactly as before this task
        Assert.Equal(25, size.Height);
    }
}
