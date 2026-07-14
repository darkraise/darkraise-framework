namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 7.10 — AngleSlider anatomy rebuild (D4-D8): 12-o'clock zero, the sunken-ring/sweep/thumb/
/// readout/notch anatomy, states (hover/pressed tempo, circular focus ring, disabled), the Compact/Step
/// variants, and the shorter-arc motion tween. The 4.5b keyboard pins (ValueScrollKeyboardTests) cover
/// arrow-key stepping/wrap and stay untouched.
/// </summary>
[Collection("ThemeManager")]
public class AngleSliderTests
{
    public AngleSliderTests() => ThemeManager.Initialize();

    private const int VkRight = 0x27;

    private static RecordingDrawingContext Paint(AngleSlider a, int box = 80)
    {
        var ctx = new RecordingDrawingContext();
        a.PaintContentForTest(ctx, new Rectangle(0, 0, box, box));
        return ctx;
    }

    private static (int X, int Y) PointOnDial(float degrees, float radius = 100f)
    {
        float rad = (degrees - 90f) * MathF.PI / 180f;
        return (40 + (int)MathF.Round(MathF.Cos(rad) * radius), 40 + (int)MathF.Round(MathF.Sin(rad) * radius));
    }

    // ── (e) DR-12: 12-o'clock zero, clockwise ──

