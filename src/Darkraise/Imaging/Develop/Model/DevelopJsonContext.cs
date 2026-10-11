using System.Text.Json.Serialization;

namespace Darkraise.Imaging.Develop;

// Source-generated so the develop schema stays AOT-clean (NFR-12). The options below are the .dfp
// FILE-FORMAT contract, not a style choice: this payload is embedded in the manifest, so it must match
// DfpJsonContext (Formats/Dfp/DfpJsonContext.cs:16-17) - camelCase, enums as strings so a later enum
// insertion cannot reinterpret an existing file, nulls omitted. Unknown members are preserved by the
// .dfp layer (doc 10 tolerance rules), not here.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true
)]
[JsonSerializable(typeof(DevelopParameters))]
[JsonSerializable(typeof(DevelopPreset))]
public sealed partial class DevelopJsonContext : JsonSerializerContext;
