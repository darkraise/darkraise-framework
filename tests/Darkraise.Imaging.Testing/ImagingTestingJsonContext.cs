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

// Every field is nullable so ConformanceManifest.Load names a missing one instead of the serializer's message.
public sealed record ConformanceManifestFile(
    int SchemaVersion,
    string? Format,
    string? ToleranceId,
    ConformanceReferenceRow? Reference,
    ConformanceCaseRow[]? Cases
);

public sealed record ConformanceReferenceRow(string? Library, string? Version, string? Compiler, string? Os, string? Canonical);

public sealed record ConformanceCaseRow(
    string? Id,
    string? Input,
    string? Sha256,
    string? Outcome,
    string? Reference = null,
    string? ReferenceMessage = null,
    string? Pending = null,
    ConformanceDecodeRow? Decode = null,
    string? ReferenceSha256 = null
);

public sealed record ConformanceDecodeRow(string? Scale);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip
)]
[JsonSerializable(typeof(ToleranceFile))]
[JsonSerializable(typeof(RegisterFile))]
[JsonSerializable(typeof(ConformanceManifestFile))]
public sealed partial class ImagingTestingJsonContext : JsonSerializerContext;
