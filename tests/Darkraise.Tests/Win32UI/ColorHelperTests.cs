using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

namespace Darkraise.Tests.Win32UI;

public class ColorHelperTests
{
    [Fact]
    public void GetContrastForeground_DarkColor_ReturnsWhite()
    {
        var fg = ColorHelper.GetContrastForeground(new Color(0, 0, 128));
        Assert.True(fg.R > 200);
    }

    [Fact]
    public void GetContrastForeground_BrightColor_ReturnsDark()
    {
        var fg = ColorHelper.GetContrastForeground(new Color(255, 255, 0));
        Assert.True(fg.R < 50);
    }

    // White stays the foreground whenever it clears the tuned 2:1 floor (user decision
    // 2026-07-03: web-template look wins over strict WCAG here) — pure ratio maximization
    // would flip Blue/Red/Violet to near-black, which reads as black text on an accent fill.
    [Theory]
    [InlineData(AccentPreset.Blue)]
    [InlineData(AccentPreset.Red)]
    [InlineData(AccentPreset.Violet)]
    [InlineData(AccentPreset.Emerald)]
    [InlineData(AccentPreset.Sky)]
    [InlineData(AccentPreset.Orange)]
    // Green sits just under the luminance ceiling — it must stay white so only Amber flips.
    [InlineData(AccentPreset.Green)]
    public void GetContrastForeground_MidLuminanceAccents_KeepLightForeground(AccentPreset preset)
    {
        var fg = ColorHelper.GetContrastForeground(AccentPalette.Shade(preset, 500));
        Assert.True(fg.R > 200, $"{preset}-500 should get the light foreground, got {fg}");
    }

    // Very luminous accents take the dark foreground — either white drops under 2:1
    // (Yellow/Lime), or it clears the floor yet still reads as illegibly low-contrast
    // near-white text (Amber). The 2026-07-02 review's illegible-white-checkmark cases.
    [Theory]
    [InlineData(AccentPreset.Yellow)]
    [InlineData(AccentPreset.Lime)]
    [InlineData(AccentPreset.Amber)]
    public void GetContrastForeground_BrightAccents_TakeDarkForeground(AccentPreset preset)
    {
        var fg = ColorHelper.GetContrastForeground(AccentPalette.Shade(preset, 500));
        Assert.True(fg.R < 50, $"{preset}-500 should get the dark foreground, got {fg}");
    }

    [Fact]
    public void HslRoundTrip_PreservesColor()
    {
        var original = new Color(100, 150, 200);
        var (h, s, l) = ColorHelper.ToHsl(original);
        var back = ColorHelper.FromHsl(h, s, l);
        Assert.InRange(Math.Abs(original.R - back.R), 0, 1);
        Assert.InRange(Math.Abs(original.G - back.G), 0, 1);
        Assert.InRange(Math.Abs(original.B - back.B), 0, 1);
    }

    [Fact]
    public void HslRoundTrip_PureRed()
    {
        var original = new Color(255, 0, 0);
        var (h, s, l) = ColorHelper.ToHsl(original);
        Assert.InRange(h, 0f, 1f); // hue ~0
        Assert.InRange(s, 0.99f, 1.01f);
        var back = ColorHelper.FromHsl(h, s, l);
        Assert.InRange(Math.Abs(original.R - back.R), 0, 1);
        Assert.InRange(Math.Abs(original.G - back.G), 0, 1);
        Assert.InRange(Math.Abs(original.B - back.B), 0, 1);
    }

    [Fact]
    public void HslRoundTrip_Gray()
    {
        var original = new Color(128, 128, 128);
        var (h, s, l) = ColorHelper.ToHsl(original);
        Assert.Equal(0f, s); // achromatic
        var back = ColorHelper.FromHsl(h, s, l);
        Assert.InRange(Math.Abs(original.R - back.R), 0, 1);
    }

    [Fact]
    public void HslRoundTrip_PreservesAlpha()
    {
        var original = new Color(100, 150, 200, 128);
        var (h, s, l) = ColorHelper.ToHsl(original);
        var back = ColorHelper.FromHsl(h, s, l, original.A);
        Assert.Equal(128, back.A);
    }

    [Fact]
    public void ShiftLightness_Positive_MakesLighter()
    {
        var dark = new Color(50, 50, 50);
        var lighter = ColorHelper.ShiftLightness(dark, 0.1f);
        Assert.True(ColorHelper.GetLuminance(lighter) > ColorHelper.GetLuminance(dark));
    }

    [Fact]
    public void ShiftLightness_Negative_MakesDarker()
    {
        var light = new Color(200, 200, 200);
        var darker = ColorHelper.ShiftLightness(light, -0.1f);
        Assert.True(ColorHelper.GetLuminance(darker) < ColorHelper.GetLuminance(light));
    }

    [Fact]
    public void ShiftLightness_ClampAtMax()
    {
        var white = new Color(255, 255, 255);
        var shifted = ColorHelper.ShiftLightness(white, 0.5f);
        Assert.InRange(shifted.R, 254, 255);
    }

    [Fact]
    public void ShiftLightness_ClampAtMin()
    {
        var black = new Color(0, 0, 0);
        var shifted = ColorHelper.ShiftLightness(black, -0.5f);
        Assert.InRange(shifted.R, 0, 1);
    }

    [Fact]
    public void GetLuminance_Black_IsZero()
    {
        Assert.Equal(0.0, ColorHelper.GetLuminance(new Color(0, 0, 0)));
    }

    [Fact]
    public void GetLuminance_White_IsOne()
    {
        Assert.Equal(1.0, ColorHelper.GetLuminance(new Color(255, 255, 255)), 2);
    }

    [Fact]
    public void GetLuminance_MidGray_InRange()
    {
        var luminance = ColorHelper.GetLuminance(new Color(128, 128, 128));
        Assert.InRange(luminance, 0.2, 0.3);
    }
}
