namespace Darkraise.Tests.Win32UI;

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
}
