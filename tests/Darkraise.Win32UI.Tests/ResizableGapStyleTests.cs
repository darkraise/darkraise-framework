namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ResizableGapStyleTests : IDisposable
{
    public ResizableGapStyleTests() => ThemeManager.Initialize();

    // Several tests below switch theme, and ThemeManager is process-wide static state.
    public void Dispose()
    {
        ThemeManager.Initialize();
        GC.SuppressFinalize(this);
    }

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

    private static RecordingDrawingContext.RecordedRect Band(RecordingDrawingContext ctx) =>
        Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");

    private static List<RecordingDrawingContext.RecordedRect> Dots(RecordingDrawingContext ctx) =>
        ctx.Rects.Where(r => r.Op == "FillEllipse").ToList();

    [Fact]
    public void Default_IsLine()
    {
        Assert.Equal(ResizeHandleStyle.Line, new Resizable().HandleStyle);
    }

    [Fact]
    public void Gap_PaintsOnlyTheGripAtRest()
    {
        var ctx = Paint(TwoPane(ResizeHandleStyle.Gap).HandleForTest(0));

        Assert.Equal(3, Dots(ctx).Count);
        Assert.All(ctx.Rects, r => Assert.Equal("FillEllipse", r.Op));
        Assert.All(Dots(ctx), d => Assert.Equal(ThemeManager.Current.ForegroundMuted, d.Color));
    }

    [Fact]
    public void Gap_WithoutGrip_PaintsNothingAtRest()
    {
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.ShowGrip = false;

        Assert.Empty(Paint(handle).Rects);
    }

    [Fact]
    public void Gap_PaintsTheGripOverTheHoverBand()
    {
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.OnMouseEnter();

        var ops = Paint(handle).Rects.Select(r => r.Op).ToList();

        Assert.Equal(new[] { "FillRoundedRect", "FillEllipse", "FillEllipse", "FillEllipse" }, ops);
    }

    [Fact]
    public void Gap_GripTurnsFullAccentWhilePressed()
    {
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.OnMouseEnter();
        handle.IsPressed = true;
        var dots = Dots(Paint(handle));

        Assert.Equal(3, dots.Count);
        Assert.All(dots, d => Assert.Equal(ThemeManager.Current.Primary.Base, d.Color));
    }

    [Fact]
    public void Gap_TintsTheWholeBandOnHover()
    {
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.OnMouseEnter();

        var fill = Band(Paint(handle));

        Assert.Equal("FillRoundedRect", fill.Op);
        Assert.Equal(ThemeManager.Current.Primary.Base.WithAlpha(56), fill.Color); // 22%
        Assert.Equal((0f, 0f, 6f, 120f), (fill.X, fill.Y, fill.W, fill.H));
    }

    /// <summary>
    /// The band is 6px of accent wash over whichever pane surface it divides, and the owner reported
    /// the previous 14% tint as hard to see. Comparing against that tint rather than against a fixed
    /// number keeps the check independent of theme and of the per-game accent: a revert to
    /// SelectionFill scores 1.0 and fails. The 1.4 floor sits clear of the 22/14 = 1.571 the two
    /// alphas would give if luminance were linear in the byte values, which it is not.
    /// </summary>
    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void Gap_HoverReadsMoreStronglyThanTheTintItReplaced(AppTheme theme)
    {
        ThemeManager.Initialize(theme);
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.OnMouseEnter();
        var hover = Band(Paint(handle)).Color;
        var tokens = ThemeManager.Current;

        foreach (var (name, surface) in new[] { ("SurfaceBase", tokens.SurfaceBase), ("SurfaceSidebar", tokens.SurfaceSidebar) })
        {
            double now = LuminanceShift(hover, surface);
            double before = LuminanceShift(tokens.SelectionFill, surface);

            Assert.True(
                now >= before * 1.4,
                $"{theme} over {name}: hover shifts luminance by {now:F5}, the old tint by {before:F5}"
            );
        }
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void Gap_PressStaysTheStrongerStep(AppTheme theme)
    {
        ThemeManager.Initialize(theme);
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.OnMouseEnter();
        var hover = Band(Paint(handle)).Color;
        handle.IsPressed = true;
        var pressed = Band(Paint(handle)).Color;
        var surface = ThemeManager.Current.SurfaceBase;

        Assert.True(LuminanceShift(pressed, surface) > LuminanceShift(hover, surface));
    }

    /// <summary>How far a translucent wash moves the surface it is composited over.</summary>
    private static double LuminanceShift(Color tint, Color surface)
    {
        var composite = Color.Lerp(surface, tint, tint.A / 255f);
        return Math.Abs(ColorHelper.GetLuminance(composite) - ColorHelper.GetLuminance(surface));
    }

    [Fact]
    public void Gap_TintsStrongerWhilePressed()
    {
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.OnMouseEnter();
        handle.IsPressed = true;

        var fill = Band(Paint(handle));

        Assert.Equal(ThemeManager.Current.Primary.Base.WithAlpha((byte)(255 * 0.45f)), fill.Color);
    }

    [Fact]
    public void Gap_RadiusNeverExceedsHalfTheBand()
    {
        var handle = TwoPane(ResizeHandleStyle.Gap).HandleForTest(0);
        handle.OnMouseEnter();

        var fill = Band(Paint(handle, thickness: 4));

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
