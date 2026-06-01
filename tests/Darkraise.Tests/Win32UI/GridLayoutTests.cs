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
