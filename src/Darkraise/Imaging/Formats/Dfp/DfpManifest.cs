using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Formats.Dfp;

// The .dfp manifest DTO graph (doc 10 §The .dfp container, §Data structures). This is a pure mapping layer:
// primitives/strings only, adjustment/text/shape/effect payloads carried opaquely as JsonElement so the
// revision<->manifest mapping (Task 8) owns the typed (de)serialization via DfpJsonContext. Every extensible
// DTO carries [JsonExtensionData] so unknown fields written by a newer version round-trip untouched
// (versioning policy: unknown fields ignored-but-preserved, never a minReader bump).
public sealed record DfpManifest
{
    public int Version { get; init; } = 1;
    public int MinReader { get; init; } = 1;
    public required DfpCanvas Canvas { get; init; }
    public required DfpNodeDto Root { get; init; }

    private readonly ImmutableArray<DfpAlphaChannelDto> _alphaChannels = [];

    // Normalize default→empty (see DfpNodeDto.Effects): a manifest from a newer writer may omit these arrays,
    // and source-gen would then hand deserialization a default ImmutableArray that throws on re-serialize.
    public ImmutableArray<DfpAlphaChannelDto> AlphaChannels
    {
        get => _alphaChannels;
        init => _alphaChannels = value.IsDefault ? [] : value;
    }

    private readonly ImmutableArray<DfpGuideDto> _guides = [];

    public ImmutableArray<DfpGuideDto> Guides
    {
        get => _guides;
        init => _guides = value.IsDefault ? [] : value;
    }

    // A plain nullable array, unlike its neighbours: null is omitted on write, so a document without slices
    // writes the same manifest a build before slices did.
    public DfpSliceDto[]? Slices { get; init; }

    public DfpMetadataRef? Metadata { get; init; }
    public DfpDevelopDto? Develop { get; init; }

    // File provenance, not document state (modder-adoption spec D-MA6): an opaque string the host supplied
    // when it wrote a flattened copy beside this .dfp, so it can tell whether that copy still matches.
    // Rebuilt from the revision on every save, so a save that supplies none drops it: the safe direction.
    public string? SourceFingerprint { get; init; }

    private readonly ImmutableArray<DfpSurfaceDto> _surfaces = [];

    // Per-surface pixel dimensions (additive; doc 10 §Versioning policy — additive, no minReader bump). The
    // frozen tile-map tuple keys tiles by (surfaceId, tileX, tileY) only, so without this table FromManifest
    // must assume every surface is canvas-sized and would inflate a sub-canvas surface (crop/paste/float) or
    // lose tiles off a super-canvas one (arbitrary rotate). A reader that omits it falls back to canvas size.
    public ImmutableArray<DfpSurfaceDto> Surfaces
    {
        get => _surfaces;
        init => _surfaces = value.IsDefault ? [] : value;
    }

    public required DfpTileMap TileMap { get; init; }

