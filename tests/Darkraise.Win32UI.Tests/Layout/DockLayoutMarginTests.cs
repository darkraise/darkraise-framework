namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Layout;

public class DockLayoutMarginTests
{
    private static readonly Margin Edges = new(4, 6, 8, 10);
    private static readonly Rectangle Bounds = new(0, 0, 200, 100);

    private static (DockLayout Dock, LayoutProbe Docked, LayoutProbe Fill) Docked(DockPosition position)
    {
        var dock = new DockLayout();
        var docked = new LayoutProbe(50, 20) { Margin = Edges };
        var fill = new LayoutProbe(10, 10);
        dock.SetDockPosition(docked, position);
        dock.SetDockPosition(fill, DockPosition.Fill);
        return (dock, docked, fill);
    }

    [Theory]
    [InlineData(DockPosition.Top, 4, 6, 188, 20, 0, 36, 200, 64)]
    [InlineData(DockPosition.Bottom, 4, 70, 188, 20, 0, 0, 200, 64)]
    [InlineData(DockPosition.Left, 4, 6, 50, 84, 62, 0, 138, 100)]
    [InlineData(DockPosition.Right, 142, 6, 50, 84, 0, 0, 138, 100)]
    public void ADockedChild_SitsInsideItsMargin_AndConsumesItAlongItsEdge(
        DockPosition position,
        int x,
        int y,
        int w,
        int h,
        int fillX,
        int fillY,
        int fillW,
        int fillH
    )
    {
        var (dock, docked, fill) = Docked(position);

        dock.Arrange([docked, fill], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(x, y, w, h), docked.ArrangedBounds);
        Assert.Equal(new Rectangle(fillX, fillY, fillW, fillH), fill.ArrangedBounds);
    }

    [Fact]
    public void AFillChild_IsDeflatedByItsMargin()
    {
        var dock = new DockLayout();
        var fill = new LayoutProbe(10, 10) { Margin = Edges };

        dock.Arrange([fill], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(4, 6, 188, 84), fill.ArrangedBounds);
    }

    [Fact]
    public void Measure_OffersTheSpaceMinusTheMargin_AndReservesTheMargin()
    {
        var (dock, docked, _) = Docked(DockPosition.Top);

        var size = dock.Measure([docked], new Size(200, 100), Padding.Zero);

        Assert.Equal(new Size(188, 84), docked.LastAvailable);
        Assert.Equal(new Size(62, 36), size);
    }

    [Fact]
    public void Measure_StacksAFillBesideAMarginedSideBand()
    {
        var dock = new DockLayout();
        var left = new LayoutProbe(30, 40) { Margin = new Margin(5) };
        var fill = new LayoutProbe(50, 60) { Margin = new Margin(2) };
        dock.SetDockPosition(left, DockPosition.Left);
        dock.SetDockPosition(fill, DockPosition.Fill);

        var size = dock.Measure([left, fill], new Size(400, 300), Padding.Zero);

        Assert.Equal(new Size(356, 296), fill.LastAvailable);
        Assert.Equal(new Size(94, 64), size);
    }

    [Fact]
    public void AMarginLargerThanTheSpace_ClampsTheChildToNothing_NeverNegative()
    {
        var dock = new DockLayout();
        var top = new LayoutProbe(50, 20) { Margin = new Margin(0, 0, 0, 150) };
        var fill = new LayoutProbe(10, 10);
        dock.SetDockPosition(top, DockPosition.Top);
        dock.SetDockPosition(fill, DockPosition.Fill);

        dock.Arrange([top, fill], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(0, 0, 200, 0), top.ArrangedBounds);
        Assert.Equal(new Rectangle(0, 100, 200, 0), fill.ArrangedBounds);
    }

    [Fact]
    public void AHiddenChild_ReservesNothing_MarginIncluded()
    {
        var dock = new DockLayout();
        var hidden = new LayoutProbe(50, 20) { Margin = new Margin(10), Visible = false };
        var fill = new LayoutProbe(30, 30);
        dock.SetDockPosition(hidden, DockPosition.Top);
        dock.SetDockPosition(fill, DockPosition.Fill);

        Assert.Equal(new Size(30, 30), dock.Measure([hidden, fill], new Size(200, 100), Padding.Zero));
        dock.Arrange([hidden, fill], Bounds, Padding.Zero);
        Assert.Equal(Bounds, fill.ArrangedBounds);
    }
}
