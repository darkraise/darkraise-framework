namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ColorPickerTests
{
    public ColorPickerTests() => ThemeManager.Initialize();

    // ── ColorMath ──

    [Theory]
    [InlineData("#3B82F6", "#3b82f6")]
    [InlineData("3b82f6", "#3b82f6")]
    [InlineData("#fff", "#ffffff")]
    [InlineData("FFF", "#ffffff")]
    [InlineData("  #10b981  ", "#10b981")]
    public void NormalizeHex_CanonicalisesValidInput(string input, string expected) =>
        Assert.Equal(expected, ColorMath.NormalizeHex(input));

    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("xyz")]
    [InlineData("#gggggg")]
    public void NormalizeHex_RejectsInvalidInput(string input) => Assert.Null(ColorMath.NormalizeHex(input));

    [Fact]
    public void HexToColor_And_ToHex_RoundTrip()
    {
        var color = ColorMath.HexToColor("#3b82f6");
        Assert.Equal(new Color(0x3B, 0x82, 0xF6), color);
        Assert.Equal("#3b82f6", ColorMath.ToHex(color!.Value));
    }

    [Theory]
    [InlineData(255, 0, 0, 0, 100, 100)] // red
    [InlineData(0, 255, 0, 120, 100, 100)] // green
    [InlineData(0, 0, 255, 240, 100, 100)] // blue
    [InlineData(255, 255, 255, 0, 0, 100)] // white (no saturation)
    [InlineData(0, 0, 0, 0, 0, 0)] // black (no value)
    public void RgbToHsv_MatchesKnownColors(int r, int g, int b, double h, double s, double v)
    {
        var hsv = ColorMath.RgbToHsv(new Color((byte)r, (byte)g, (byte)b));
        Assert.Equal(h, hsv.H, 1);
        Assert.Equal(s, hsv.S, 1);
        Assert.Equal(v, hsv.V, 1);
    }

    [Fact]
    public void HsvToRgb_InvertsRgbToHsv()
    {
        foreach (var c in new[] { new Color(0x3B, 0x82, 0xF6), new Color(0xEC, 0x48, 0x99), new Color(0x14, 0xB8, 0xA6) })
        {
            var back = ColorMath.HsvToRgb(ColorMath.RgbToHsv(c));
            Assert.Equal(c, back);
        }
    }

    [Fact]
    public void HueColor_IsFullSaturationValue()
    {
        Assert.Equal(new Color(255, 0, 0), ColorMath.HueColor(0));
        Assert.Equal(new Color(0, 255, 0), ColorMath.HueColor(120));
        Assert.Equal(new Color(0, 0, 255), ColorMath.HueColor(240));
    }

    [Fact]
    public void HsvToRgb_RoundsHalfUp_LikeWebMathRound()
    {
        // 0.30*255 = 76.5 and 0.70*255 = 178.5 — banker's rounding would give 76/178.
        Assert.Equal(new Color(77, 77, 77), ColorMath.HsvToRgb(new Hsv(0, 0, 30)));
        Assert.Equal(new Color(179, 179, 179), ColorMath.HsvToRgb(new Hsv(0, 0, 70)));
    }

    // ── ColorPicker control ──

    [Fact]
    public void Value_SetUpdatesHexAndRaisesEvent()
    {
        var cp = new ColorPicker();
        cp.EnsureBuiltForTests();
        Color? raised = null;
        cp.ValueChanged += c => raised = c;

        cp.Value = new Color(0x3B, 0x82, 0xF6);

        Assert.Equal("#3b82f6", cp.Hex);
        Assert.Equal(new Color(0x3B, 0x82, 0xF6), raised);
    }

    [Fact]
    public void DragHue_ChangesValuePreservingSaturationValue()
    {
        var cp = new ColorPicker { Value = new Color(0x80, 0x40, 0x40) };
        cp.EnsureBuiltForTests();
        double s = cp.SaturationForTests;
        double v = cp.ValueChannelForTests;

        cp.DragHueForTests(120);

        Assert.Equal(120, cp.HueForTests, 1);
        Assert.Equal(s, cp.SaturationForTests, 1);
        Assert.Equal(v, cp.ValueChannelForTests, 1);
    }

    [Fact]
    public void DragSpectrum_PreservesHueThroughBlack()
    {
        var cp = new ColorPicker { Value = new Color(0x3B, 0x82, 0xF6) };
        cp.EnsureBuiltForTests();
        double hue = cp.HueForTests;

        cp.Value = new Color(0, 0, 0); // grey/black — hue would otherwise be lost
        Assert.Equal(hue, cp.HueForTests, 1); // hue retained

        Color? raised = null;
        cp.ValueChanged += c => raised = c;
        cp.DragSpectrumForTests(80, 90);

        Assert.Equal(hue, cp.HueForTests, 1);
        Assert.NotNull(raised);
        Assert.Equal(hue, ColorMath.RgbToHsv(raised!.Value).H, 1);
    }

    [Fact]
    public void CommitHex_ValidSets_InvalidReverts()
    {
        var cp = new ColorPicker { Value = new Color(0x10, 0xB9, 0x81) };
        cp.EnsureBuiltForTests();

        cp.CommitHexForTests("not-a-color");
        Assert.Equal(new Color(0x10, 0xB9, 0x81), cp.Value); // unchanged

        cp.CommitHexForTests("#ff0000");
        Assert.Equal(new Color(255, 0, 0), cp.Value);
    }

    [Fact]
    public void EmbeddedAndHexOnly_BuildWithoutThrowing()
    {
        var embedded = new ColorPicker { Embedded = true, Value = new Color(0x10, 0xB9, 0x81) };
        embedded.EnsureBuiltForTests();

        var hexOnly = new ColorPicker
        {
            ShowArea = false,
            ShowPresets = false,
            ShowTrigger = false,
            Value = new Color(0xF5, 0x9E, 0x0B),
        };
        hexOnly.EnsureBuiltForTests();

        Assert.Equal("#f59e0b", hexOnly.Hex);
    }

    [Fact]
    public void Disabled_DimsRoot()
    {
        var cp = new ColorPicker { Value = new Color(0x3B, 0x82, 0xF6) };
        cp.EnsureBuiltForTests();

        cp.Disabled = true;
        Assert.True(Math.Abs(cp.Opacity - 0.6f) < 0.001f);

        cp.Disabled = false;
        Assert.True(Math.Abs(cp.Opacity - 1f) < 0.001f);
    }

    [Fact]
    public void SwatchRadii_ReResolveLiveOnRadiusAxisSwitch()
    {
        try
        {
            var cp = new ColorPicker { Value = new Color(0x3B, 0x82, 0xF6) };
            cp.EnsureBuiltForTests();

            // Constructed under the default (Rounded) axis — the swatch/preset radii snapshot
            // whatever RadiusMd/RadiusSm were at build time.
            int? roundedMd = cp.SwatchForTests!.Radius;
            Assert.NotEmpty(cp.PresetItemsForTests);

            ThemeManager.SetRadius(Radius.Sharp);
            int sharpMd = ThemeManager.Current.RadiusMd;
            int sharpSm = ThemeManager.Current.RadiusSm;
            Assert.NotEqual(roundedMd, sharpMd); // axis switch must actually move the token

            cp.OnThemeChanged(); // simulates Window.RefreshThemeTree driving the live switch

            Assert.Equal(sharpMd, cp.SwatchForTests!.Radius);
            Assert.All(cp.PresetItemsForTests, item => Assert.Equal(sharpSm, item.Radius));
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    // ── Hug honesty (§13.1, Task 6.6): guard-only fill-type width ──

    [Fact]
    public void ColorSpectrum_Unbounded_FallsBackTo240()
    {
        var spectrum = new ColorSpectrum();
        var size = spectrum.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(240, size.Width);
    }

    [Fact]
    public void ColorSpectrum_Bounded_ReportsAvailableWidth()
    {
        var spectrum = new ColorSpectrum();
        Assert.Equal(300, spectrum.MeasureOverride(new Size(300, 160)).Width);
    }

    [Fact]
    public void HueSlider_Unbounded_FallsBackTo240()
    {
        var hue = new HueSlider();
        var size = hue.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(240, size.Width);
    }

    [Fact]
    public void HueSlider_Bounded_ReportsAvailableWidth()
    {
        var hue = new HueSlider();
        Assert.Equal(300, hue.MeasureOverride(new Size(300, 20)).Width);
    }

    // ── Spectrum corner leak (T-5.16) ──
    // Three separately-antialiased rounded fills (hue solid + two gradients) each leave their own AA
    // fringe; the black value layer only partially covers its own edge pixels so the saturated hue rims
    // through at the bottom corners. Fix: clip ONCE to the rounded rect, paint the three fills FLAT
    // inside it, then reset — a single AA edge (the clip's) instead of three mismatched ones.

    [Fact]
    public void ColorSpectrum_Paint_ClipsOnceAndFillsFlat()
    {
        var spectrum = new ColorSpectrum();
        var ctx = new RecordingDrawingContext();
        var area = new Rectangle(0, 0, 240, 160);

        spectrum.OnPaintContent(ctx, area);

        // Exactly one rounded clip, matching the content area — the sole source of the rounded corner.
        var clip = Assert.Single(ctx.RoundedClips);
        Assert.Equal(0f, clip.X);
        Assert.Equal(0f, clip.Y);
        Assert.Equal(240f, clip.W);
        Assert.Equal(160f, clip.H);
        Assert.True(clip.Radius > 0f, "spectrum clip must carry the theme's rounding");

        // Every rounded-rect fill left in the recording must be flat (radius 0) — any nonzero-radius
        // fill would reintroduce a second, mismatched AA edge inside the clip.
        Assert.All(ctx.Rects.Where(r => r.Op == "FillRoundedRect"), r => Assert.Equal(0f, r.Radius));

        // The saturation and value layers are gradients, which the recorder keeps apart from the rects:
        // both must be flat, cover the whole area and sit inside the clip bracket.
        int reset = Assert.Single(ctx.ResetClipSequences);
        Assert.Equal(2, ctx.Gradients.Count);
        Assert.All(
            ctx.Gradients,
            g =>
            {
                Assert.Equal(CornerRadius.Zero, g.Radius);
                Assert.Equal((0f, 0f, 240f, 160f), (g.X, g.Y, g.W, g.H));
                Assert.True(clip.Sequence < g.Sequence && g.Sequence < reset);
            }
        );

        // The clip is pushed before any background fill and popped again before painting returns.
        var backgroundFills = ctx.Rects.Where(r => r.Op is "FillRectangle" or "FillRoundedRect").ToList();
        Assert.NotEmpty(backgroundFills);
        Assert.All(backgroundFills, r => Assert.True(clip.Sequence < r.Sequence));
        Assert.Equal(0, ctx.ClipDepth);
    }

    [Fact]
    public void ColorSpectrum_Paint_ClipBalanced_EvenAtZeroRadius()
    {
        // Radius 0 still exercises the same clip/reset bracket (Sharp radius axis) — balance must not
        // depend on the corner actually rounding.
        try
        {
            ThemeManager.SetRadius(Radius.Sharp);
            var spectrum = new ColorSpectrum();
            var ctx = new RecordingDrawingContext();

            spectrum.OnPaintContent(ctx, new Rectangle(0, 0, 240, 160));

            Assert.Equal(0, ctx.ClipDepth);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void ColorSpectrum_Paint_SelectionIndicator_PaintsAfterSpectrumResetClip()
    {
        // T-5.16 coverage gap: the SV pointer (the ellipse at the current saturation/value) must paint
        // AFTER the spectrum's own clip bracket is released — painting it INSIDE the bracket would clip
        // the pointer's overhanging white/black ring to the rounded background rect.
        var spectrum = new ColorSpectrum();
        var ctx = new RecordingDrawingContext();

        spectrum.OnPaintContent(ctx, new Rectangle(0, 0, 240, 160));

        var resetClipSequence = Assert.Single(ctx.ResetClipSequences);
        var indicator = Assert.Single(ctx.Rects, r => r.Op == "FillEllipse");
        Assert.True(
            indicator.Sequence > resetClipSequence,
            $"selection indicator (seq {indicator.Sequence}) must paint after the spectrum's ResetClip (seq {resetClipSequence})"
        );
    }

    // ── ColorMath 8-digit #RRGGBBAA hex (T-5.17 alpha) ──

    [Fact]
    public void ToHexRgba_FormatsEightDigitLowercase() =>
        Assert.Equal("#3b82f680", ColorMath.ToHexRgba(new Color(0x3B, 0x82, 0xF6, 0x80)));

    [Fact]
    public void HexToColorRgba_ParsesEightDigit_PreservingAlpha() =>
        Assert.Equal(new Color(0x3B, 0x82, 0xF6, 0x80), ColorMath.HexToColorRgba("#3b82f680"));

    [Fact]
    public void HexToColorRgba_SixDigit_IsOpaque() =>
        Assert.Equal(new Color(0x3B, 0x82, 0xF6, 0xFF), ColorMath.HexToColorRgba("#3b82f6"));

    [Fact]
    public void HexToColorRgba_ExpandsFourDigitShorthand() =>
        Assert.Equal(new Color(0xFF, 0x00, 0x88, 0xCC), ColorMath.HexToColorRgba("#f08c"));

    [Fact]
    public void HexToColorRgba_And_ToHexRgba_RoundTrip()
    {
        foreach (var hex in new[] { "#3b82f680", "#00000000", "#ffffffff", "#10b981c0" })
            Assert.Equal(hex, ColorMath.ToHexRgba(ColorMath.HexToColorRgba(hex)!.Value));
    }

    // ── ColorPicker ShowAlpha (opt-in) ──

    [Fact]
    public void ShowAlpha_HexIsEightDigit()
    {
        var cp = new ColorPicker { ShowAlpha = true };
        cp.EnsureBuiltForTests();
        cp.Value = new Color(0x3B, 0x82, 0xF6, 0x80);
        Assert.Equal("#3b82f680", cp.Hex);
    }

    [Fact]
    public void ShowAlpha_CommitEightDigitHex_SetsAlpha()
    {
        var cp = new ColorPicker { ShowAlpha = true };
        cp.EnsureBuiltForTests();
        cp.CommitHexForTests("#3b82f680");
        Assert.Equal(new Color(0x3B, 0x82, 0xF6, 0x80), cp.Value);
    }

    [Fact]
    public void ShowAlpha_AlphaOnlyChange_RaisesValueChangedAndKeepsRgb()
    {
        var cp = new ColorPicker { ShowAlpha = true, Value = new Color(0x3B, 0x82, 0xF6) };
        cp.EnsureBuiltForTests();
        Color? raised = null;
        cp.ValueChanged += c => raised = c;

        cp.DragAlphaForTests(128);

        Assert.NotNull(raised);
        Assert.Equal(128, raised!.Value.A);
        Assert.Equal(new Color(0x3B, 0x82, 0xF6), new Color(raised.Value.R, raised.Value.G, raised.Value.B));
    }

    // ── AlphaSlider part (modelled on HueSlider) ──

    [Fact]
    public void AlphaSlider_ArrowKeys_ChangeAlpha()
    {
        var slider = new AlphaSlider { Alpha = 100 };
        bool changed = false;
        slider.Changed += () => changed = true;

        Assert.True(slider.OnKeyDown(0x27)); // VK_RIGHT
        Assert.Equal(101, slider.Alpha);
        Assert.True(changed);

        Assert.True(slider.OnKeyDown(0x25)); // VK_LEFT
        Assert.Equal(100, slider.Alpha);
    }

    [Fact]
    public void AlphaSlider_Unbounded_FallsBackTo240()
    {
        var a = new AlphaSlider();
        var size = a.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(240, size.Width);
    }

    [Fact]
    public void AlphaSlider_Bounded_ReportsAvailableWidth() =>
        Assert.Equal(300, new AlphaSlider().MeasureOverride(new Size(300, 20)).Width);

    [Fact]
    public void AlphaSlider_Paint_DrawsCheckerboardClippedToCapsule()
    {
        var slider = new AlphaSlider { Hue = 200, Width = 240 };
        var ctx = new RecordingDrawingContext();

        slider.OnPaintContent(ctx, new Rectangle(0, 0, 240, 14));

        // The capsule track is clipped once so the checkerboard/gradient never spill past the pill.
        Assert.Single(ctx.RoundedClips);
        // Reused ImageView checkerboard recipe: Surface1 base + Surface3 alternating cells.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Surface1);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Surface3);
        Assert.Equal(0, ctx.ClipDepth);
    }

    // ── Padding: pointer mapping and measure read the content box (spec 5.2) ──

    private static (float X, float Y) PaintedRingCentre(Control part)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(part, ctx, part.Width, part.Height);
        var ring = Assert.Single(ctx.Rects, r => r.Op == "FillEllipse");
        return (ring.X + ring.W / 2f, ring.Y + ring.H / 2f);
    }

    [Fact]
    public void ColorSpectrum_PressOnThePaintedRing_KeepsItsSaturationAndValue_WithPadding()
    {
        var spectrum = new ColorSpectrum
        {
            Width = 240,
            Height = 160,
            Padding = new Padding(20),
            Saturation = 25,
            Value = 50,
        };
        var (cx, cy) = PaintedRingCentre(spectrum);
        spectrum.Saturation = 0;
        spectrum.Value = 0;

        spectrum.OnMouseDown(MouseButton.Left, (int)MathF.Round(cx), (int)MathF.Round(cy));

        Assert.Equal(25.0, spectrum.Saturation, 3);
        Assert.Equal(50.0, spectrum.Value, 3);
    }

    [Fact]
    public void HueSlider_PressOnThePaintedRing_KeepsItsHue_WithPadding()
    {
        var hue = new HueSlider
        {
            Width = 240,
            Height = 14,
            Padding = new Padding(20, 0),
            Hue = 90,
        };
        var (cx, cy) = PaintedRingCentre(hue);
        hue.Hue = 0;

        hue.OnMouseDown(MouseButton.Left, (int)MathF.Round(cx), (int)MathF.Round(cy));

        Assert.Equal(90.0, hue.Hue, 3);
    }

    [Fact]
    public void AlphaSlider_PressOnThePaintedRing_KeepsItsAlpha_WithPadding()
    {
        var slider = new AlphaSlider
        {
            Width = 240,
            Height = 14,
            Padding = new Padding(20, 0),
            Hue = 200,
            Alpha = 51,
        };
        var (cx, cy) = PaintedRingCentre(slider);
        slider.Alpha = 255;

        slider.OnMouseDown(MouseButton.Left, (int)MathF.Round(cx), (int)MathF.Round(cy));

        Assert.Equal(51, slider.Alpha);
    }

    [Fact]
    public void ColorParts_Unbounded_MeasureGrowsByThePadding()
    {
        var unbounded = new Size(int.MaxValue, int.MaxValue);
        var padding = new Padding(10, 6, 14, 8);

        Assert.Equal(new Size(264, 174), new ColorSpectrum { Padding = padding }.MeasureOverride(unbounded));
        Assert.Equal(new Size(264, 28), new HueSlider { Padding = padding }.MeasureOverride(unbounded));
        Assert.Equal(new Size(264, 28), new AlphaSlider { Padding = padding }.MeasureOverride(unbounded));
        // A bounded width still stretches: the parts fill their row.
        Assert.Equal(
            300,
            new HueSlider { Padding = padding }
                .MeasureOverride(new Size(300, 40))
                .Width
        );
    }

    [Fact]
    public void ColorSpectrum_APressInThePaddingBand_ClampsToTheNearestEdge()
    {
        // Content box (20, 20, 200, 120): (5, 5) is above-left of it, (235, 155) below-right.
        var spectrum = new ColorSpectrum
        {
            Width = 240,
            Height = 160,
            Padding = new Padding(20),
            Saturation = 50,
            Value = 50,
        };

        spectrum.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.Equal((0.0, 100.0), (spectrum.Saturation, spectrum.Value));
        spectrum.OnMouseUp(MouseButton.Left, 5, 5);

        spectrum.OnMouseDown(MouseButton.Left, 235, 155);
        Assert.Equal((100.0, 0.0), (spectrum.Saturation, spectrum.Value));
    }

    [Fact]
    public void HueSlider_APressInThePaddingBand_ClampsToTheNearestEnd()
    {
        // Content box x 20..220: 5 is in the left band, 235 in the right one.
        var hue = new HueSlider
        {
            Width = 240,
            Height = 14,
            Padding = new Padding(20, 0),
            Hue = 90,
        };

        hue.OnMouseDown(MouseButton.Left, 5, 7);
        Assert.Equal(0.0, hue.Hue);
        hue.OnMouseUp(MouseButton.Left, 5, 7);

        hue.OnMouseDown(MouseButton.Left, 235, 7);
        Assert.Equal(360.0, hue.Hue);
    }

    // ── Default-off byte compatibility (acceptance criterion) ──

    [Fact]
    public void DefaultOff_HexSixDigit_ValueOpaque_NoAlphaSlider()
    {
        var cp = new ColorPicker { Value = new Color(0x3B, 0x82, 0xF6) };
        cp.EnsureBuiltForTests();

        Assert.False(cp.ShowAlpha);
        Assert.Equal("#3b82f6", cp.Hex);
        Assert.Equal(255, cp.Value.A);
        Assert.Null(cp.AlphaSliderForTests);
        Assert.False(cp.SwatchForTests!.ShowCheckerboard);
    }

    [Fact]
    public void DefaultOff_TranslucentValueAssigned_IsMaskedOpaque()
    {
        // Assigning a translucent colour while alpha is off exposes an opaque Value and 6-digit hex —
        // the alpha is retained internally but never surfaced.
        var cp = new ColorPicker { Value = new Color(0x3B, 0x82, 0xF6, 0x80) };
        cp.EnsureBuiltForTests();

        Assert.Equal(255, cp.Value.A);
        Assert.Equal("#3b82f6", cp.Hex);
    }

    [Fact]
    public void ShowAlphaAfterValue_PreservesAlpha_OrderIndependent()
    {
        // Initializer order runs Value (translucent) BEFORE ShowAlpha=true. The alpha must survive.
        var cp = new ColorPicker { Value = new Color(0x3B, 0x82, 0xF6, 0x80), ShowAlpha = true };
        cp.EnsureBuiltForTests();

        Assert.Equal(0x80, cp.Value.A);
        Assert.Equal("#3b82f680", cp.Hex);
    }

    // ── Swatch outline against its host ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Swatch_ColoredLikeItsHost_TakesTheStrongerOutline(bool showAlpha)
    {
        ThemeManager.Initialize(AppTheme.Light);
        var tokens = ThemeManager.Current;
        var host = new Panel { Surface = SurfaceLevel.Overlay };
        var cp = new ColorPicker
        {
            ShowAlpha = showAlpha,
            Value = tokens.SurfaceOverlay,
            Disabled = true,
        };
        host.Add(cp);
        cp.EnsureBuiltForTests();

        Assert.Equal(tokens.ForegroundSubtle, cp.SwatchForTests!.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Swatch_ContrastingWithItsHost_KeepsTheBorder()
    {
        ThemeManager.Initialize(AppTheme.Light);
        var tokens = ThemeManager.Current;
        var host = new Panel { Surface = SurfaceLevel.Overlay };
        var cp = new ColorPicker { Value = new Color(0xE1, 0x1D, 0x48) };
        host.Add(cp);
        cp.EnsureBuiltForTests();

        Assert.Equal(tokens.Border, cp.SwatchForTests!.CurrentBoxStyle.BorderColor);
    }
}
