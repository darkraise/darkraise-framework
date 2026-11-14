namespace Darkraise.Win32UI.Tests;

using System.Reflection;
using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

[Collection("ThemeManager")]
public sealed class FlatPresetTokenTests : IDisposable
{
    public FlatPresetTokenTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private static ThemeTokens Tokens(
        ThemePreset preset,
        AppTheme theme = AppTheme.Dark,
        AccentPreset accent = AccentPreset.Default,
        SurfacePalette surface = SurfacePalette.Neutral,
        Density density = Density.Compact
    )
    {
        ThemeManager.Initialize(theme, accent, surface, preset: preset, density: density);
        return ThemeManager.Current;
    }

    private static readonly Func<ThemeTokens, float>[] TypeSizes =
    [
        t => t.FontSizeCaption,
        t => t.FontSizeSmall,
        t => t.FontSizeBody,
        t => t.FontSizeEmphasis,
        t => t.FontSizeTitle,
        t => t.FontSizeHeading,
        t => t.FontSizeDisplay,
        t => t.FontSizeSm,
        t => t.FontSizeMd,
        t => t.FontSizeLg,
        t => t.FontSizeXl,
    ];

    public static TheoryData<AppTheme, AccentPreset, SurfacePalette> Palettes =>
        new()
        {
            { AppTheme.Dark, AccentPreset.Default, SurfacePalette.Neutral },
            { AppTheme.Light, AccentPreset.Default, SurfacePalette.Neutral },
            { AppTheme.Dark, AccentPreset.Rose, SurfacePalette.Slate },
            { AppTheme.Light, AccentPreset.Emerald, SurfacePalette.Sand },
        };

    [Theory]
    [MemberData(nameof(Palettes))]
    public void Flat_keeps_every_colour_token_and_drops_the_shadows(AppTheme theme, AccentPreset accent, SurfacePalette surface)
    {
        var standard = Tokens(ThemePreset.Default, theme, accent, surface);
        var flat = Tokens(ThemePreset.Flat, theme, accent, surface);

        var colours = typeof(ThemeTokens)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(Color) || p.PropertyType == typeof(ColorSet));
        foreach (var property in colours)
            Assert.True(Equals(property.GetValue(standard), property.GetValue(flat)), $"{property.Name} differs");
        Assert.Equal(standard.ChartColors, flat.ChartColors);
        Assert.True(flat.Raise1.IsEmpty && flat.Raise2.IsEmpty && flat.Raise3.IsEmpty);
    }

    [Theory]
    [InlineData(Density.Compact, 25)]
    [InlineData(Density.Comfortable, 29)]
    [InlineData(Density.Spacious, 34)]
    public void ListRowHeight_is_the_cell_less_three_under_Flat_and_22_under_Default(Density density, int flat)
    {
        Assert.Equal(flat, Tokens(ThemePreset.Flat, density: density).ListRowHeight);
        Assert.Equal(22, Tokens(ThemePreset.Default, density: density).ListRowHeight);
    }

    [Theory]
    [InlineData(Density.Compact)]
    [InlineData(Density.Comfortable)]
    [InlineData(Density.Spacious)]
    public void Flat_type_is_two_pixels_larger_at_every_step_and_alias(Density density)
    {
        var standard = Tokens(ThemePreset.Default, density: density);
        var flat = Tokens(ThemePreset.Flat, density: density);
        foreach (var size in TypeSizes)
            Assert.Equal(size(standard) + 2f, size(flat));
    }

    [Fact]
    public void Flat_at_Compact_has_13px_small_and_14px_body_text_and_grows_with_density()
    {
        var compact = Tokens(ThemePreset.Flat, density: Density.Compact);
        Assert.Equal(13f, compact.FontSizeSmall);
        Assert.Equal(14f, compact.FontSizeBody);
        foreach (var density in new[] { Density.Comfortable, Density.Spacious })
        {
            var larger = Tokens(ThemePreset.Flat, density: density);
            Assert.True(larger.ListRowHeight > compact.ListRowHeight);
            foreach (var size in TypeSizes)
                Assert.True(size(larger) > size(compact));
        }
    }
}
