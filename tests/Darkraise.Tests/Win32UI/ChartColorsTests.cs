namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// design-system.md §3.5: <c>ChartColors[0]</c> tracks the live accent (<c>Primary.Base</c>);
/// slots 1-4 are fixed authored hexes, identical in both modes, and never equal a semantic hue.
/// Replaces the old accent-ring walk, which could land a slot on Info/Warning/Destructive/Success
/// and mis-anchored <see cref="AccentPreset.Default"/> to Red (a missed <c>IndexOf</c> lookup).
/// </summary>
[Collection("ThemeManager")]
public class ChartColorsTests
{
    [Theory]
    [InlineData(AppTheme.Dark, AccentPreset.Default)]
    [InlineData(AppTheme.Light, AccentPreset.Default)]
    [InlineData(AppTheme.Dark, AccentPreset.Purple)]
    [InlineData(AppTheme.Light, AccentPreset.Purple)]
    public void Slot0_TracksTheLiveAccentPrimaryBase(AppTheme theme, AccentPreset accent)
    {
        ThemeManager.Initialize(theme, accent);
        Assert.Equal(ThemeManager.Current.Primary.Base, ThemeManager.Current.ChartColors[0]);
    }

    [Fact]
    public void Slot0_TracksACustomAccentColor()
    {
        // A custom (non-preset) accent is the most literal "live accent" case — the old
        // AccentPreset-keyed ring walk had no way to represent this at all.
        ThemeManager.Initialize();
        var custom = new Color(10, 20, 30);
        ThemeManager.SetAccent(custom);
        Assert.Equal(custom, ThemeManager.Current.ChartColors[0]);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void Slots1To4_MatchTheFixedAuthoredHexes(AppTheme theme)
    {
        ThemeManager.Initialize(theme);
        var chart = ThemeManager.Current.ChartColors;
        Assert.Equal(Color.FromArgb(0x5B, 0x6E, 0xF0), chart[1]); // indigo
        Assert.Equal(Color.FromArgb(0x8B, 0x7C, 0xF6), chart[2]); // violet
        Assert.Equal(Color.FromArgb(0xAB, 0x89, 0x21), chart[3]); // gold (darkened to clear the §10 3:1 light floor)
        Assert.Equal(Color.FromArgb(0xF0, 0x62, 0x92), chart[4]); // rose
    }

    [Fact]
    public void Slots1To4_AreIdenticalInBothThemeModes()
    {
        ThemeManager.Initialize(AppTheme.Dark);
        var dark = ThemeManager.Current.ChartColors[1..5];
        ThemeManager.Initialize(AppTheme.Light);
        var light = ThemeManager.Current.ChartColors[1..5];
        Assert.Equal(dark, light);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void NoChartSlot_EqualsASemanticHueBase(AppTheme theme)
    {
        // Default accent (Teal) keeps Primary clear of the Red/Amber/Emerald/Blue semantic
        // anchors, so this isolates the chart palette's own no-semantic-collision guarantee.
        ThemeManager.Initialize(theme);
        var tokens = ThemeManager.Current;
        Color[] semantics = [tokens.Destructive.Base, tokens.Warning.Base, tokens.Success.Base, tokens.Info.Base];
        foreach (var slot in tokens.ChartColors)
        {
            foreach (var semantic in semantics)
            {
                Assert.NotEqual(semantic, slot);
            }
        }
    }
}
