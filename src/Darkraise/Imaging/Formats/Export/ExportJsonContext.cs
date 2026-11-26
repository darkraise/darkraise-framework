using System.Text.Json.Serialization;

namespace Darkraise.Imaging.Formats.Export;

// AOT-safe, reflection-free serialization for export-preset persistence (NFR-12): source-gen only, no
// reflection path. File-format options: camelCase names, enums as strings, nulls omitted — same
// conventions as DfpJsonContext.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true
)]
[JsonSerializable(typeof(ExportPresetFile))]
[JsonSerializable(typeof(ExportPreset))]
[JsonSerializable(typeof(GifOptions))]
internal sealed partial class ExportJsonContext : JsonSerializerContext { }
