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

    // ── T-5.6: value tooltip while dragging ──

    [Fact]
    public void ShowValueTooltip_DefaultsFalse()
    {
        var slider = new Slider();
        Assert.False(slider.ShowValueTooltip);
    }

    [Fact]
    public void ValueFormat_DefaultsNull()
    {
        var slider = new Slider();
        Assert.Null(slider.ValueFormat);
    }

    [Fact]
    public void ShowValueTooltip_Off_Pressed_NoBubbleDrawOps()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            IsPressed = true,
        };
        var ctx = Render(slider);
        Assert.DoesNotContain(ctx.Rects, r => r.Color.Equals(ThemeManager.Current.SurfaceOverlay));
        Assert.Empty(ctx.Texts);
    }

    [Fact]
    public void ShowValueTooltip_On_Pressed_ShowsBubble()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            ShowValueTooltip = true,
            IsPressed = true,
        };
        var ctx = Render(slider);
        var t = ThemeManager.Current;

        var bubble = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color.Equals(t.SurfaceOverlay));
        Assert.Equal(t.RadiusSm, bubble.Radius, 0.01f);

        Assert.Contains(ctx.Texts, txt => txt.Text == "50");
    }

    [Fact]
    public void ShowValueTooltip_On_NotPressedNotFocusVisible_NoBubble()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            ShowValueTooltip = true,
        };
        var ctx = Render(slider);
        Assert.DoesNotContain(ctx.Rects, r => r.Color.Equals(ThemeManager.Current.SurfaceOverlay));
    }

    [Fact]
    public void ShowValueTooltip_On_FocusVisibleNotPressed_ShowsBubble()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            ShowValueTooltip = true,
            IsFocusVisible = true,
        };
        var ctx = Render(slider);
        Assert.Contains(ctx.Rects, r => r.Color.Equals(ThemeManager.Current.SurfaceOverlay));
    }

    [Fact]
    public void ValueFormat_CustomFormatter_UsedInBubbleText()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 42,
            ShowValueTooltip = true,
            IsPressed = true,
            ValueFormat = v => $"{v:0}%",
        };
        var ctx = Render(slider);
        Assert.Contains(ctx.Texts, t => t.Text == "42%");
    }

    [Fact]
    public void DefaultValueFormat_TrimsToOneOrTwoDecimalPlaces()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 33.5,
            ShowValueTooltip = true,
            IsPressed = true,
        };
        var ctx = Render(slider);
        Assert.Contains(ctx.Texts, t => t.Text == "33.5");
    }

    [Fact]
    public void ShowValueTooltip_Vertical_Pressed_ShowsBubble_AnchoredAtThumb()
    {
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Value = 50,
            ShowValueTooltip = true,
            IsPressed = true,
        };
        var host = new Panel();
        host.Add(slider);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 60, 240));
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, ctx, 60, 240);

        Assert.Contains(ctx.Rects, r => r.Color.Equals(ThemeManager.Current.SurfaceOverlay));
        Assert.Contains(ctx.Texts, t => t.Text == "50");
    }

    // ── Review fix: the bubble must stay INSIDE whatever box MeasureOverride reserves — not just
    // "some bubble op exists somewhere". Arranges the host at the control's OWN MeasureOverride
    // result (not an arbitrary hand-picked size) so these actually exercise the reservation, then
    // pin every edge of the bubble rect within [0, measured.Width] x [0, measured.Height]. ──

    [Fact]
    public void ShowValueTooltip_On_Pressed_BubbleStaysWithinControlBounds_Horizontal()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 65,
            Width = 240,
            ShowValueTooltip = true,
            IsPressed = true,
            ValueFormat = v => $"{v:0}%", // matches the demo's percentage formatter
        };
        var measured = slider.MeasureOverride(new Size(240, 40));

        var host = new Panel();
        host.Add(slider);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, measured.Width, measured.Height));
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, ctx, measured.Width, measured.Height);

        var bubble = Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.Color.Equals(ThemeManager.Current.SurfaceOverlay)
        );
        Assert.True(bubble.X >= 0f, $"bubble left edge {bubble.X} escapes the control's left bound");
        Assert.True(
            bubble.X + bubble.W <= measured.Width,
            $"bubble right edge {bubble.X + bubble.W} escapes the control's right bound {measured.Width}"
        );
        Assert.True(bubble.Y >= 0f, $"bubble top edge {bubble.Y} escapes the control's top bound");
        Assert.True(
            bubble.Y + bubble.H <= measured.Height,
            $"bubble bottom edge {bubble.Y + bubble.H} escapes the control's bottom bound {measured.Height}"
        );
    }

    [Fact]
    public void ShowValueTooltip_On_Pressed_BubbleStaysWithinControlBounds_Vertical()
    {
        // The exact case review flagged as overflowing: a "$"-formatted vertical slider whose
        // bubble is offset SIDEWAYS from the thumb, so what must fit on the cross axis is the
        // bubble's own WIDTH (text-dependent), not TooltipBubbleHeight. Value is mid-range (not
        // Min/Max) deliberately — the reservation is precomputed from FormatValue(Min)/(Max)
        // regardless of the live Value, and an extreme Value here would instead exercise the
        // separate, already-disclosed, ACCEPTED along-track (height) edge case (the bubble is
        // vertically centered on the thumb, so only the cross axis is reserved for Vertical — the
        // same class of limitation as Horizontal's text-width-at-extremes trade-off), which is not
        // what this test pins.
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 200,
            Value = 100,
            Height = 160,
            ShowValueTooltip = true,
            IsPressed = true,
            ValueFormat = v => $"${v:0}",
        };
        var measured = slider.MeasureOverride(new Size(40, 160));

        var host = new Panel();
        host.Add(slider);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, measured.Width, measured.Height));
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, ctx, measured.Width, measured.Height);

        var bubble = Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.Color.Equals(ThemeManager.Current.SurfaceOverlay)
        );
        Assert.True(bubble.X >= 0f, $"bubble left edge {bubble.X} escapes the control's left bound");
        Assert.True(
            bubble.X + bubble.W <= measured.Width,
            $"bubble right edge {bubble.X + bubble.W} escapes the control's right bound {measured.Width}"
        );
        Assert.True(bubble.Y >= 0f, $"bubble top edge {bubble.Y} escapes the control's top bound");
        Assert.True(
            bubble.Y + bubble.H <= measured.Height,
            $"bubble bottom edge {bubble.Y + bubble.H} escapes the control's bottom bound {measured.Height}"
        );
    }

    // ── MeasureOverride reservation: off must be byte-identical to the pre-T-5.6 baseline; on
    // must reserve extra CROSS-axis room only (height for Horizontal, width for Vertical) —
    // never the along-track axis, and never when the flag is off. ──

    [Fact]
    public void MeasureOverride_ShowValueTooltipOff_Horizontal_MatchesPreExistingBaseline()
    {
        var slider = new Slider { ShowValueTooltip = false };
        var size = slider.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.Equal(200, size.Width); // Slider.DefaultLength — same pin as Unbounded_FallsBackToFiniteDefaultWidth
        Assert.Equal(ThemeManager.Current.ControlHeight, size.Height);
    }

    [Fact]
    public void MeasureOverride_ShowValueTooltipOn_Horizontal_ReservesExtraHeightOnly()
    {
        var off = new Slider();
        var on = new Slider { ShowValueTooltip = true };
        var offSize = off.MeasureOverride(new Size(300, 40));
        var onSize = on.MeasureOverride(new Size(300, 40));

        Assert.Equal(offSize.Width, onSize.Width);
        Assert.True(onSize.Height > offSize.Height, $"expected extra height, off={offSize.Height} on={onSize.Height}");
    }

    [Fact]
    public void MeasureOverride_ShowValueTooltipOn_Vertical_ReservesExtraWidthOnly()
    {
        var off = new Slider { Orientation = Orientation.Vertical };
        var on = new Slider { Orientation = Orientation.Vertical, ShowValueTooltip = true };
        var offSize = off.MeasureOverride(new Size(40, 300));
        var onSize = on.MeasureOverride(new Size(40, 300));

        Assert.Equal(offSize.Height, onSize.Height);
        Assert.True(onSize.Width > offSize.Width, $"expected extra width, off={offSize.Width} on={onSize.Width}");
    }

    [Fact]
    public void MeasureOverride_ShowValueTooltipOn_ExplicitHeight_StillReserves()
    {
        var slider = new Slider { ShowValueTooltip = true, Height = 40 };
        Assert.True(slider.MeasureOverride(new Size(300, 40)).Height > 40);
    }
}
