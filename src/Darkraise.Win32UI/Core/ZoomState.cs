namespace Darkraise.Win32UI.Core;

using System.Text.Json.Serialization;

/// <summary>The persisted app zoom: the <c>"zoom"</c> section of the settings file.</summary>
public sealed class ZoomState
{
    public int Level { get; set; }
}

/// <summary>
/// Source-generated metadata for <see cref="ZoomState"/>, so zoom persistence works where reflection-based
/// JSON is off (NativeAOT, or an app built with <c>PublishAot</c>, which switches it off in Debug too).
/// Public so such an app can combine it into a store of its own.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ZoomState))]
public sealed partial class ZoomStateJsonContext : JsonSerializerContext;
