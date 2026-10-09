using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Win32UI.Tests;

public class DockLayoutTests
{
    private sealed class TestControl(int desiredWidth, int desiredHeight) : Control
    {
        public override Size MeasureOverride(Size available) => new(desiredWidth, desiredHeight);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "DockTestControl";
    }

    // ── Measure stub ──

    [Fact]
    public void Measure_TopDocked_ReturnsContentSize()
    {
        var dock = new DockLayout();
        var child = new TestControl(80, 40);
        dock.SetDockPosition(child, DockPosition.Top);

        var result = dock.Measure([child], new Size(400, 300), Padding.Zero);

        Assert.Equal(80, result.Width);
        Assert.Equal(40, result.Height);
    }

    // ── Top docking ──

    [Fact]
    public void Arrange_Top_PlacesAtTop_FullWidth()
    {
        var dock = new DockLayout();
        var top = new TestControl(100, 40);
        dock.SetDockPosition(top, DockPosition.Top);

        dock.Arrange([top], new Rectangle(0, 0, 300, 200), Padding.Zero);

        Assert.Equal(0, top.ArrangedBounds.X);
        Assert.Equal(0, top.ArrangedBounds.Y);
        Assert.Equal(300, top.ArrangedBounds.Width);
        Assert.Equal(40, top.ArrangedBounds.Height);
    }

    // ── Bottom docking ──

    [Fact]
    public void Arrange_Bottom_PlacesAtBottom_FullWidth()
    {
        var dock = new DockLayout();
        var bottom = new TestControl(100, 30);
        dock.SetDockPosition(bottom, DockPosition.Bottom);

        dock.Arrange([bottom], new Rectangle(0, 0, 300, 200), Padding.Zero);

        Assert.Equal(0, bottom.ArrangedBounds.X);
        Assert.Equal(170, bottom.ArrangedBounds.Y); // 200 - 30
        Assert.Equal(300, bottom.ArrangedBounds.Width);
        Assert.Equal(30, bottom.ArrangedBounds.Height);
    }

    // ── Left docking ──

    [Fact]
    public void Arrange_Left_PlacesAtLeft_FullHeight()
    {
        var dock = new DockLayout();
        var left = new TestControl(80, 50);
        dock.SetDockPosition(left, DockPosition.Left);

        dock.Arrange([left], new Rectangle(0, 0, 300, 200), Padding.Zero);

        Assert.Equal(0, left.ArrangedBounds.X);
        Assert.Equal(0, left.ArrangedBounds.Y);
        Assert.Equal(80, left.ArrangedBounds.Width);
        Assert.Equal(200, left.ArrangedBounds.Height);
    }

    // ── Right docking ──

    [Fact]
    public void Arrange_Right_PlacesAtRight_FullHeight()
    {
        var dock = new DockLayout();
        var right = new TestControl(60, 50);
        dock.SetDockPosition(right, DockPosition.Right);

        dock.Arrange([right], new Rectangle(0, 0, 300, 200), Padding.Zero);

        Assert.Equal(240, right.ArrangedBounds.X); // 300 - 60
        Assert.Equal(0, right.ArrangedBounds.Y);
        Assert.Equal(60, right.ArrangedBounds.Width);
        Assert.Equal(200, right.ArrangedBounds.Height);
    }

    // ── Fill ──

    [Fact]
    public void Arrange_Fill_ConsumesRemainingSpace()
    {
        var dock = new DockLayout();
        var top = new TestControl(100, 40);
        var fill = new TestControl(100, 100);
        dock.SetDockPosition(top, DockPosition.Top);
        dock.SetDockPosition(fill, DockPosition.Fill);

        dock.Arrange([top, fill], new Rectangle(0, 0, 300, 200), Padding.Zero);

        Assert.Equal(0, fill.ArrangedBounds.X);
        Assert.Equal(40, fill.ArrangedBounds.Y);
        Assert.Equal(300, fill.ArrangedBounds.Width);
        Assert.Equal(160, fill.ArrangedBounds.Height); // 200 - 40
    }

    // ── Combined docking ──

    [Fact]
    public void Arrange_TopLeftFill_RemainingCorner()
    {
        var dock = new DockLayout();
        var top = new TestControl(100, 50);
        var left = new TestControl(80, 100);
        var fill = new TestControl(100, 100);
        dock.SetDockPosition(top, DockPosition.Top);
        dock.SetDockPosition(left, DockPosition.Left);
        dock.SetDockPosition(fill, DockPosition.Fill);

        dock.Arrange([top, left, fill], new Rectangle(0, 0, 300, 200), Padding.Zero);

        // Top: full width, 50px tall
        Assert.Equal(new Rectangle(0, 0, 300, 50), top.ArrangedBounds);

        // Left: remaining height (150px), 80px wide
        Assert.Equal(0, left.ArrangedBounds.X);
        Assert.Equal(50, left.ArrangedBounds.Y);
        Assert.Equal(80, left.ArrangedBounds.Width);
        Assert.Equal(150, left.ArrangedBounds.Height);

        // Fill: remaining after top and left
        Assert.Equal(80, fill.ArrangedBounds.X);
        Assert.Equal(50, fill.ArrangedBounds.Y);
        Assert.Equal(220, fill.ArrangedBounds.Width);
        Assert.Equal(150, fill.ArrangedBounds.Height);
    }

    // ── Padding ──

    [Fact]
    public void Arrange_WithPadding_ReducesArea()
    {
        var dock = new DockLayout();
        var fill = new TestControl(100, 100);
        dock.SetDockPosition(fill, DockPosition.Fill);

        dock.Arrange([fill], new Rectangle(0, 0, 300, 200), new Padding(10, 20, 10, 20));

        Assert.Equal(10, fill.ArrangedBounds.X);
        Assert.Equal(20, fill.ArrangedBounds.Y);
        Assert.Equal(280, fill.ArrangedBounds.Width);
        Assert.Equal(160, fill.ArrangedBounds.Height);
    }

    // ── Invisible children ──

    [Fact]
    public void Arrange_InvisibleChildren_AreSkipped()
    {
        var dock = new DockLayout();
        var top = new TestControl(100, 40) { Visible = false };
        var fill = new TestControl(100, 100);
        dock.SetDockPosition(top, DockPosition.Top);
        dock.SetDockPosition(fill, DockPosition.Fill);

        dock.Arrange([top, fill], new Rectangle(0, 0, 300, 200), Padding.Zero);

        // Fill should get full area since top is invisible
        Assert.Equal(0, fill.ArrangedBounds.Y);
        Assert.Equal(200, fill.ArrangedBounds.Height);
    }

    // ── Default dock position ──

    [Fact]
    public void GetDockPosition_Default_IsFill()
    {
        var dock = new DockLayout();
        var child = new TestControl(50, 30);
        Assert.Equal(DockPosition.Fill, dock.GetDockPosition(child));
    }

    // ── Instance dictionary — no longer static global ──

    [Fact]
    public void SetDockPosition_IsInstanceScoped()
    {
        var dock1 = new DockLayout();
        var dock2 = new DockLayout();
        var child = new TestControl(50, 30);
        dock1.SetDockPosition(child, DockPosition.Left);

        Assert.Equal(DockPosition.Left, dock1.GetDockPosition(child));
        Assert.Equal(DockPosition.Fill, dock2.GetDockPosition(child)); // not visible to dock2
    }
}
