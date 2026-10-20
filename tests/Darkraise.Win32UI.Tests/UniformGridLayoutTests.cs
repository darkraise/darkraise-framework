namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

public class UniformGridLayoutTests
{
    private sealed class TestControl(int desiredWidth, int desiredHeight) : Control
    {
        public override Size MeasureOverride(Size available) => new(desiredWidth, desiredHeight);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "UniformGridTestControl";
    }

    private static List<TestControl> MakeChildren(int count, int w = 0, int h = 0)
    {
        var list = new List<TestControl>();
        for (int i = 0; i < count; i++)
            list.Add(new TestControl(w, h));
        return list;
    }

    // ── Columns-from-width (WO-2) ──

    [Fact]
    public void Arrange_CellWidthSet_DerivesFiveColumnsAtMockupWidth()
    {
        // Mirrors the mockup's S02 gallery grid (docs/ux/mockups/index.html:717 in the modder repo):
        // a 1280px screen with 20px horizontal padding leaves 1240px content width; at gap 12 and a
        // 238px cell, 5 columns fit: floor((1240 + 12) / (238 + 12)) = floor(5.008) = 5, matching the
        // mockup's authored `grid-template-columns: repeat(5, 1fr)`.
        var grid = new UniformGridLayout
        {
            CellWidth = 238,
            HSpacing = 12,
            VSpacing = 12,
        };
        var children = MakeChildren(12, 200, 300);

        grid.Arrange(children, new Rectangle(0, 0, 1240, 900), Padding.Zero);

        Assert.Equal(0, children[0].ArrangedBounds.X);
        Assert.Equal(4 * (children[0].ArrangedBounds.Width + 12), children[4].ArrangedBounds.X);
        Assert.Equal(0, children[5].ArrangedBounds.X); // item 5 wraps to column 0 of row 1
        Assert.True(children[5].ArrangedBounds.Y > children[0].ArrangedBounds.Y);
    }

    [Fact]
    public void Arrange_CellWidthSet_ColumnWidthMatchesEvenDivision()
    {
        var grid = new UniformGridLayout
        {
            CellWidth = 238,
            HSpacing = 12,
            VSpacing = 12,
        };
        var children = MakeChildren(2);

        grid.Arrange(children, new Rectangle(0, 0, 1240, 900), Padding.Zero);

        // 5 columns over 1240 width, 4 internal 12px gaps: (1240 - 48) / 5 = 238.4 -> int cellW 238.
        Assert.Equal(238, children[0].ArrangedBounds.Width);
    }

    [Fact]
    public void Arrange_NarrowWidth_FloorsToOneColumn()
    {
        var grid = new UniformGridLayout { CellWidth = 240, HSpacing = 12 };
        var child = new TestControl(0, 0);

        grid.Arrange([child], new Rectangle(0, 0, 150, 100), Padding.Zero);

        Assert.Equal(0, child.ArrangedBounds.X);
        Assert.Equal(150, child.ArrangedBounds.Width);
    }

    [Fact]
    public void Arrange_CellWidthZero_PreservesNearSquareDefault()
    {
        // Non-regression: CellWidth left at 0 (the default) must keep deriving a near-square grid
        // from the child count exactly as before this task — 4 items -> 2x2.
        var grid = new UniformGridLayout();
        var children = MakeChildren(4);

        grid.Arrange(children, new Rectangle(0, 0, 200, 200), Padding.Zero);

        Assert.Equal(100, children[0].ArrangedBounds.Width);
        Assert.Equal(100, children[1].ArrangedBounds.X);
        Assert.Equal(100, children[2].ArrangedBounds.Y);
    }

    [Fact]
    public void Arrange_AnExplicitSizeBeatsTheStretch_AtTheCellStart_AndCappedAtIt()
    {
        var grid = new UniformGridLayout { Columns = 3 };
        var tall = new TestControl(0, 40) { Height = 40 };
        var narrow = new TestControl(60, 0) { Width = 60 };
        var tooWide = new TestControl(150, 0) { Width = 150 };

        grid.Arrange([tall, narrow, tooWide], new Rectangle(0, 0, 300, 100), Padding.Zero);

        // Three 100 x 100 cells. Only the explicit axis keeps its size; the other still fills the cell.
        Assert.Equal(new Rectangle(0, 0, 100, 40), tall.ArrangedBounds);
        Assert.Equal(new Rectangle(100, 0, 60, 100), narrow.ArrangedBounds);
        Assert.Equal(new Rectangle(200, 0, 100, 100), tooWide.ArrangedBounds);
    }

    [Fact]
    public void Arrange_AnExplicitHeightTallerThanTheCell_IsCappedAtTheCell()
    {
        var grid = new UniformGridLayout { Columns = 2 };
        var tooTall = new TestControl(0, 150) { Height = 150 };
        var fits = new TestControl(0, 40) { Height = 40 };

        grid.Arrange([tooTall, fits], new Rectangle(0, 0, 200, 100), Padding.Zero);

        // One row of two 100 x 100 cells.
        Assert.Equal(new Rectangle(0, 0, 100, 100), tooTall.ArrangedBounds);
        Assert.Equal(new Rectangle(100, 0, 100, 40), fits.ArrangedBounds);
    }

    [Fact]
    public void Arrange_AnExplicitSizeWithAMargin_SitsAtTheMarginInsetCellStart()
    {
        var grid = new UniformGridLayout { Columns = 2 };
        var sized = new TestControl(60, 40)
        {
            Width = 60,
            Height = 40,
            Margin = new Margin(5, 6, 7, 8),
        };
        var tooWide = new TestControl(150, 0) { Width = 150, Margin = new Margin(10, 0, 10, 0) };

        grid.Arrange([sized, tooWide], new Rectangle(0, 0, 200, 100), Padding.Zero);

        Assert.Equal(new Rectangle(5, 6, 60, 40), sized.ArrangedBounds);
        // The second cell is 100..200; the margin leaves 110..190, and the explicit width is capped there.
        Assert.Equal(new Rectangle(110, 0, 80, 100), tooWide.ArrangedBounds);
    }

    [Fact]
    public void Measure_CellWidthSet_ReportsHeightForComputedRowCount()
    {
        var grid = new UniformGridLayout
        {
            CellWidth = 238,
            HSpacing = 12,
            VSpacing = 12,
        };
        var children = MakeChildren(12, 0, 300);

        var result = grid.Measure(children, new Size(1240, 10000), Padding.Zero);

        // 12 items / 5 columns -> 3 rows; height = 3*300 + 2*12 (VSpacing between the 3 rows).
        Assert.Equal(3 * 300 + 2 * 12, result.Height);
    }

    // ── Unbounded measure guard (CL-7) ──

    [Fact]
    public void Measure_Unbounded_NearSquareDefault_ReturnsNaturalSizeFromCellContent()
    {
        var grid = new UniformGridLayout();
        var children = MakeChildren(4, 60, 30);

        var size = grid.Measure(children, new Size(int.MaxValue, int.MaxValue), Padding.Zero);

        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(120, size.Width); // 2 cols x 60 natural cell width (near-square derives 2x2 for 4 items)
        Assert.Equal(60, size.Height); // 2 rows x 30 natural cell height
    }
}
