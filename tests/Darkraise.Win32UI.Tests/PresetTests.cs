namespace Darkraise.Win32UI.Tests;

using System.Text.Json;
using Darkraise.Settings;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class PresetTests : IDisposable
{
    public PresetTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    [Fact]
    public void Each_preset_has_its_definition()
    {
        var standard = Presets.For(ThemePreset.Default);
        Assert.Equal("Default", standard.Name);
        Assert.Null(standard.BackgroundOverride);
        Assert.Null(standard.RadiusOverride);
        Assert.Null(standard.PostProcess);

        var flat = Presets.For(ThemePreset.Flat);
        Assert.Equal("Flat", flat.Name);
        Assert.Equal(SurfaceStyles.Default, flat.Surface);
        Assert.Equal(Radius.Subtle, flat.RadiusOverride);
    }

    [Theory]
    [InlineData(Radius.Sharp)]
    [InlineData(Radius.Rounded)]
    [InlineData(Radius.Pill)]
    public void Flat_keeps_subtle_corners_whatever_the_radius_setting(Radius radius)
    {
        ThemeManager.Initialize(radius: Radius.Subtle);
        var subtle = ThemeManager.Current;

        ThemeManager.Initialize(preset: ThemePreset.Flat, radius: radius);
        var flat = ThemeManager.Current;

        Assert.Equal(
            (subtle.RadiusSm, subtle.RadiusMd, subtle.RadiusLg, subtle.RadiusXl, subtle.RadiusButton),
            (flat.RadiusSm, flat.RadiusMd, flat.RadiusLg, flat.RadiusXl, flat.RadiusButton)
        );
    }

    [Theory]
    [InlineData("Fluent")]
    [InlineData("Glass")]
    [InlineData("SciFi")]
    [InlineData("Banana")]
    public void Converter_MapsRemovedOrUnknownPreset_ToDefault(string saved)
    {
        var state = JsonSerializer.Deserialize<ThemeState>($"{{\"Preset\":\"{saved}\"}}");
        Assert.Equal(ThemePreset.Default, state!.Preset);
    }

    [Theory]
    [InlineData(ThemePreset.Default)]
    [InlineData(ThemePreset.Flat)]
    public void Converter_RoundTripsEachPreset(ThemePreset preset)
    {
        var json = JsonSerializer.Serialize(new ThemeState { Preset = preset });
        Assert.Equal(preset, JsonSerializer.Deserialize<ThemeState>(json)!.Preset);
    }

    [Fact]
    public void A_saved_settings_file_naming_Flat_loads_Flat()
    {
        var state = JsonSerializer.Deserialize("{\"preset\":\"Flat\"}", ThemeStateJsonContext.Default.ThemeState);
        Assert.Equal(ThemePreset.Flat, state!.Preset);
    }

    [Fact]
    public void The_configured_preset_reaches_the_manager_when_no_theme_is_saved()
    {
        var config = new ApplicationConfiguration { Preset = ThemePreset.Flat };
        Assert.Equal(ThemePreset.Flat, ThemeState.FromConfiguration(config).Preset);

        ThemeBootstrap.InitializeFromConfiguration(config);

        Assert.Equal(ThemePreset.Flat, ThemeManager.Preset);
    }

    [Fact]
    public void A_saved_theme_wins_over_the_configured_preset()
    {
        var dir = Directory.CreateTempSubdirectory("drui-preset-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{\"theme\":{\"mode\":\"Dark\",\"preset\":\"Default\"}}");
            var store = new SettingsStore(
                new SettingsOptions { FilePath = path, TypeInfoResolver = ThemeStateJsonContext.Default }
            );

            var state = ThemeBootstrap.ResolveStartupTheme(
                store,
                store.Section<ThemeState>("theme"),
                new ApplicationConfiguration { Preset = ThemePreset.Flat }
            );

            Assert.Equal(ThemePreset.Default, state.Preset);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
