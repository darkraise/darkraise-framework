namespace Darkraise.Win32UI.Theming;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Tolerant string converter for persisted <see cref="ThemePreset"/> values. Recognizes Flat and Windows
/// in any case. Removed legacy names ("Fluent", "Glass", "SciFi") and any unrecognised
/// value degrade to <see cref="ThemePreset.Default"/>, so an upgraded app never fails to load a saved theme
/// over a preset that no longer exists.
/// Reflection-free (NativeAOT-safe).
/// </summary>
public sealed class ThemePresetJsonConverter : JsonConverter<ThemePreset>
{
    public override ThemePreset Read(ref Utf8JsonReader reader, System.Type typeToConvert, JsonSerializerOptions options)
    {
        var saved = reader.GetString();
        if (string.Equals(saved, nameof(ThemePreset.Windows), StringComparison.OrdinalIgnoreCase))
            return ThemePreset.Windows;
        return string.Equals(saved, nameof(ThemePreset.Flat), StringComparison.OrdinalIgnoreCase)
            ? ThemePreset.Flat
            : ThemePreset.Default;
    }

    public override void Write(Utf8JsonWriter writer, ThemePreset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
