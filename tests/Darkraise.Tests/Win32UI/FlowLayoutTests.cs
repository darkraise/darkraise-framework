using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Tests.Win32UI;

public class FlowLayoutTests
{
    private sealed class TestControl(int desiredWidth, int desiredHeight) : Control
    {
        public override Size MeasureOverride(Size available) => new(desiredWidth, desiredHeight);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "FlowTestControl";
    }

    // ── Single row — no wrapping ──

    [Fact]
    public void Arrange_SingleRow_PlacesLeftToRight()
    {
        var flow = new FlowLayout(hSpacing: 4, vSpacing: 4);
        var a = new TestControl(60, 30);
        var b = new TestControl(80, 30);
        Control[] children = [a, b];

        flow.Arrange(children, new Rectangle(0, 0, 300, 100), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.X);
        Assert.Equal(0, a.ArrangedBounds.Y);
        Assert.Equal(64, b.ArrangedBounds.X); // 60 + 4 spacing
        Assert.Equal(0, b.ArrangedBounds.Y);
    }

    // ── Wrapping ──

    [Fact]
    public void Arrange_WrapsToNextRow_WhenOverflowing()
    {
        var flow = new FlowLayout(hSpacing: 4, vSpacing: 8);
        var a = new TestControl(60, 30);
        var b = new TestControl(60, 30);
        var c = new TestControl(60, 30);
        Control[] children = [a, b, c];

        // Container is 130px wide: fits a (60) + spacing (4) + b (60) = 124, but
        // adding c would need 124 + 4 + 60 = 188 > 130, so c wraps
        flow.Arrange(children, new Rectangle(0, 0, 130, 200), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.Y);
        Assert.Equal(0, b.ArrangedBounds.Y);
        Assert.Equal(38, c.ArrangedBounds.Y); // 30 (row height) + 8 (vSpacing)
        Assert.Equal(0, c.ArrangedBounds.X); // wrapped to start of new row
    }

    // ── Measure height ──

    [Fact]
    public void Measure_SingleRow_ReturnsRowHeight()
    {
        var flow = new FlowLayout(hSpacing: 4, vSpacing: 4);
        var a = new TestControl(60, 30);
        var b = new TestControl(80, 40);
        Control[] children = [a, b];

        var size = flow.Measure(children, new Size(300, 200), Padding.Zero);

        Assert.Equal(300, size.Width); // uses available width
        Assert.Equal(40, size.Height); // max row height
    }

    [Fact]
    public void Measure_MultipleRows_SumsHeightsWithSpacing()
    {
        var flow = new FlowLayout(hSpacing: 4, vSpacing: 8);
        var a = new TestControl(60, 30);
        var b = new TestControl(60, 30);
        var c = new TestControl(60, 40);
        Control[] children = [a, b, c];

        // Width 130: a+b fit on row 1 (124px), c wraps
        var size = flow.Measure(children, new Size(130, 500), Padding.Zero);

        // Row1 height: 30, Row2 height: 40, spacing: 8
        Assert.Equal(78, size.Height); // 30 + 8 + 40
    }

    // ── Margin handling ──

    [Fact]
    public void Arrange_WithMargins_AppliedCorrectly()
    {
        var flow = new FlowLayout(hSpacing: 0, vSpacing: 0);
        var a = new TestControl(60, 30) { Margin = new Margin(5, 10, 5, 10) };
        Control[] children = [a];

        flow.Arrange(children, new Rectangle(0, 0, 300, 100), Padding.Zero);

        Assert.Equal(5, a.ArrangedBounds.X); // margin.Left
        Assert.Equal(10, a.ArrangedBounds.Y); // margin.Top
        Assert.Equal(60, a.ArrangedBounds.Width);
        Assert.Equal(30, a.ArrangedBounds.Height);
    }

    // ── Padding ──

    [Fact]
    public void Arrange_WithPadding_OffsetsFromEdge()
    {
        var flow = new FlowLayout(hSpacing: 4, vSpacing: 4);
        var a = new TestControl(60, 30);
        Control[] children = [a];

        flow.Arrange(children, new Rectangle(0, 0, 300, 100), new Padding(10, 20, 10, 20));

        Assert.Equal(10, a.ArrangedBounds.X); // padding.Left
        Assert.Equal(20, a.ArrangedBounds.Y); // padding.Top
    }

