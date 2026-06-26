namespace Darkraise.Win32UI.Theming;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Tolerant string converter for persisted <see cref="ThemePreset"/> values. Maps removed or renamed
/// legacy preset names to their current equivalent and falls back to <see cref="ThemePreset.Default"/>
/// for anything unrecognised, so an upgraded app never fails to load a saved theme over a preset that
/// no longer exists. Reflection-free (NativeAOT-safe).
/// </summary>
public sealed class ThemePresetJsonConverter : JsonConverter<ThemePreset>
{
    public override ThemePreset Read(ref Utf8JsonReader reader, System.Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetString()?.ToLowerInvariant() switch
        {
            "fluent" => ThemePreset.Fluent,
            // Legacy "Glass" preset was rebuilt into Fluent.
            "glass" => ThemePreset.Fluent,
            "default" => ThemePreset.Default,
            // Removed "SciFi", or any unknown value, degrades to the baseline.
            _ => ThemePreset.Default,
        };

    public override void Write(Utf8JsonWriter writer, ThemePreset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
