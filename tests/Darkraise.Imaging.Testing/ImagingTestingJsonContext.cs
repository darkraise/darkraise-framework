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
    string? ReferenceSha256 = null,
    string[]? Frames = null,
    int? LoopCount = null,
    long[]? DelayTicks = null,
    string[]? Warnings = null,
    string[]? SubImages = null,
    string? PixelFormat = null,
    int[][]? FrameSizes = null,
    string[]? Groups = null,
    string? Oracle = null,
    string? OracleCheck = null,
    int? Width = null,
    int? Height = null,
    int? Channels = null,
    string? Exception = null
);

public sealed record ConformanceDecodeRow(string? Scale);

// encode.json; nullable for the same reason as ConformanceManifestFile.
public sealed record EncodeManifestFile(
    int SchemaVersion,
    ConformanceReferenceRow? Reference,
    EncodeSourceRow[]? Sources,
    EncodeCaseRow[]? Cases
);

public sealed record EncodeSourceRow(string? File, string? Sha256);

public sealed record EncodeCaseRow(
    string? Id,
    string? Source,
    int? Quality,
    string? Subsampling,
    string? Mode,
    EncodeMetadataRow? Metadata,
    int? Orientation,
    string? Expected,
    string? Sha256
);

public sealed record EncodeMetadataRow(string? Exif, string? Xmp, string? Icc, string? Iptc);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip
)]
[JsonSerializable(typeof(ToleranceFile))]
[JsonSerializable(typeof(RegisterFile))]
[JsonSerializable(typeof(ConformanceManifestFile))]
[JsonSerializable(typeof(EncodeManifestFile))]
public sealed partial class ImagingTestingJsonContext : JsonSerializerContext;
