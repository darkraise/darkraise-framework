namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Layout;

public class CanvasLayoutMarginTests
{
    private static readonly Margin Edges = new(1, 2, 3, 4);
    private static readonly Rectangle Bounds = new(0, 0, 200, 100);

    private static (CanvasLayout Canvas, LayoutProbe Child) Placed(
        float? left = null,
        float? top = null,
        float? right = null,
        float? bottom = null
    )
    {
        var canvas = new CanvasLayout();
        var child = new LayoutProbe(30, 40) { Margin = Edges };
        canvas.SetPosition(child, left, top, right, bottom);
        return (canvas, child);
    }

    [Fact]
    public void ALeftTopAnchor_LandsAtTheAnchorPlusTheLeadingMargin()
    {
        var (canvas, child) = Placed(left: 10, top: 20);

        canvas.Arrange([child], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(11, 22, 30, 40), child.ArrangedBounds);
        Assert.Equal(new Size(196, 94), child.LastAvailable);
    }

    [Fact]
    public void ARightBottomAnchor_MovesInwardByTheTrailingMargin()
    {
        var (canvas, child) = Placed(right: 10, bottom: 20);

        canvas.Arrange([child], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(157, 36, 30, 40), child.ArrangedBounds);
    }

    [Fact]
    public void AHorizontalStretch_IsDeflatedByTheMargin()
    {
        var (canvas, child) = Placed(left: 10, top: 0, right: 20);

        canvas.Arrange([child], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(11, 2, 166, 40), child.ArrangedBounds);
    }

    [Fact]
    public void AVerticalStretch_IsDeflatedByTheMargin()
    {
        var (canvas, child) = Placed(top: 5, bottom: 5);

        canvas.Arrange([child], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(1, 7, 30, 84), child.ArrangedBounds);
    }

    [Fact]
    public void TheMeasuredExtent_IncludesTheMargins()
    {
        var (canvas, child) = Placed(left: 10, top: 20);
        var corner = new LayoutProbe(5, 5);
        canvas.SetPosition(corner, right: 0, bottom: 0);

        var size = canvas.Measure([child, corner], new Size(200, 100), Padding.Zero);

        Assert.Equal(new Size(44, 66), size);
        Assert.Equal(new Size(int.MaxValue, int.MaxValue), child.LastAvailable);
    }
}
