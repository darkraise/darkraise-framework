namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ResizableGapStyleTests
{
    public ResizableGapStyleTests() => ThemeManager.Initialize();

    private static Resizable TwoPane(ResizeHandleStyle style) =>
        new()
        {
            HandleStyle = style,
            Left = new Panel(),
            Right = new Panel(),
        };

    private static RecordingDrawingContext Paint(ResizableHandle handle, int thickness = 6)
    {
        var ctx = new RecordingDrawingContext();
        handle.PaintContentForTest(ctx, new Rectangle(0, 0, thickness, 120));
        return ctx;
    }

    [Fact]
    public void Default_IsLine()
    {
        Assert.Equal(ResizeHandleStyle.Line, new Resizable().HandleStyle);
    }

    [Fact]
    public void Gap_PaintsNothingAtRest()
    {
        var ctx = Paint(TwoPane(ResizeHandleStyle.Gap).HandleForTest(0));

        Assert.Empty(ctx.Rects);
    }

    [Fact]
    public void Gap_TintsTheWholeBandOnHover()
    {
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.OnMouseEnter();

        var fill = Assert.Single(Paint(handle).Rects);

        Assert.Equal("FillRoundedRect", fill.Op);
        Assert.Equal(ThemeManager.Current.SelectionFill, fill.Color);
        Assert.Equal((0f, 0f, 6f, 120f), (fill.X, fill.Y, fill.W, fill.H));
    }

    [Fact]
    public void Gap_TintsStrongerWhilePressed()
    {
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.OnMouseEnter();
        handle.IsPressed = true;

        var fill = Assert.Single(Paint(handle).Rects);

        Assert.Equal(ThemeManager.Current.Primary.Base.WithAlpha((byte)(255 * 0.45f)), fill.Color);
    }

    [Fact]
    public void Gap_RadiusNeverExceedsHalfTheBand()
    {
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.OnMouseEnter();

        var fill = Assert.Single(Paint(handle, thickness: 4).Rects);

        Assert.True(fill.Radius <= 2f);
        Assert.True(fill.Radius <= ThemeManager.Current.RadiusSm);
    }

    [Fact]
    public void Line_PaintsTheHairlineAndGrip_AsBefore()
    {
        var ctx = Paint(TwoPane(ResizeHandleStyle.Line).HandleForTest(0), thickness: 8);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 1f);
        Assert.True(ctx.Rects.Count(r => r.Op == "FillEllipse") >= 3);
    }

    [Fact]
    public void Style_ReachesHandlesCreatedBeforeAndAfter()
    {
        var r = new Resizable { Left = new Panel(), Right = new Panel() };
        r.HandleStyle = ResizeHandleStyle.Gap;
        r.AddPanel(new Panel());

        Assert.Equal(ResizeHandleStyle.Gap, r.HandleForTest(0).HandleStyle);
        Assert.Equal(ResizeHandleStyle.Gap, r.HandleForTest(1).HandleStyle);
    }

    [Fact]
    public void Markup_SetsTheHandleStyle()
    {
        var view = DramlView.Parse("""<View><Resizable HandleStyle="Gap" /></View>""");

        Assert.Equal(ResizeHandleStyle.Gap, Assert.IsType<Resizable>(view.Root).HandleStyle);
    }
}