    [Fact]
    public void Measure_WithPadding_AddedToHeight()
    {
        var flow = new FlowLayout(hSpacing: 4, vSpacing: 4);
        var a = new TestControl(60, 30);
        Control[] children = [a];

        var size = flow.Measure(children, new Size(300, 200), new Padding(10, 20, 10, 20));

        // rowHeight (30) + padding.Vertical (40) = 70
        Assert.Equal(70, size.Height);
    }

    // ── Empty children ──

    [Fact]
    public void Arrange_NoChildren_NoArrangement()
    {
        var flow = new FlowLayout();
        Control[] children = [];
        flow.Arrange(children, new Rectangle(0, 0, 300, 100), Padding.Zero);
        // Should not throw
    }

    [Fact]
    public void Measure_NoChildren_ReturnsPaddingOnly()
    {
        var flow = new FlowLayout();
        Control[] children = [];

        var size = flow.Measure(children, new Size(300, 200), new Padding(10));

        Assert.Equal(300, size.Width);
        Assert.Equal(20, size.Height); // rowHeight=0 + padding.Vertical=20
    }

    // ── Invisible children ──

    [Fact]
    public void Arrange_InvisibleChildren_Skipped()
    {
        var flow = new FlowLayout(hSpacing: 4);
        var a = new TestControl(60, 30);
        var b = new TestControl(60, 30) { Visible = false };
        var c = new TestControl(60, 30);
        Control[] children = [a, b, c];

        flow.Arrange(children, new Rectangle(0, 0, 300, 100), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.X);
        Assert.Equal(Rectangle.Empty, b.ArrangedBounds);
        Assert.Equal(64, c.ArrangedBounds.X); // 60 + 4, no gap for invisible b
    }

    // ── Row height determined by tallest item ──

    [Fact]
    public void Arrange_RowHeight_DeterminedByTallestItem()
    {
        var flow = new FlowLayout(hSpacing: 4, vSpacing: 8);
        var a = new TestControl(40, 20);
        var b = new TestControl(40, 50); // tallest in row 1
        var c = new TestControl(40, 30); // wraps to row 2
        Control[] children = [a, b, c];

        // Width 90: a (40) + 4 + b (40) = 84 fits, c wraps
        flow.Arrange(children, new Rectangle(0, 0, 90, 200), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.Y);
        Assert.Equal(0, b.ArrangedBounds.Y);
        Assert.Equal(58, c.ArrangedBounds.Y); // 50 (max row height) + 8 (vSpacing)
    }

    // ── Unbounded measure guard (CL-7) ──

    [Fact]
    public void Measure_Horizontal_Unbounded_ReturnsRowContentWidth_NotAvailable()
    {
        var flow = new FlowLayout(hSpacing: 4, vSpacing: 4);
        var a = new TestControl(60, 30);
        var b = new TestControl(80, 40);
        Control[] children = [a, b];

        var size = flow.Measure(children, new Size(int.MaxValue, int.MaxValue), Padding.Zero);

        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(60 + 4 + 80, size.Width); // single row: a + spacing + b, no wrap under unbounded width
        Assert.Equal(40, size.Height); // max row height, unaffected by the guard
    }

    [Fact]
    public void Measure_Vertical_Unbounded_ReturnsColumnContentHeight_NotAvailable()
    {
        var flow = new FlowLayout(hSpacing: 4, vSpacing: 4) { Orientation = Orientation.Vertical };
        var a = new TestControl(60, 30);
        var b = new TestControl(80, 40);
        Control[] children = [a, b];

        var size = flow.Measure(children, new Size(int.MaxValue, int.MaxValue), Padding.Zero);

        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(30 + 4 + 40, size.Height); // single column: a + spacing + b, no wrap under unbounded height
        Assert.Equal(80, size.Width); // max item width across the single column — already content-derived pre-fix
    }
}
