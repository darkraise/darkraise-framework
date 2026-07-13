using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Tests.Win32UI;

public class GridLayoutTests
{
    private sealed class TestControl(int desiredWidth, int desiredHeight) : Control
    {
        public override Size MeasureOverride(Size available) => new(desiredWidth, desiredHeight);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "GridTestControl";
    }

    // ── Measure stub ──

    [Fact]
    public void Measure_PixelDefinitions_ReturnsDefinedSize()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Pixel(50));
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(100));

        var child = new TestControl(40, 30);
        grid.SetPosition(child, 0, 0);

        var result = grid.Measure([child], new Size(800, 600), Padding.Zero);

        Assert.Equal(100, result.Width);
        Assert.Equal(50, result.Height);
    }

    // ── Pixel sizing ──

    [Fact]
    public void Arrange_PixelRows_PositionsChildrenCorrectly()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Pixel(50));
        grid.RowDefinitions.Add(GridDefinition.Pixel(100));
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(200));

        var a = new TestControl(100, 30);
        var b = new TestControl(100, 30);
        grid.SetPosition(a, 0, 0);
        grid.SetPosition(b, 1, 0);

        grid.Arrange([a, b], new Rectangle(0, 0, 200, 150), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.Y);
        Assert.Equal(50, a.ArrangedBounds.Height);
        Assert.Equal(50, b.ArrangedBounds.Y);
        Assert.Equal(100, b.ArrangedBounds.Height);
    }

    [Fact]
    public void Arrange_PixelColumns_PositionsChildrenCorrectly()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Pixel(100));
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(80));
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(120));

        var a = new TestControl(50, 30);
        var b = new TestControl(50, 30);
        grid.SetPosition(a, 0, 0);
        grid.SetPosition(b, 0, 1);

        grid.Arrange([a, b], new Rectangle(0, 0, 200, 100), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.X);
        Assert.Equal(80, a.ArrangedBounds.Width);
        Assert.Equal(80, b.ArrangedBounds.X);
        Assert.Equal(120, b.ArrangedBounds.Width);
    }

    // ── Star sizing ──

    [Fact]
    public void Arrange_EqualStarColumns_SplitEvenly()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Star());
        grid.ColumnDefinitions.Add(GridDefinition.Star());
        grid.ColumnDefinitions.Add(GridDefinition.Star());

        var a = new TestControl(50, 30);
        var b = new TestControl(50, 30);
        grid.SetPosition(a, 0, 0);
        grid.SetPosition(b, 0, 1);

        grid.Arrange([a, b], new Rectangle(0, 0, 200, 100), Padding.Zero);

        Assert.Equal(100, a.ArrangedBounds.Width);
        Assert.Equal(100, b.ArrangedBounds.Width);
        Assert.Equal(100, b.ArrangedBounds.X);
    }

    [Fact]
    public void Arrange_WeightedStarColumns_ProportionalSplit()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Star());
        grid.ColumnDefinitions.Add(GridDefinition.Star(1f));
        grid.ColumnDefinitions.Add(GridDefinition.Star(2f));

        var a = new TestControl(50, 30);
        var b = new TestControl(50, 30);
        grid.SetPosition(a, 0, 0);
        grid.SetPosition(b, 0, 1);

        grid.Arrange([a, b], new Rectangle(0, 0, 300, 100), Padding.Zero);

        Assert.Equal(100, a.ArrangedBounds.Width);
        Assert.Equal(200, b.ArrangedBounds.Width);
    }

    // ── Accumulated-edge arrange (§M #40) ──

    [Fact]
    public void Arrange_ThreeStarColumns_NonDivisibleWidth_SharesExactEdgesAndSpansFullArea()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Pixel(50));
        grid.ColumnDefinitions.Add(GridDefinition.Star(5f));
        grid.ColumnDefinitions.Add(GridDefinition.Star(7f));
        grid.ColumnDefinitions.Add(GridDefinition.Star(1f));

        var a = new TestControl(10, 10);
        var b = new TestControl(10, 10);
        var c = new TestControl(10, 10);
        grid.SetPosition(a, 0, 0);
        grid.SetPosition(b, 0, 1);
        grid.SetPosition(c, 0, 2);

        grid.Arrange([a, b, c], new Rectangle(0, 0, 100, 50), Padding.Zero);

        Assert.Equal(a.ArrangedBounds.X + a.ArrangedBounds.Width, b.ArrangedBounds.X);
        Assert.Equal(b.ArrangedBounds.X + b.ArrangedBounds.Width, c.ArrangedBounds.X);
        Assert.Equal(0, a.ArrangedBounds.X);
        Assert.Equal(100, c.ArrangedBounds.X + c.ArrangedBounds.Width); // last track absorbs the residual
    }

    [Fact]
    public void Arrange_ThreeStarRows_NonDivisibleHeight_SharesExactEdgesAndSpansFullArea()
    {
        var grid = new GridLayout();
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(50));
        grid.RowDefinitions.Add(GridDefinition.Star(5f));
        grid.RowDefinitions.Add(GridDefinition.Star(7f));
        grid.RowDefinitions.Add(GridDefinition.Star(1f));

        var a = new TestControl(10, 10);
        var b = new TestControl(10, 10);
        var c = new TestControl(10, 10);
        grid.SetPosition(a, 0, 0);
        grid.SetPosition(b, 1, 0);
        grid.SetPosition(c, 2, 0);

        grid.Arrange([a, b, c], new Rectangle(0, 0, 50, 100), Padding.Zero);

        Assert.Equal(a.ArrangedBounds.Y + a.ArrangedBounds.Height, b.ArrangedBounds.Y);
        Assert.Equal(b.ArrangedBounds.Y + b.ArrangedBounds.Height, c.ArrangedBounds.Y);
        Assert.Equal(0, a.ArrangedBounds.Y);
        Assert.Equal(100, c.ArrangedBounds.Y + c.ArrangedBounds.Height); // last track absorbs the residual
    }

    [Fact]
    public void Arrange_SpanningStarCell_NonDivisibleWidth_WidthEqualsSumOfSharedTrackEdges()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Pixel(50));
        grid.ColumnDefinitions.Add(GridDefinition.Star(5f));
        grid.ColumnDefinitions.Add(GridDefinition.Star(7f));
        grid.ColumnDefinitions.Add(GridDefinition.Star(1f));

        var span = new TestControl(10, 10);
        var last = new TestControl(10, 10);
        grid.SetPosition(span, 0, 0, colSpan: 2);
        grid.SetPosition(last, 0, 2);

        grid.Arrange([span, last], new Rectangle(0, 0, 100, 50), Padding.Zero);

        // The spanning cell's width must equal the sum of its two tracks' rounded, shared-edge extents —
        // not an independently re-rounded sum of the raw float widths (that reintroduces the seam).
        Assert.Equal(last.ArrangedBounds.X, span.ArrangedBounds.X + span.ArrangedBounds.Width);
        Assert.Equal(100, last.ArrangedBounds.X + last.ArrangedBounds.Width);
    }

    // ── Auto sizing ──

    [Fact]
    public void Arrange_AutoRow_SizesToContent()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Auto);
        grid.ColumnDefinitions.Add(GridDefinition.Star());

        var child = new TestControl(100, 45);
        grid.SetPosition(child, 0, 0);

        grid.Arrange([child], new Rectangle(0, 0, 200, 300), Padding.Zero);

        Assert.Equal(45, child.ArrangedBounds.Height);
    }

    // ── Mixed pixel + star ──

    [Fact]
    public void Arrange_MixedPixelAndStar_StarGetsRemaining()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Star());
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(60));
        grid.ColumnDefinitions.Add(GridDefinition.Star());

        var a = new TestControl(50, 30);
        var b = new TestControl(50, 30);
        grid.SetPosition(a, 0, 0);
        grid.SetPosition(b, 0, 1);

        grid.Arrange([a, b], new Rectangle(0, 0, 200, 100), Padding.Zero);

        Assert.Equal(60, a.ArrangedBounds.Width);
        Assert.Equal(140, b.ArrangedBounds.Width);
        Assert.Equal(60, b.ArrangedBounds.X);
    }

    // ── Spanning ──

    [Fact]
    public void Arrange_ColumnSpan_MergesCells()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Pixel(50));
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(100));
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(100));

        var child = new TestControl(50, 30);
        grid.SetPosition(child, 0, 0, colSpan: 2);

        grid.Arrange([child], new Rectangle(0, 0, 200, 50), Padding.Zero);

        Assert.Equal(200, child.ArrangedBounds.Width);
    }

    [Fact]
    public void Arrange_RowSpan_MergesCells()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Pixel(40));
        grid.RowDefinitions.Add(GridDefinition.Pixel(60));
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(200));

        var child = new TestControl(50, 30);
        grid.SetPosition(child, 0, 0, rowSpan: 2);

        grid.Arrange([child], new Rectangle(0, 0, 200, 100), Padding.Zero);

        Assert.Equal(100, child.ArrangedBounds.Height);
    }

    // ── Padding ──

    [Fact]
    public void Arrange_WithPadding_ReducesAvailableArea()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Star());
        grid.ColumnDefinitions.Add(GridDefinition.Star());

        var child = new TestControl(50, 30);
        grid.SetPosition(child, 0, 0);

        grid.Arrange([child], new Rectangle(0, 0, 200, 100), new Padding(10));

        Assert.Equal(10, child.ArrangedBounds.X);
        Assert.Equal(10, child.ArrangedBounds.Y);
        Assert.Equal(180, child.ArrangedBounds.Width);
        Assert.Equal(80, child.ArrangedBounds.Height);
    }

    // ── No definitions fallback ──

    [Fact]
    public void Arrange_NoDefinitions_SingleCellFillsAll()
    {
        var grid = new GridLayout();

        var child = new TestControl(50, 30);
        grid.SetPosition(child, 0, 0);

        grid.Arrange([child], new Rectangle(0, 0, 200, 100), Padding.Zero);

        Assert.Equal(0, child.ArrangedBounds.X);
        Assert.Equal(0, child.ArrangedBounds.Y);
        Assert.Equal(200, child.ArrangedBounds.Width);
        Assert.Equal(100, child.ArrangedBounds.Height);
    }

    // ── Invisible children ──

    [Fact]
    public void Arrange_InvisibleChildren_AreSkipped()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Pixel(50));
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(200));

        var child = new TestControl(50, 30) { Visible = false };
        grid.SetPosition(child, 0, 0);

        grid.Arrange([child], new Rectangle(0, 0, 200, 50), Padding.Zero);

        Assert.Equal(Rectangle.Empty, child.ArrangedBounds);
    }

    // ── Unbounded measure guard (CL-7) ──

    [Fact]
    public void Measure_FullWeightStarColumn_Unbounded_ReturnsFiniteNaturalSize()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Star());
        grid.ColumnDefinitions.Add(GridDefinition.Star());

        var child = new TestControl(120, 45);
        grid.SetPosition(child, 0, 0);

        var size = grid.Measure([child], new Size(int.MaxValue, int.MaxValue), Padding.Zero);

        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(120, size.Width); // Star column/row fall back to the child's own hug size when unbounded
        Assert.Equal(45, size.Height);
    }

    [Fact]
    public void Measure_StarAndAutoMix_Unbounded_TotalStaysNonNegativeAndFinite()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Star());
        grid.ColumnDefinitions.Add(GridDefinition.Auto);
        grid.ColumnDefinitions.Add(GridDefinition.Star());

        var auto = new TestControl(40, 20);
        var star = new TestControl(90, 30);
        grid.SetPosition(auto, 0, 0);
        grid.SetPosition(star, 0, 1);

        var size = grid.Measure([auto, star], new Size(int.MaxValue, int.MaxValue), Padding.Zero);

        Assert.True(size.Width >= 0, $"width must not wrap negative, was {size.Width}");
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.True(size.Height >= 0, $"height must not wrap negative, was {size.Height}");
        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(40 + 90, size.Width); // Auto column (40) + Star column falling back to its own hug width (90)
        Assert.Equal(30, size.Height); // the single Star row falls back to the tallest child in it
    }

    [Fact]
    public void Measure_OnlyWidthUnbounded_RowStarAxisStaysBoundedAndUnaffected()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Star());
        grid.ColumnDefinitions.Add(GridDefinition.Star());

        var child = new TestControl(70, 25);
        grid.SetPosition(child, 0, 0);

        var size = grid.Measure([child], new Size(int.MaxValue, 200), Padding.Zero);

        Assert.Equal(70, size.Width); // column Star axis is unbounded -> falls back to the child's hug width
        Assert.Equal(200, size.Height); // row Star axis is bounded -> distributes the full 200px as before
    }

    // ── Edge monotonicity under pathological sub-pixel star weights ──

    // Regression: 11 tracks at weight 9.5 + 1 at weight 0.5 over an area of exactly 105px makes each of the
    // 11 tracks resolve to 9.5px (rounds to 10, ToEven) and the last to 0.5px. The interior edge chain
    // accumulates 11 * 10 = 110, overshooting the anchored final edge (origin + round(105.0) = 105) by 5px —
    // before the BuildEdges monotonicity clamp this produced a negative-width last cell.
    [Fact]
    public void Arrange_PathologicalSubPixelStarWeights_LastCellNonNegativeAndEdgesMonotonic()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Pixel(50));
        for (int i = 0; i < 11; i++)
            grid.ColumnDefinitions.Add(GridDefinition.Star(9.5f));
        grid.ColumnDefinitions.Add(GridDefinition.Star(0.5f));

        var children = new TestControl[12];
        for (int i = 0; i < 12; i++)
        {
            children[i] = new TestControl(1, 1);
            grid.SetPosition(children[i], 0, i);
        }

        grid.Arrange(children, new Rectangle(0, 0, 105, 50), Padding.Zero);

        Assert.True(
            children[11].ArrangedBounds.Width >= 0,
            $"last cell width must not be negative, was {children[11].ArrangedBounds.Width}"
        );

        for (int i = 0; i < 11; i++)
        {
            Assert.True(children[i].ArrangedBounds.Width >= 0, $"cell {i} width must not be negative");
            // Cells share the same edge array — this cell's right edge is the literal same int as the
            // next cell's left edge, which only holds if BuildEdges kept the array monotonic.
            Assert.Equal(children[i + 1].ArrangedBounds.X, children[i].ArrangedBounds.X + children[i].ArrangedBounds.Width);
        }
    }

    // ── Instance-scoped positions ──

    [Fact]
    public void SetPosition_IsInstanceScoped()
    {
        var grid1 = new GridLayout();
        var grid2 = new GridLayout();

        var child = new TestControl(50, 30);
        grid1.SetPosition(child, 2, 3);

        var pos1 = grid1.GetPosition(child);
        var pos2 = grid2.GetPosition(child);

        Assert.Equal(2, pos1.Row);
        Assert.Equal(3, pos1.Col);
        // Not visible to grid2 — returns default (0, 0, 1, 1)
        Assert.Equal(0, pos2.Row);
        Assert.Equal(0, pos2.Col);
    }
}