    [Fact]
    public void Value0_PaintsThumbAtTopCenter()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            ValueDegrees = 0f,
        };
        var ellipses = Paint(a).Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        Assert.Equal(2, ellipses.Count);

        float r = 40f - ThemeManager.Current.SpacingXs;
        var thumb = ellipses[0];
        Assert.Equal(40f, thumb.X + thumb.W / 2f, 1);
        Assert.Equal(40f - r, thumb.Y + thumb.H / 2f, 1);
    }

    [Fact]
    public void Value90_PaintsThumbAtRight()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            ValueDegrees = 90f,
        };
        var ellipses = Paint(a).Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();

        float r = 40f - ThemeManager.Current.SpacingXs;
        var thumb = ellipses[0];
        Assert.Equal(40f + r, thumb.X + thumb.W / 2f, 1);
        Assert.Equal(40f, thumb.Y + thumb.H / 2f, 1);
    }

    [Fact]
    public void PointerAtTop_YieldsZeroDegrees()
    {
        var a = new AngleSlider { Width = 80, Height = 80 };
        var (x, y) = PointOnDial(0f);
        a.OnMouseDown(MouseButton.Left, x, y);
        Assert.Equal(0f, a.ValueDegrees, 0);
    }

    [Fact]
    public void PointerAtRight_YieldsNinetyDegrees()
    {
        var a = new AngleSlider { Width = 80, Height = 80 };
        var (x, y) = PointOnDial(90f);
        a.OnMouseDown(MouseButton.Left, x, y);
        Assert.Equal(90f, a.ValueDegrees, 0);
    }

    // ── (f) anatomy ops ──

    [Fact]
    public void Ring_UsesSurfaceSunken()
    {
        var a = new AngleSlider { Width = 80, Height = 80 };
        var ring = Assert.Single(Paint(a).Rects, r => r.Op == "DrawEllipse");
        Assert.Equal(ThemeManager.Current.SurfaceSunken, ring.Color);
    }

    [Fact]
    public void ZeroValue_DrawsNoSweepArc()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            ValueDegrees = 0f,
        };
        Assert.DoesNotContain(Paint(a).Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void NonZeroValue_DrawsSweepArc_InPrimaryBase()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            ValueDegrees = 90f,
        };
        var sweep = Assert.Single(Paint(a).Rects, r => r.Op == "StrokePath");
        Assert.Equal(ThemeManager.Current.Primary.Base, sweep.Color);
    }

    [Fact]
    public void Thumb_HasBorderStroke()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            ValueDegrees = 45f,
        };
        var ellipses = Paint(a).Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        Assert.Equal(ThemeManager.Current.Border, ellipses[0].Color);
    }

    [Fact]
    public void Readout_ShowsFormattedDegrees_ByDefault()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            ValueDegrees = 135f,
        };
        Assert.Contains(Paint(a).Texts, t => t.Text == "135°");
    }

    [Fact]
    public void Readout_Hidden_WhenCompact()
    {
        var a = new AngleSlider
        {
            Width = 48,
            Height = 48,
            Compact = true,
            ValueDegrees = 135f,
        };
        Assert.Empty(Paint(a, 48).Texts);
    }

    [Fact]
    public void Notch_DrawsOutsideRing_AtTwelveOClock_InBorderColor()
    {
        var a = new AngleSlider { Width = 80, Height = 80 };
        var notch = Assert.Single(Paint(a).Rects, r => r.Op == "FillRectangle");
        Assert.Equal(ThemeManager.Current.Border, notch.Color);

        float ringThickness = ThemeManager.Current.SpacingXs;
        float r = 40f - ringThickness;
        float ringTopY = 40f - r - ringThickness / 2f;
        Assert.True(notch.Y + notch.H <= ringTopY + 0.5f, "the notch should sit outside (above) the ring's top edge");
    }

    [Fact]
    public void Disabled_Notch_DropsToBorderSubtle()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            Enabled = false,
        };
        var notch = Assert.Single(Paint(a).Rects, r => r.Op == "FillRectangle");
        Assert.Equal(ThemeManager.Current.BorderSubtle, notch.Color);
    }

    [Fact]
    public void NoCenterDot_Regression()
    {
        // DR-13 explicitly removes the old 4px ForegroundMuted center dot.
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            ValueDegrees = 45f,
        };
        Assert.DoesNotContain(Paint(a).Rects, r => r.Op == "FillEllipse" && r.Color.Equals(ThemeManager.Current.ForegroundMuted));
    }

    [Fact]
    public void Compact_MeasuresFortyEight_Default_MeasuresEighty()
    {
        var compact = new AngleSlider { Compact = true };
        Assert.Equal(48, compact.MeasureOverride(new Size(1000, 1000)).Width);

        var normal = new AngleSlider();
        Assert.Equal(80, normal.MeasureOverride(new Size(1000, 1000)).Width);
    }

    // ── (g) states ──

    [Fact]
    public void Hover_ThumbFill_EasesTowardHoverColor()
    {
        var a = new AngleSlider { Width = 80, Height = 80 };
        a.IsHovered = true;
        Assert.Equal(0f, a.HoverTForTest, 3);

        ((IFrameTickable)a).OnFrameTick(45f); // half of the 90ms hover-in tempo
        Assert.True(a.HoverTForTest > 0f && a.HoverTForTest < 1f, "should ease, not snap");

        ((IFrameTickable)a).OnFrameTick(45f); // total 90ms
        Assert.Equal(1f, a.HoverTForTest, 2);
    }

    [Fact]
    public void Pressed_ThumbFill_IsInstant_PrimaryPressed()
    {
        var a = new AngleSlider { Width = 80, Height = 80 };
        a.IsPressed = true;
        var ellipses = Paint(a).Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        Assert.Equal(ThemeManager.Current.Primary.Pressed, ellipses[1].Color); // inner fill ellipse
    }

    [Fact]
    public void Pressed_Readout_UsesEmphasisWeightAndSize()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            ValueDegrees = 45f,
        };
        a.IsPressed = true;
        var text = Assert.Single(Paint(a).Texts);
        Assert.Equal(ThemeManager.Current.FontSizeEmphasis, text.FontSize);
        Assert.Equal(1, text.FontStyle); // 600 weight maps to the bold(1) style flag
    }

    [Fact]
    public void Rest_Readout_UsesBodySizeAndNormalWeight()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            ValueDegrees = 45f,
        };
        var text = Assert.Single(Paint(a).Texts);
        Assert.Equal(ThemeManager.Current.FontSizeMd, text.FontSize);
        Assert.Equal(0, text.FontStyle);
    }

    [Fact]
    public void FocusVisible_DrawsCircularRingAndHalo()
    {
        var a = new AngleSlider { Width = 80, Height = 80 };
        a.IsFocusVisible = true;
        var strokeEllipses = Paint(a).Rects.Where(r => r.Op == "DrawEllipse").ToList();

        Assert.Equal(3, strokeEllipses.Count); // ring track + focus ring + halo
        Assert.Contains(strokeEllipses, r => r.Color.Equals(ThemeManager.Current.BorderFocus));
        Assert.Contains(strokeEllipses, r => MathF.Abs(r.Thickness - ThemeManager.Current.FocusHaloWidth) < 0.01f);
    }

    [Fact]
    public void NotFocusVisible_NoFocusRingOps()
    {
        var a = new AngleSlider { Width = 80, Height = 80 };
        var strokeEllipses = Paint(a).Rects.Where(r => r.Op == "DrawEllipse").ToList();
        Assert.Single(strokeEllipses); // just the ring track
    }

    // ── (h) Step: drag snaps, Alt bypasses, keyboard steps by Step; null-Step unchanged ──

    [Fact]
    public void Drag_SnapsToStep()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            Step = 15f,
        };
        var (x, y) = PointOnDial(10f); // between 0 and 15 — should snap to 15
        a.UpdateAngleForTest(x, y, altHeld: false);
        Assert.Equal(15f, a.ValueDegrees);
    }

    [Fact]
    public void Drag_AltBypassesSnap()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            Step = 15f,
        };
        var (x, y) = PointOnDial(10f);
        a.UpdateAngleForTest(x, y, altHeld: true);
        Assert.Equal(10f, a.ValueDegrees, 0);
    }

    [Fact]
    public void Keyboard_StepsByCustomStep()
    {
        var a = new AngleSlider { ValueDegrees = 0f, Step = 15f };
        Assert.True(a.OnKeyDown(VkRight));
        Assert.Equal(15f, a.ValueDegrees);
    }

    [Fact]
    public void NullStep_Keyboard_DefaultsToOneDegree()
    {
        var a = new AngleSlider { ValueDegrees = 10f, Step = null };
        Assert.True(a.OnKeyDown(VkRight));
        Assert.Equal(11f, a.ValueDegrees);
    }

    [Fact]
    public void NullStep_Drag_DoesNotSnap()
    {
        var a = new AngleSlider
        {
            Width = 80,
            Height = 80,
            Step = null,
        };
        var (x, y) = PointOnDial(10f);
        a.UpdateAngleForTest(x, y, altHeld: false);
        Assert.Equal(10f, a.ValueDegrees, 0);
    }

    // ── (i) shorter-arc motion ──

    [Fact]
    public void ProgrammaticChange_AnimatesTheShorterArc_ThroughZero()
    {
        var a = new AngleSlider { ValueDegrees = 350f };
        a.AnimateToForTest(10f); // shorter arc is 350→360/0→10 (20°), not 350→...→10 the long way (340°)

        ((IFrameTickable)a).OnFrameTick(1f);
        float drawn = a.DrawnDegreesForTest;
        Assert.True(drawn is > 350f or < 20f, $"expected motion through the 350→0→10 shorter arc, got {drawn}");
    }

    [Fact]
    public void ProgrammaticChange_EventuallySettlesAtTarget()
    {
        var a = new AngleSlider { ValueDegrees = 350f };
        a.AnimateToForTest(10f);
        for (int i = 0; i < 60; i++)
            ((IFrameTickable)a).OnFrameTick(16f);
        Assert.Equal(10f, a.DrawnDegreesForTest, 1);
    }

    [Fact]
    public void ReducedMotion_SnapsInOneTick()
    {
        using var scope = new MotionSettingsScope(false);
        var a = new AngleSlider { ValueDegrees = 350f };
        a.AnimateToForTest(10f);
        ((IFrameTickable)a).OnFrameTick(16f);
        Assert.Equal(10f, a.DrawnDegreesForTest, 1);
    }

    [Fact]
    public void SettledAnimation_Unregisters()
    {
        var window = new Window { Width = 200, Height = 200 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var a = new AngleSlider { IsVisualNode = true, OwnerWindow = window };
        a.ArrangeOverride(new Rectangle(0, 0, 80, 80));

        a.ValueDegrees = 200f;
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(a));

        ((IFrameTickable)a).OnFrameTick(100_000f); // settle far past any tween duration
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(a));
    }
}
