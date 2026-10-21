namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 7.10 — Slider vertical orientation (D1/D2) and the #12/DR-8 Diamond-thumb transform fix (D3).
/// The 4.5b keyboard pins (ValueScrollKeyboardTests) cover orientation-independent arrow-key stepping
/// and stay untouched; this file covers painting, hit-mapping, tokens, and the transform regression.
/// </summary>
[Collection("ThemeManager")]
public class SliderRebuildTests
{
    public SliderRebuildTests() => ThemeManager.Initialize();

    private static (Window Window, InputRouter Router) WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    // ── (a) orientation paint ops ──

    [Fact]
    public void Vertical_Rail_RunsAlongY_PixelSnappedX()
    {
        var slider = new Slider { Orientation = Orientation.Vertical, Value = 50 };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 33, 200)); // odd width forces a half-pixel center

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.True(rail.H > rail.W, "the rail should run along the Y axis when vertical");
        Assert.Equal(MathF.Round(rail.X), rail.X, 3); // pixel-snapped
    }

    [Fact]
    public void Vertical_Fill_AnchoredAtBottom_GrowingUp()
    {
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Value = 25,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 200));

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectTopBottom");

        Assert.True(fill.Y + fill.H > rail.Y + rail.H - 1f, "the fill's bottom edge should reach the rail's bottom (Min end)");
        Assert.True(fill.H < rail.H * 0.4f, "a 25% value should fill roughly a quarter of the rail, not more");
    }

    [Fact]
    public void Vertical_HitTest_BottomIsMin_TopIsMax()
    {
        var near = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Width = 32,
            Height = 200,
        };
        near.OnMouseDown(MouseButton.Left, 16, 195); // near the bottom edge
        Assert.True(near.Value < 10, $"expected a value near Min at the bottom, was {near.Value}");

        var far = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Width = 32,
            Height = 200,
        };
        far.OnMouseDown(MouseButton.Left, 16, 5); // near the top edge
        Assert.True(far.Value > 90, $"expected a value near Max at the top, was {far.Value}");
    }

    [Fact]
    public void Horizontal_Regression_PaintsUnchanged()
    {
        // Pin: the horizontal painter still fills left→right, rounding the min (left) end only.
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 32));

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectSides");
        Assert.True(rail.W > rail.H, "the rail should run along the X axis when horizontal");
        Assert.Equal(rail.X, fill.X, 2); // fill starts at the rail's left (Min) end
    }

    [Fact]
    public void Builder_Vertical_SetsOrientation()
    {
        var vertical = Darkraise.Win32UI.Builder.View.Slider().Vertical().Build();
        Assert.Equal(Orientation.Vertical, vertical.Orientation);
    }

    [Fact]
    public void Builder_WithOrientation_RoundTrips()
    {
        var vertical = Darkraise.Win32UI.Builder.View.Slider().WithOrientation(Orientation.Vertical).Build();
        Assert.Equal(Orientation.Vertical, vertical.Orientation);

        var horizontal = Darkraise.Win32UI.Builder.View.Slider().WithOrientation(Orientation.Horizontal).Build();
        Assert.Equal(Orientation.Horizontal, horizontal.Orientation);
    }

    // ── (b) keyboard unchanged in both orientations ──

    [Fact]
    public void Vertical_Keyboard_UpRight_StillIncrement()
    {
        var s = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 10,
            Step = 2,
            Value = 4,
        };
        // The explicit-shift seam, not OnKeyDown(int): that overload reads the LIVE keyboard via
        // GetKeyState, so a physically-held Shift during the run turns Step into 10x and flakes.
        Assert.True(s.OnKeyDown(0x26, shift: false)); // VK_UP
        Assert.Equal(6, s.Value);
        Assert.True(s.OnKeyDown(0x27, shift: false)); // VK_RIGHT — still +Step regardless of orientation
        Assert.Equal(8, s.Value);
    }

    [Fact]
    public void Vertical_EscDuringDrag_RestoresPreDragValue()
    {
        var (window, router) = WireWindow();
        var s = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Value = 30,
            IsVisualNode = true,
        };
        s.OwnerWindow = window;
        s.ArrangeOverride(new Rectangle(0, 0, 32, 200));
        router.SetFocus(s, focusVisible: true);

        s.OnMouseDown(MouseButton.Left, 16, 190);
        Assert.NotEqual(30, s.Value);

        Assert.True(router.HandleKeyDown(0x1B)); // VK_ESCAPE
        Assert.Equal(30, s.Value);
    }

    // ── (c) DR-9 token pins ──

    [Fact]
    public void Horizontal_Rail_StepsOffThePage()
    {
        var slider = new Slider { Value = 50 };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 32));

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.HoverStepFor(SurfaceLevel.None), rail.Color);
    }

    [Fact]
    public void Vertical_Rail_StepsOffThePage()
    {
        var slider = new Slider { Orientation = Orientation.Vertical, Value = 50 };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 200));

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.HoverStepFor(SurfaceLevel.None), rail.Color);
    }

    [Theory]
    [InlineData(SurfaceLevel.Surface1)]
    [InlineData(SurfaceLevel.Surface2)]
    [InlineData(SurfaceLevel.Surface3)]
    [InlineData(SurfaceLevel.Raised)]
    [InlineData(SurfaceLevel.Overlay)]
    [InlineData(SurfaceLevel.Sunken)]
    [InlineData(SurfaceLevel.Sidebar)]
    public void Rail_OnARaisedOrRecessedHost_StepsOffTheHost(SurfaceLevel level)
    {
        var panel = new Panel { Surface = level };
        var slider = new Slider { Value = 50 };
        panel.Add(slider);
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 32));

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.HoverStepFor(level), rail.Color);
        Assert.NotEqual(panel.GetPaintedBackground(), rail.Color);
    }

    [Theory]
    [InlineData(SurfaceLevel.None)]
    [InlineData(SurfaceLevel.Background)]
    [InlineData(SurfaceLevel.Base)]
    [InlineData(SurfaceLevel.Header)]
    public void Rail_OnThePageOrAHeader_StepsOffTheHost(SurfaceLevel level)
    {
        var panel = new Panel { Surface = level };
        var slider = new Slider { Value = 50 };
        panel.Add(slider);
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 32));

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.HoverStepFor(level), rail.Color);
        Assert.NotEqual(ThemeManager.Current.SurfaceSunken, rail.Color);
    }

    [Fact]
    public void Vertical_Rail_OnASidebar_StepsOffTheHost()
    {
        var panel = new Panel { Surface = SurfaceLevel.Sidebar };
        var slider = new Slider { Orientation = Orientation.Vertical, Value = 50 };
        panel.Add(slider);
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 200));

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.HoverStepFor(SurfaceLevel.Sidebar), rail.Color);
    }

    [Fact]
    public void Thumb_Enabled_StrokeIsBorder()
    {
        var slider = new Slider { Value = 50 };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 32));

        var ellipses = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        Assert.Equal(2, ellipses.Count); // outer stroke ellipse, inner fill ellipse
        Assert.Equal(ThemeManager.Current.Border, ellipses[0].Color);
    }

    [Fact]
    public void Thumb_Disabled_StrokeDropsToBorderSubtle()
    {
        var slider = new Slider { Value = 50, Enabled = false };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 32));

        var ellipses = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        Assert.Equal(ThemeManager.Current.BorderSubtle, ellipses[0].Color);
    }

    // ── (d) #12/DR-8: Diamond thumb pivots about the WORLD-space center ──

    [Fact]
    public void Diamond_UnderTranslatedAncestor_RotatesAboutTransformedCenter()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            ThumbShape = SliderThumbShape.Diamond,
        };
        var contentArea = new Rectangle(0, 0, 200, 32);

        const float dx = 40f;
        const float dy = 25f;
        var ctx = new RecordingDrawingContext();
        // Simulate an ancestor render transform (e.g. Transition/Animate) that is NOT reflected in
        // the control's own layout X/Y — exactly the case the old manual parent-chain walk missed.
        ctx.Translate(dx, dy);

        slider.PaintContentForTest(ctx, contentArea);

        var diamond = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
        float centerX = diamond.X + diamond.W / 2f;
        float centerY = diamond.Y + diamond.H / 2f;

        // Expected LOCAL thumb center: ThumbInset(=8) + trackWidth(184)*0.5 = 100, height/2 = 16.
        const float expectedLocalCx = 100f;
        const float expectedLocalCy = 16f;

        Assert.Equal(expectedLocalCx + dx, centerX, 1);
        Assert.Equal(expectedLocalCy + dy, centerY, 1);
    }

    [Fact]
    public void Diamond_NoAncestorTransform_RotatesAboutOwnCenter()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            ThumbShape = SliderThumbShape.Diamond,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 32));

        var diamond = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
        Assert.Equal(100f, diamond.X + diamond.W / 2f, 1);
        Assert.Equal(16f, diamond.Y + diamond.H / 2f, 1);
    }

    // ── (e) T-5.8: ShowTicks/ShowTickLabels change measure, so their setters must retrigger the
    // render host's layout — the same RelayoutSpyHost pattern CollapsibleTests pins for Collapsible's
    // IsOpen (a different measure-affecting toggle). ──

    private sealed class LayoutSpyHost : Panel
    {
        public int LayoutCount { get; private set; }

        public override void PerformLayout() => LayoutCount++;
    }

    [Fact]
    public void ShowTicks_Setter_MeasureAffecting_RetriggersHostLayout()
    {
        var host = new LayoutSpyHost();
        var slider = new Slider();
        host.Add(slider); // triggers one layout pass on host — captured below, not asserted against

        int before = host.LayoutCount;
        slider.ShowTicks = true;

        Assert.True(host.LayoutCount > before, "ShowTicks changes measure, so it must retrigger the host's layout");
    }

    [Fact]
    public void ShowTickLabels_Setter_MeasureAffecting_RetriggersHostLayout()
    {
        var host = new LayoutSpyHost();
        var slider = new Slider();
        host.Add(slider);

        int before = host.LayoutCount;
        slider.ShowTickLabels = true;

        Assert.True(host.LayoutCount > before, "ShowTickLabels changes measure, so it must retrigger the host's layout");
    }
}
