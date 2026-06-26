namespace Darkraise.Tests.Win32UI;

using System.Text.Json;
using Darkraise.Win32UI.Theming;

public class PresetTests
{
    [Fact]
    public void Default_IsTheOnlyPreset()
    {
        var def = Presets.For(ThemePreset.Default);
        Assert.Equal("Default", def.Name);
        // The baseline follows the Background axis — no forced gradient canvas.
        Assert.Null(def.BackgroundOverride);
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

    [Fact]
    public void Converter_RoundTripsDefault()
    {
        var json = JsonSerializer.Serialize(new ThemeState { Preset = ThemePreset.Default });
        var back = JsonSerializer.Deserialize<ThemeState>(json);
        Assert.Equal(ThemePreset.Default, back!.Preset);
    }
}
