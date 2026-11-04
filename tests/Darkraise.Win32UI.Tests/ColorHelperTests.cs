using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

namespace Darkraise.Win32UI.Tests;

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

    // White stays the foreground only while it clears WCAG AA (4.5:1); otherwise the better of
    // white and near-black wins (owner ruling 2026-11-04, superseding the 2026-07-03 2:1 floor).
    [Theory]
    [InlineData(AccentPreset.Blue, 500)]
    [InlineData(AccentPreset.Red, 500)]
    [InlineData(AccentPreset.Violet, 500)]
    [InlineData(AccentPreset.Emerald, 500)]
    [InlineData(AccentPreset.Sky, 500)]
    [InlineData(AccentPreset.Orange, 500)]
    [InlineData(AccentPreset.Green, 500)]
    [InlineData(AccentPreset.Yellow, 500)]
    [InlineData(AccentPreset.Lime, 500)]
    [InlineData(AccentPreset.Amber, 500)]
    [InlineData(AccentPreset.Blue, 600)]
    [InlineData(AccentPreset.Red, 600)]
    [InlineData(AccentPreset.Violet, 600)]
    [InlineData(AccentPreset.Emerald, 600)]
    [InlineData(AccentPreset.Sky, 600)]
    [InlineData(AccentPreset.Orange, 600)]
    [InlineData(AccentPreset.Green, 600)]
    public void GetContrastForeground_PicksWhiteOnlyWhenItClearsAa(AccentPreset preset, int shade)
    {
        var fill = AccentPalette.Shade(preset, shade);
        var fg = ColorHelper.GetContrastForeground(fill);
        var white = new Color(250, 250, 250);
        var black = new Color(10, 10, 10);
        var whiteRatio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(fill), ColorHelper.GetLuminance(white));
        var blackRatio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(fill), ColorHelper.GetLuminance(black));
        var expected = whiteRatio >= 4.5 || whiteRatio > blackRatio ? white : black;
        Assert.True(
            fg == expected,
            $"{preset}-{shade}: white {whiteRatio:F2}:1, near-black {blackRatio:F2}:1, expected {expected} but got {fg}"
        );
    }

    // The DST modder's accents: Blue-500 in the dark theme (white is 3.64:1) takes the dark label,
    // Blue-600 in the light theme (white is 5.17:1) keeps white.
    [Fact]
    public void GetContrastForeground_Blue500_TakesDarkForeground()
    {
        var fg = ColorHelper.GetContrastForeground(new Color(60, 131, 246));
        Assert.True(fg.R < 50, $"got {fg}");
    }

    [Fact]
    public void GetContrastForeground_Blue600_KeepsLightForeground()
    {
        var fg = ColorHelper.GetContrastForeground(new Color(36, 99, 235));
        Assert.True(fg.R > 200, $"got {fg}");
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

    [Fact]
    public void EnsureContrast_AlreadyClearsFloor_ReturnsColorUnchanged()
    {
        var white = new Color(255, 255, 255);
        var black = new Color(0, 0, 0);
        var result = ColorHelper.EnsureContrast(white, black, 3.0);
        Assert.Equal(white, result);
    }

    // Polar (near-black) background — the crossover heuristic and the naive ">0.5" heuristic agree
    // here, so this pins the walk still picks white (unchanged behaviour) once the direction is
    // chosen by achievable ceiling instead of raw luminance.
    [Fact]
    public void EnsureContrast_DarkPolarBackground_WalksTowardWhite_ClearsFloor()
    {
        var background = new Color(10, 10, 10); // luminance ~0.0013
        var grey = new Color(60, 60, 60); // fails 3:1 against this background initially
        var result = ColorHelper.EnsureContrast(grey, background, 3.0);

        double ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(result), ColorHelper.GetLuminance(background));
        Assert.True(ratio >= 3.0, $"result vs background = {ratio:F4}:1 < 3.0:1 floor");
        Assert.True(
            ColorHelper.GetLuminance(result) > ColorHelper.GetLuminance(grey),
            "a dark background should walk the candidate lighter, toward white"
        );
    }

    // The bug this test guards against: luminance 0.34 is BELOW the naive ">0.5 => darken" split, so
    // the old heuristic walked toward white — whose ceiling (1.05/(0.34+0.05) ~= 2.69:1) can never
    // clear a 3:1 floor, silently returning a result under the requested ratio. The correct crossover
    // (by achievable ceiling, not raw luminance) sits at ~0.179, well below 0.34, so this background
    // must walk toward BLACK (ceiling ~(0.34+0.05)/0.05 ~= 7.8:1) to have any chance of clearing 3:1.
    [Fact]
    public void EnsureContrast_MidLuminanceBackground_PicksHigherCeilingPole_ClearsFloor()
    {
        var background = new Color(158, 158, 158); // luminance ~0.34
        var grey = new Color(158, 158, 158); // contrast exactly 1:1 against itself — forces the walk
        var result = ColorHelper.EnsureContrast(grey, background, 3.0);

        double ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(result), ColorHelper.GetLuminance(background));
        Assert.True(ratio >= 3.0, $"result vs background = {ratio:F4}:1 < 3.0:1 floor (mid-luminance wrong-pole regression)");
        Assert.True(
            ColorHelper.GetLuminance(result) < ColorHelper.GetLuminance(background),
            "a 0.34-luminance background must walk the candidate DARKER, toward black, not toward white"
        );
    }
}
