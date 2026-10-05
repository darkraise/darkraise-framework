using System.Text.Json;
using System.Text.Json.Serialization;

namespace Darkraise.Imaging.Testing;

public sealed record ToleranceFile(int SchemaVersion, ToleranceRow[] Rows);

// `depth` is 8 | 16 | "both" — a JsonElement so both numbers and the string parse; the loader
// (and ToleranceLoosening) inspect ValueKind. Every other DTO field is strongly typed.
public sealed record ToleranceRow(
    string Id,
    JsonElement Depth,
    string Basis,
    double MaxPerChannelDelta,
    double? MeanDelta = null,
    double? MinSsim = null,
    double? MinIoU = null,
    string? DecisionRef = null
);

public sealed record RegisterFile(int SchemaVersion, RegisterAsset[] Assets);

public sealed record RegisterAsset(
    string Id,
    string Kind,
    string[] RequirementIds,
    string OwningDoc,
    string PathGlob,
    string Storage,
    string Gate,
    string? Provenance = null,
    string? PassCriteriaRef = null
);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip
)]
[JsonSerializable(typeof(ToleranceFile))]
[JsonSerializable(typeof(RegisterFile))]
public sealed partial class ImagingTestingJsonContext : JsonSerializerContext;
