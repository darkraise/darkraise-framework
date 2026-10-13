namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SwapTests
{
    public SwapTests() => ThemeManager.Initialize();

    [Fact]
    public void Click_TogglesIsOn_AndRaisesEvent()
    {
        var s = new Swap();
        bool? fired = null;
        s.IsOnChanged += v => fired = v;

        Assert.False(s.IsOn);
        s.OnClick();
        Assert.True(s.IsOn);
        Assert.True(fired);

        s.OnClick();
        Assert.False(s.IsOn);
    }

    [Fact]
    public void Content_IsNotHitTestable_SoTheClickReachesTheSwap()
    {
        var content = new Label { Text = "x" };
        _ = new Swap { OnContent = content };
        Assert.False(content.IsHitTestVisible);
    }

    [Fact]
    public void IsOn_SnapsProgress_WhenNotInitialized()
    {
        var s = new Swap();
        s.IsOn = true;
        Assert.Equal(1f, s.ProgressForTest);
    }

    [Fact]
    public void IsFrameTickable_AndProgressEasesTowardTarget()
    {
        var s = new Swap { Width = 40, Height = 40 };
        s.IsVisualNode = true;
        s.ArrangeOverride(new Rectangle(0, 0, 40, 40)); // initialize: _t = 0
        Assert.IsAssignableFrom<IFrameTickable>(s);

        s.SetIsOnForTest(true); // target becomes 1, but _t isn't snapped
        ((IFrameTickable)s).OnFrameTick(50f); // 50 / 200ms = 0.25
        Assert.InRange(s.ProgressForTest, 0.01f, 0.99f);
    }

    [Fact]
    public void MeasureOverride_ReturnsMaxOfBothContents()
    {
        var s = new Swap
        {
            OnContent = new Panel { Width = 20, Height = 20 },
            OffContent = new Panel { Width = 40, Height = 10 },
        };
        var size = s.MeasureOverride(new Size(1000, 1000));
        Assert.Equal(40, size.Width);
        Assert.Equal(20, size.Height);
    }

    [Fact]
    public void Paint_MidTransition_CrossfadesBothContents()
    {
        var s = new Swap
        {
            Width = 40,
            Height = 40,
            OnContent = new Icon { Kind = IconKind.Sun, IconSize = 20 },
            OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
        };
        s.SetProgressForTest(0.5f); // mid-swap: both sides partly active

        var ctx = new RecordingDrawingContext();
        s.PaintContentForTest(ctx, new Rectangle(0, 0, 40, 40));
        Assert.True(ctx.Rects.Count(r => r.Op == "StrokePath") >= 2); // both icons drawn
    }

    [Fact]
    public void KeyDown_Enter_TogglesIsOn_Immediately()
    {
        // Task 4.4: Enter fires OnClick on key-down (unchanged from Swap's pre-4.4 behavior).
        var s = new Swap();
        s.OnKeyDown(0x0D); // Enter
        Assert.True(s.IsOn);
    }

    [Fact]
    public void KeyDown_Space_ArmsOnDown_FiresOnUp()
    {
        // Task 4.4: Swap now uses the base arm/fire contract — Space no longer fires immediately on
        // key-down like Enter does; it arms (pressed visual) and fires on the matching key-up.
        var s = new Swap();
        s.OnKeyDown(0x20); // Space — arms only
        Assert.False(s.IsOn);
        Assert.True(s.IsPressed);

        s.OnKeyUp(0x20); // fires now
        Assert.True(s.IsOn);
        Assert.False(s.IsPressed);
    }

    [Fact]
    public void KeyDown_OtherKey_Ignored()
    {
        var s = new Swap();
        s.OnKeyDown(0x41); // 'A' — ignored
        Assert.False(s.IsOn);
    }

    // A horizontal dash: rotation visibly tilts it taller and scaling shrinks it (a near-circular icon
    // like sun/moon has a rotation-invariant bounding box, so it can't witness the rotate transform).
    private static RecordingDrawingContext.RecordedRect StrokeRect(SwapAnimation anim)
    {
        var s = new Swap
        {
            Width = 40,
            Height = 40,
            Animation = anim,
            OffContent = new Icon { Kind = IconKind.Minus, IconSize = 22 },
        };
        s.SetProgressForTest(0.5f); // mid-swap so the inactive side carries the transform
        var ctx = new RecordingDrawingContext();
        s.PaintContentForTest(ctx, new Rectangle(0, 0, 40, 40));
        return ctx.Rects.Where(r => r.Op == "StrokePath").OrderByDescending(r => r.W * r.H).First();
    }

    [Fact]
    public void Paint_ScaleAnimation_ShrinksContent()
    {
        Assert.True(StrokeRect(SwapAnimation.Scale).W < StrokeRect(SwapAnimation.Fade).W);
    }

    [Fact]
    public void Paint_RotateAnimation_TiltsContent()
    {
        Assert.True(StrokeRect(SwapAnimation.Rotate).H > StrokeRect(SwapAnimation.Fade).H + 1f);
    }

    [Theory]
    [InlineData(SwapAnimation.Scale)]
    [InlineData(SwapAnimation.Rotate)]
    public void Paint_Transition_PivotsAboutTheControlCenter(SwapAnimation anim)
    {
        // Render under a non-zero control offset (where a local-coordinate pivot would drift). The
        // transformed content's bounds must stay centred on the box centre (world ~ (320, 420)).
        var s = new Swap
        {
            Width = 40,
            Height = 40,
            Animation = anim,
            OffContent = new Icon { Kind = IconKind.Minus, IconSize = 22 },
        };
        s.SetProgressForTest(0.5f);
        var ctx = new RecordingDrawingContext();
        ctx.Translate(300, 400); // simulate the Swap sitting at (300, 400)
        s.PaintContentForTest(ctx, new Rectangle(0, 0, 40, 40));

        var r = ctx.Rects.Where(x => x.Op == "StrokePath").OrderByDescending(x => x.W * x.H).First();
        Assert.InRange(r.X + r.W / 2f, 318f, 322f); // horizontal centre ~ 300 + 20
        Assert.InRange(r.Y + r.H / 2f, 418f, 422f); // vertical centre ~ 400 + 20
    }

    [Fact]
    public void Paint_FlipAnimation_SquishesHorizontally_AndStaysCentered()
    {
        var s = new Swap
        {
            Width = 40,
            Height = 40,
            Animation = SwapAnimation.Flip,
            OffContent = new Icon { Kind = IconKind.Minus, IconSize = 22 },
        };
        s.SetProgressForTest(0.25f); // front half-flipped: scaleX 0.5
        var ctx = new RecordingDrawingContext();
        s.PaintContentForTest(ctx, new Rectangle(0, 0, 40, 40));
        var flip = ctx.Rects.Where(r => r.Op == "StrokePath").OrderByDescending(r => r.W * r.H).First();

        Assert.True(flip.W < StrokeRect(SwapAnimation.Fade).W); // squished narrower than the un-flipped dash
        Assert.InRange(flip.X + flip.W / 2f, 18f, 22f); // still centred on the box
    }

    [Fact]
    public void Paint_RendersTheActiveContent()
    {
        var s = new Swap
        {
            Width = 40,
            Height = 40,
            OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
        };
        // IsOn is false by default → the off content is fully active and drawn (an icon → StrokePath).
        var ctx = new RecordingDrawingContext();
        s.PaintContentForTest(ctx, new Rectangle(0, 0, 40, 40));
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Variant_DefaultsToDefault()
    {
        Assert.Equal(SwapVariant.Default, new Swap().Variant);
    }

    [Fact]
    public void DefaultVariant_HasNoChromeAtRest()
    {
        var box = new Swap { Variant = SwapVariant.Default }.CurrentBoxStyle;
        Assert.Null(box.Background);
        Assert.Null(box.BorderColor);
    }

    [Fact]
    public void OutlinedVariant_HasBorderAtRest()
    {
        var box = new Swap { Variant = SwapVariant.Outlined }.CurrentBoxStyle;
        Assert.Null(box.Background);
        Assert.Equal(ThemeManager.Current.Border, box.BorderColor);
    }

    [Fact]
    public void FilledVariant_FillsWithSurfaceAtRest()
    {
        var box = new Swap { Variant = SwapVariant.Filled }.CurrentBoxStyle;
        // Surface3, not Surface2 — Surface2 == SurfaceOverlay in dark, so the fill would
        // vanish on a Surface2 host such as the title-bar caption.
        Assert.Equal(ThemeManager.Current.Surface3, box.Background);
        Assert.Null(box.BorderColor);
    }

    private static Panel HostOn(SurfaceLevel surface, Control child)
    {
        var host = new Panel { Surface = surface };
        host.Add(child);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));
        return host;
    }

    [Theory]
    [InlineData(SwapVariant.Default)]
    [InlineData(SwapVariant.Outlined)]
    public void Hover_OnBaseHost_IsSurface1_AndPressStepsToSurface2(SwapVariant variant)
    {
        // A-28: pre-seam this was a blanket Surface3 wash (the 2026-06-28 title-bar fix) with no
        // pressed step at all. Host-relative now: one visible step above the actual host (§3.1),
        // one further on press.
        var s = new Swap { Variant = variant };
        HostOn(SurfaceLevel.Base, s);

        s.IsHovered = true;
        Assert.Equal(ThemeManager.Current.Surface1, s.CurrentBoxStyle.Background);

        s.IsPressed = true;
        Assert.Equal(ThemeManager.Current.Surface2, s.CurrentBoxStyle.Background);

        s.IsPressed = false;
        s.IsHovered = false;
        Assert.Null(s.CurrentBoxStyle.Background); // back to transparent at rest
    }

    [Fact]
    public void Hover_InsideTitleBarCaption_IsSurface3()
    {
        // The case the old blanket Surface3 existed for: the active caption paints Surface2
        // (WindowChrome.ResolveCaptionBackground), so the wash must clear it. Now resolved through
        // WindowTitleBar.ProvidedSurface instead of hardcoding the caption's recipe everywhere.
        var s = new Swap();
        var bar = new WindowTitleBar();
        bar.Add(s);

        s.IsHovered = true;

        Assert.Equal(ThemeManager.Current.Surface3, s.CurrentBoxStyle.Background);
    }

    [Fact]
    public void Filled_Press_IsAStepPastItsHover()
    {
        // Filled rests at Surface3 — the top of the ladder — so hover is BorderHover-as-fill and
        // press one ladder step past it (design-system.md §3.6).
        var s = new Swap { Variant = SwapVariant.Filled };

        s.IsHovered = true;
        var hover = s.CurrentBoxStyle.Background;
        s.IsPressed = true;

        Assert.Equal(ThemeManager.Current.BorderHover, hover);
        Assert.Equal(ThemeManager.Current.PressStepFor(SurfaceLevel.Base, SurfaceLevel.Surface3), s.CurrentBoxStyle.Background);
        Assert.NotEqual(hover, s.CurrentBoxStyle.Background);
    }

    [Fact]
    public void IconFaces_RestMuted_AndRiseToForegroundOnHover()
    {
        // actions.md Swap States: face glyph ForegroundMuted at rest, rising to Foreground on
        // hover. Managed only for Icon faces the caller left untinted.
        var on = new Icon { Kind = IconKind.Sun };
        var off = new Icon { Kind = IconKind.Moon };
        var s = new Swap { OnContent = on, OffContent = off };

        Assert.Equal(ThemeColor.Muted, on.Color);
        Assert.Equal(ThemeColor.Muted, off.Color);

        s.IsHovered = true;
        s.OnMouseEnter();
        Assert.Equal(ThemeColor.Default, on.Color);
        Assert.Equal(ThemeColor.Default, off.Color);

        s.IsHovered = false;
        s.OnMouseLeave();
        Assert.Equal(ThemeColor.Muted, on.Color);
    }

    [Fact]
    public void IconFaces_CallerTinted_AreNeverManaged()
    {
        var tinted = new Icon { Kind = IconKind.Sun, Color = ThemeColor.Primary };
        var s = new Swap { OnContent = tinted };

        Assert.Equal(ThemeColor.Primary, tinted.Color);

        s.IsHovered = true;
        s.OnMouseEnter();
        Assert.Equal(ThemeColor.Primary, tinted.Color);
    }

    [Fact]
    public void Hover_DeepensFill_OnFilled()
    {
        var s = new Swap { Variant = SwapVariant.Filled };
        Assert.Equal(ThemeManager.Current.Surface3, s.CurrentBoxStyle.Background); // rest

        s.IsHovered = true;
        s.OnMouseEnter();
        Assert.Equal(ThemeManager.Current.BorderHover, s.CurrentBoxStyle.Background); // hover deepens
    }

    [Theory]
    [InlineData(SwapVariant.Outlined)]
    [InlineData(SwapVariant.Filled)]
    public void Variants_UseButtonRadius(SwapVariant variant)
    {
        var box = new Swap { Variant = variant }.CurrentBoxStyle;
        Assert.Equal(new CornerRadius(ThemeManager.Current.RadiusButton), box.Radius);
    }

    [Fact]
    public void OutlinedVariant_ReservesBorderInMeasure()
    {
        static Swap Make(SwapVariant v) =>
            new()
            {
                Variant = v,
                OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
            };
        var def = Make(SwapVariant.Default).MeasureOverride(new Size(1000, 1000));
        var outlined = Make(SwapVariant.Outlined).MeasureOverride(new Size(1000, 1000));

        // The 1px border (inset by the renderer) is reserved, so the glyph isn't clamped smaller.
        Assert.Equal(def.Width + 2, outlined.Width);
        Assert.Equal(def.Height + 2, outlined.Height);
    }

    // ── ThemeColor axis (T-3.13): tints both glyph faces and the Filled/Outlined chrome ──

    [Fact]
    public void Color_DefaultsToDefault()
    {
        Assert.Equal(ThemeColor.Default, new Swap().Color);
    }

    [Theory]
    [InlineData(ThemeColor.Primary)]
    [InlineData(ThemeColor.Destructive)]
    [InlineData(ThemeColor.Success)]
    [InlineData(ThemeColor.Warning)]
    public void Color_OutlinedVariant_TintsBorder_AndGlyphDirectly(ThemeColor color)
    {
        var on = new Icon { Kind = IconKind.Sun };
        var off = new Icon { Kind = IconKind.Moon };
        var s = new Swap
        {
            Variant = SwapVariant.Outlined,
            Color = color,
            OnContent = on,
            OffContent = off,
        };

        var set = color switch
        {
            ThemeColor.Primary => ThemeManager.Current.Primary,
            ThemeColor.Destructive => ThemeManager.Current.Destructive,
            ThemeColor.Success => ThemeManager.Current.Success,
            _ => ThemeManager.Current.Warning,
        };

        Assert.Equal(set.Base, s.CurrentBoxStyle.BorderColor);
        // Outlined never solid-fills, so the glyph wears Color directly (not the on-color foreground).
        Assert.Equal(color, on.Color);
        Assert.Null(on.ColorOverride);
        Assert.Equal(color, off.Color);
    }

    [Theory]
    [InlineData(ThemeColor.Primary)]
    [InlineData(ThemeColor.Destructive)]
    [InlineData(ThemeColor.Success)]
    [InlineData(ThemeColor.Warning)]
    public void Color_FilledVariant_FillsWithColorSet_AndGlyphUsesOnColorForeground(ThemeColor color)
    {
        var on = new Icon { Kind = IconKind.Sun };
        var s = new Swap
        {
            Variant = SwapVariant.Filled,
            Color = color,
            OnContent = on,
        };

        var set = color switch
        {
            ThemeColor.Primary => ThemeManager.Current.Primary,
            ThemeColor.Destructive => ThemeManager.Current.Destructive,
            ThemeColor.Success => ThemeManager.Current.Success,
            _ => ThemeManager.Current.Warning,
        };

        // A Filled chrome tinted to Color is a SOLID fill in that color — a glyph tinted to the same
        // Color would vanish into it, so the managed face wears the ColorSet's on-color Foreground
        // instead (via ColorOverride, since "on-color" isn't expressible as a ThemeColor).
        Assert.Equal(set.Base, s.CurrentBoxStyle.Background);
        Assert.Equal(set.Foreground, on.ColorOverride);
    }

    [Fact]
    public void Color_FilledVariant_HoverLadder_StepsRestHoverPressed()
    {
        // Acceptance criterion: a coloured Filled swap must still ladder rest -> hover -> pressed,
        // just off the ColorSet instead of the neutral Surface3 ladder.
        var s = new Swap { Variant = SwapVariant.Filled, Color = ThemeColor.Primary };
        var set = ThemeManager.Current.Primary;

        var rest = s.CurrentBoxStyle.Background;
        Assert.Equal(set.Base, rest);

        s.IsHovered = true;
        var hover = s.CurrentBoxStyle.Background;
        Assert.Equal(set.Hover, hover);
        Assert.NotEqual(rest, hover);

        s.IsPressed = true;
        var pressed = s.CurrentBoxStyle.Background;
        Assert.Equal(set.Pressed, pressed);
        Assert.NotEqual(hover, pressed);
    }

    [Theory]
    [InlineData(ThemeColor.Muted)]
    [InlineData(ThemeColor.Subtle)]
    public void Color_MutedOrSubtle_TintsGlyphOnly_ChromeStaysNeutral(ThemeColor color)
    {
        // Muted/Subtle are single foreground tokens with no ColorSet, so there's no chrome ladder to
        // tint — they tint the glyph and leave the Filled fill / Outlined border neutral.
        var on = new Icon { Kind = IconKind.Sun };
        var filled = new Swap
        {
            Variant = SwapVariant.Filled,
            Color = color,
            OnContent = on,
        };
        Assert.Equal(ThemeManager.Current.Surface3, filled.CurrentBoxStyle.Background);
        Assert.Equal(color, on.Color);
        Assert.Null(on.ColorOverride);

        var outlined = new Swap { Variant = SwapVariant.Outlined, Color = color };
        Assert.Equal(ThemeManager.Current.Border, outlined.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Color_CallerTintedFace_IsNeverOverwritten()
    {
        // Guard-respect: an explicitly coloured face is the caller's statement and Swap.Color must
        // never overwrite it, on either the glyph tint or the on-color-foreground path.
        var tinted = new Icon { Kind = IconKind.Sun, Color = ThemeColor.Destructive };
        var s = new Swap
        {
            Variant = SwapVariant.Filled,
            Color = ThemeColor.Primary,
            OnContent = tinted,
        };

        Assert.Equal(ThemeColor.Destructive, tinted.Color);
        Assert.Null(tinted.ColorOverride);
    }

    [Fact]
    public void Color_Default_LeavesChromeAndGlyphByteIdentical()
    {
        // Regression guard: Color at its default must reproduce every pre-T-3.13 behaviour exactly.
        var on = new Icon { Kind = IconKind.Sun };
        var off = new Icon { Kind = IconKind.Moon };
        var s = new Swap
        {
            Variant = SwapVariant.Filled,
            OnContent = on,
            OffContent = off,
        };

        Assert.Equal(ThemeManager.Current.Surface3, s.CurrentBoxStyle.Background);
        Assert.Equal(ThemeColor.Muted, on.Color);
        Assert.Null(on.ColorOverride);

        s.IsHovered = true;
        s.OnMouseEnter();
        Assert.Equal(ThemeColor.Default, on.Color);
        Assert.Null(on.ColorOverride);
    }

    // ── Reduced motion (Task 5.3, M-27): Duration's read point clamps via MotionSettings ──

    [Fact]
    public void FrameTick_TogglingMidFlight_SettlesOneTickAfterAnimationsAreDisabled()
    {
        var swap = new Swap();
        swap.SetProgressForTest(0f);
        swap.SetIsOnForTest(true); // target = 1, bypassing SyncAnimation's scheduler gate
        var fx = (IFrameTickable)swap;

        fx.OnFrameTick((float)swap.Duration.TotalMilliseconds / 2f); // partway through the default 200ms
        Assert.True(swap.ProgressForTest is > 0f and < 1f);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        fx.OnFrameTick(1f); // Duration now reads 0 live — Math.Max(1.0, 0) keeps the divisor safe
        Assert.Equal(1f, swap.ProgressForTest);
    }
}