    // Extension data must be set post-construction (STJ forbids binding it to a constructor parameter), so a
    // plain setter is required here rather than init — the surrounding record stays otherwise immutable.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// PixelDepth reserves "F32" (D4): v1 readers reject it via MinReader — that rejection is Task 10's; the
// schema here accepts the string structurally so a v2 file round-trips its canvas header.
public sealed record DfpCanvas(
    int Width,
    int Height,
    double Ppi,
    string ColorDepth,
    string ColorType,
    string PixelDepth,
    string ProfileRef
)
{
    // A body property (not a primary-constructor parameter) so STJ can bind extension data post-construction
    // on this otherwise-positional record.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

public sealed record DfpAlphaChannelDto(uint Id, string Name, int SurfaceId)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

public sealed record DfpGuideDto(uint Id, string Orientation, double Position)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

public sealed record DfpSliceDto(uint Id, string Name, int X, int Y, int Width, int Height)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// EXIF/XMP bodies live at metadata/exif.bin and metadata/xmp.xml; the manifest only flags their presence. IPTC
// (metadata/iptc.bin) has no flag: the reader loads the entry whenever it is present.
public sealed record DfpMetadataRef(bool HasExif, bool HasXmp);

// Records one registered surface's own pixel dimensions + tile format so the resolver rebuilds it at its true
// extent rather than assuming canvas size. Format is a channels+depth token (Bgra8 | Bgra16 | Alpha8 | ...).
public sealed record DfpSurfaceDto(int SurfaceId, int Width, int Height, string Format)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

public sealed record DfpTileMap
{
    private readonly ImmutableArray<DfpTileEntry> _entries = [];

    public DfpTileMap(ImmutableArray<DfpTileEntry> entries) => Entries = entries;

    public ImmutableArray<DfpTileEntry> Entries
    {
        get => _entries;
        init => _entries = value.IsDefault ? [] : value;
    }
}

// (surfaceId, tileX, tileY) -> (chunk, offset, length, crc32, encoding[, uniformValue]); the tuple is shared
// with doc 11's recovery store. Encoding is one of Raw | Deflate | Uniform (Uniform inlines UniformValue).
public sealed record DfpTileEntry(
    int SurfaceId,
    int TileX,
    int TileY,
    string Encoding,
    int Chunk,
    long Offset,
    int Length,
    uint Crc32,
    ulong UniformValue
)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// The develop section (D30, FR-DEV-03): doc 15's DevelopState carried opaquely (Parameters) plus its source
// reference, base-layer id, and develop schema version. Typed develop (de)serialization is doc 15's.
public sealed record DfpDevelopDto(
    // Nullable for the same reason DfpAdjustmentDto.Parameters is: a default JsonElement is Undefined and
    // CANNOT be written, so a section that arrived with no "parameters" member must re-serialize as an
    // absent field rather than throwing InvalidOperationException out of the writer. That matters here
    // because such a section is preserved and re-emitted verbatim, never rebuilt from a typed record.
    JsonElement? Parameters,
    // Nullable, as Source.Kind and BaseShape.Format are, so that a damaged section is a warning and not a failed open.
    DfpDevelopSourceDto? Source,
    uint BaseLayerId,
    int SchemaVersion
)
{
    // Hex SHA-256 of the base-layer pixels the last develop commit wrote (doc 15's
    // DevelopState.CommittedPixelsHash). The in-memory check that guards those pixels compares object
    // identity, which no file can carry, so this is the durable stand-in: a reader hashes the base layer
    // it rebuilt and only trusts it to be Develop's own output when the two match. Absent means "not
    // verifiable", which reads as warn — the safe direction across a file boundary.
    public string? CommittedSha256 { get; init; }

    // D113: absent at identity, so an untouched document writes the section v0.35 wrote.
    public DfpDevelopGeometryDto? Geometry { get; init; }

    // Always written. An older build carries it through a save untouched, which is what lets this
    // build notice a base layer that build reshaped.
    public DfpBaseShapeDto? BaseShape { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// Orientation is the EXIF Orientation value, 1 to 8 (doc 10 §Develop geometry).
public sealed record DfpDevelopGeometryDto(int Orientation, double Angle, double OriginX, double OriginY);

// Format is the surface table's token (Bgra8 | Bgra16).
public sealed record DfpBaseShapeDto(int X, int Y, int Width, int Height, string? Format);

// Kind is raw | embedded. A raw source stores path + SHA-256 only (never RAW bytes); an embedded source
// persists its pristine pixels as an ordinary surface (EmbeddedSurfaceId) in the tile map.
public sealed record DfpDevelopSourceDto(string? Kind, string? Path, string? Sha256, int? EmbeddedSurfaceId)
{
    // JsonElement, not DfpRawCameraDto, for the same reason DfpDevelopDto.Parameters is one line
    // apart from it: this section's contract is that an unreadable recipe degrades to a warning and
    // never fails the open (spec §3.2 -- "not as a failed open"). A typed member cannot keep that
    // promise, because a type mismatch anywhere in the block -- "camMul": "not an array" -- faults the
    // MANIFEST parse, long before ReadDevelop's try can turn it into a warning, and takes the baked
    // picture and every layer down with it to save a colour block ReadDevelop would have discarded.
    // Parsed and validated inside ReadDevelop instead, where a failure already has a defined outcome.
    public JsonElement? Camera { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// The camera's own colour facts, persisted so a reopened raw document needs nothing from the raw file
// (spec §3.2). Written by the raw arm only. Absent on every file written before v0.23 and on every
// embedded source, which is why the reader treats null as "fall back", never as "no colour".
//
// The shape both sides serialize THROUGH rather than the shape either side stores: DfpDevelopSourceDto
// carries the block as an opaque JsonElement, and this record is what the writer serializes into that
// element and what ReadDevelop deserializes back out of it.
//
// The values are passed through EXACTLY as LibRaw reported them and MUST NOT be normalised here or on
// read: PreMul's green is not unity, its fourth entry is zero on a three-colour sensor, and RgbCam is
// 3x4 with a zero fourth column. Every consumer already compensates; a helpful normalisation at this
// boundary would silently change rendered colour.
public sealed record DfpRawCameraDto(float[] CamMul, float[] PreMul, float[] RgbCam, string Make, string Model)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}
