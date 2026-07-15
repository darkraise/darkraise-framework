namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 6.6 (§13.1): Slider is a genuinely fill-type control (no content semantics to hug), so an
/// unbounded measure must guard down to a finite fallback rather than echo the constraint back.
/// </summary>
[Collection("ThemeManager")]
public class SliderTests
{
    public SliderTests() => ThemeManager.Initialize();

    [Fact]
    public void Unbounded_FallsBackToFiniteDefaultWidth()
    {
        var slider = new Slider();
        var size = slider.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(200, size.Width); // Slider.DefaultWidth
    }

    [Fact]
    public void Bounded_ReportsAvailableWidth()
    {
        var slider = new Slider();
        Assert.Equal(300, slider.MeasureOverride(new Size(300, 40)).Width);
    }

    [Fact]
    public void Horizontal_BelowMinimum_ClampsUpTo120()
    {
        var slider = new Slider();
        Assert.Equal(120, slider.MeasureOverride(new Size(50, 40)).Width);
    }

    // ── Phase 7.10 D1: vertical orientation measure (Cell cross × 200 default, 96 minimum) ──

    [Fact]
    public void Vertical_Unbounded_FallsBackToFiniteDefaultLength()
    {
        var slider = new Slider { Orientation = Orientation.Vertical };
        var size = slider.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(200, size.Height);
        Assert.Equal(ThemeManager.Current.Cell, size.Width);
    }

    [Fact]
    public void Vertical_Bounded_ReportsAvailableHeight()
    {
        var slider = new Slider { Orientation = Orientation.Vertical };
        Assert.Equal(300, slider.MeasureOverride(new Size(40, 300)).Height);
    }

    [Fact]
    public void Vertical_BelowMinimum_ClampsUpTo96()
    {
        var slider = new Slider { Orientation = Orientation.Vertical };
        Assert.Equal(96, slider.MeasureOverride(new Size(40, 50)).Height);
    }

    [Fact]
    public void Vertical_ExplicitHeight_IsHonored()
    {
        var slider = new Slider { Orientation = Orientation.Vertical, Height = 250 };
        Assert.Equal(250, slider.MeasureOverride(new Size(40, 40)).Height);
    }

    // ── DR-10: focus treatment circles the thumb only, never the whole row ──

    private static RecordingDrawingContext Render(Slider slider)
    {
        var host = new Panel();
        host.Add(slider);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 240, 48));
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, ctx, 240, 48);
        return ctx;
    }

    [Fact]
    public void FocusVisible_RingAndHalo_CircleThumbOnly()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
        };
        slider.IsFocusVisible = true;
        var ctx = Render(slider);
        var t = ThemeManager.Current;

        // range-pickers.md: "1px BorderFocus outline plus the 3px 25%-alpha accent halo drawn
        // around the thumb circle only, not the whole row." Pinned on stroke geometry/color, not
        // the primitive: a circle may render as DrawEllipse or a w/2-radius rounded rect.
        var inner = Assert.Single(ctx.Rects, r => r.Thickness > 0f && r.Color.Equals(t.BorderFocus));
        Assert.True(inner.W < 30f, $"ring must hug the 16px thumb, was {inner.W}px wide");

        var haloColor = t.Primary.Base.WithAlpha((byte)(255 * t.FocusHaloAlpha));
        var halo = Assert.Single(ctx.Rects, r => r.Thickness > 0f && r.Color.Equals(haloColor));
        Assert.Equal(t.FocusHaloWidth, halo.Thickness, 0.01f);
        Assert.True(halo.W < 40f, $"halo must hug the thumb, was {halo.W}px wide");

        // No box-wide treatment: nothing focus-colored spans the 240px row.
        Assert.DoesNotContain(ctx.Rects, r => (r.Color.Equals(t.BorderFocus) || r.Color.Equals(haloColor)) && r.W > 200f);
    }

    [Fact]
    public void NotFocusVisible_NoRingOps()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
        };
        var ctx = Render(slider);
        // BorderFocus == Primary.Base by derivation, so filter to stroke ops: the accent thumb/track
        // FILLS legitimately carry that color at rest — a focus ring/halo would be a stroke.
        Assert.DoesNotContain(ctx.Rects, r => r.Thickness > 0f);
    }
}
