namespace Darkraise.Tests.Win32UI;

using System.Text.Json;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class FluentPresetTests
{
    public FluentPresetTests() => ThemeManager.Initialize();

    [Fact]
    public void Fluent_UsesSolidCanvas_NotForcedGradient()
    {
        var def = Presets.For(ThemePreset.Fluent);
        Assert.Equal("Fluent", def.Name);
        // No forced gradient canvas (Glass's old behaviour) — Fluent follows the Background axis.
        Assert.Null(def.BackgroundOverride);
    }

    [Fact]
    public void Fluent_AppliesSofterBordersThanDefault()
    {
        ThemeManager.SetPreset(ThemePreset.Default);
        var defaultBorder = ThemeManager.Current.Border;

        ThemeManager.SetPreset(ThemePreset.Fluent);
        var fluentBorder = ThemeManager.Current.Border;

        Assert.NotEqual(defaultBorder, fluentBorder);
        // "Softer" is directional: Fluent borders are low-alpha (separation comes from surface
        // tints, not hard lines), so the border is more translucent than Default's.
        Assert.True(
            fluentBorder.A < defaultBorder.A,
            $"Fluent border alpha {fluentBorder.A} should be lower (softer) than Default's {defaultBorder.A}"
        );
    }

    [Fact]
    public void Converter_MigratesLegacyGlass_ToFluent()
    {
        var state = JsonSerializer.Deserialize<ThemeState>("{\"Preset\":\"Glass\"}");
        Assert.Equal(ThemePreset.Fluent, state!.Preset);
    }

    [Fact]
    public void Converter_MapsRemovedSciFi_ToDefault()
    {
        var state = JsonSerializer.Deserialize<ThemeState>("{\"Preset\":\"SciFi\"}");
        Assert.Equal(ThemePreset.Default, state!.Preset);
    }

    [Fact]
    public void Converter_MapsUnknownPreset_ToDefault()
    {
        var state = JsonSerializer.Deserialize<ThemeState>("{\"Preset\":\"Banana\"}");
        Assert.Equal(ThemePreset.Default, state!.Preset);
    }

    [Fact]
    public void Converter_RoundTripsFluent()
    {
        var json = JsonSerializer.Serialize(new ThemeState { Preset = ThemePreset.Fluent });
        var back = JsonSerializer.Deserialize<ThemeState>(json);
        Assert.Equal(ThemePreset.Fluent, back!.Preset);
    }

    [Fact]
    public void ApplyMica_NullHandle_IsSafeNoOp()
    {
        // Must not throw regardless of OS; IsMicaSupported is a deterministic capability flag.
        WindowsBackdrop.ApplyMica(IntPtr.Zero, enable: true);
        WindowsBackdrop.ApplyMica(IntPtr.Zero, enable: false);
        _ = WindowsBackdrop.IsMicaSupported;
    }
}
