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
/// <summary>The manifest of a <c>.dfp</c> file: the whole document but its pixels.</summary>
public sealed record DfpManifest
{
    /// <summary>The version of the format that wrote the file.</summary>
    public int Version { get; init; } = 1;

    /// <summary>The oldest version of the reader that can read the file.</summary>
    public int MinReader { get; init; } = 1;

    /// <summary>The canvas.</summary>
    public required DfpCanvas Canvas { get; init; }

    /// <summary>The group that holds every layer.</summary>
    public required DfpNodeDto Root { get; init; }

    private readonly ImmutableArray<DfpAlphaChannelDto> _alphaChannels = [];

    // Normalize default→empty (see DfpNodeDto.Effects): a manifest from a newer writer may omit these arrays,
    // and source-gen would then hand deserialization a default ImmutableArray that throws on re-serialize.
    /// <summary>The saved alpha channels.</summary>
    public ImmutableArray<DfpAlphaChannelDto> AlphaChannels
    {
        get => _alphaChannels;
        init => _alphaChannels = value.IsDefault ? [] : value;
    }

    private readonly ImmutableArray<DfpGuideDto> _guides = [];

    /// <summary>The guides.</summary>
    public ImmutableArray<DfpGuideDto> Guides
    {
        get => _guides;
        init => _guides = value.IsDefault ? [] : value;
    }

    // A plain nullable array, unlike its neighbours: null is omitted on write, so a document without slices
    // writes the same manifest a build before slices did.
    /// <summary>The slices; null when there are none.</summary>
    public DfpSliceDto[]? Slices { get; init; }

    /// <summary>Which metadata the file holds.</summary>
    public DfpMetadataRef? Metadata { get; init; }

    /// <summary>How the base layer was developed, for a document that began as a photograph.</summary>
    public DfpDevelopDto? Develop { get; init; }

    // File provenance, not document state (modder-adoption spec D-MA6): an opaque string the host supplied
    // when it wrote a flattened copy beside this .dfp, so it can tell whether that copy still matches.
    // Rebuilt from the revision on every save, so a save that supplies none drops it: the safe direction.
    /// <summary>What the host gave to know the flattened copy of this save by.</summary>
    public string? SourceFingerprint { get; init; }

    private readonly ImmutableArray<DfpSurfaceDto> _surfaces = [];

    // Per-surface pixel dimensions (additive; doc 10 §Versioning policy — additive, no minReader bump). The
    // frozen tile-map tuple keys tiles by (surfaceId, tileX, tileY) only, so without this table FromManifest
    // must assume every surface is canvas-sized and would inflate a sub-canvas surface (crop/paste/float) or
    // lose tiles off a super-canvas one (arbitrary rotate). A reader that omits it falls back to canvas size.
    /// <summary>The sizes and the pixel formats of the surfaces.</summary>
    public ImmutableArray<DfpSurfaceDto> Surfaces
    {
        get => _surfaces;
        init => _surfaces = value.IsDefault ? [] : value;
    }

    /// <summary>Where the pixels of each tile are.</summary>
    public required DfpTileMap TileMap { get; init; }

    // Extension data must be set post-construction (STJ forbids binding it to a constructor parameter), so a
    // plain setter is required here rather than init — the surrounding record stays otherwise immutable.
    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// PixelDepth reserves "F32" (D4): v1 readers reject it via MinReader — that rejection is Task 10's; the
// schema here accepts the string structurally so a v2 file round-trips its canvas header.
/// <summary>The canvas of a document.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Ppi">The pixels an inch.</param>
/// <param name="ColorDepth">The bits a channel.</param>
/// <param name="ColorType">The kind of colour.</param>
/// <param name="PixelDepth">The form of the numbers of a pixel.</param>
/// <param name="ProfileRef">The colour profile.</param>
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
    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>A saved alpha channel.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="SurfaceId">The surface with its pixels.</param>
public sealed record DfpAlphaChannelDto(uint Id, string Name, int SurfaceId)
{
    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>A guide.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Orientation">Whether it runs across or down.</param>
/// <param name="Position">Its place on the canvas.</param>
public sealed record DfpGuideDto(uint Id, string Orientation, double Position)
{
    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>A slice: a named part of the canvas.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="X">Its left edge.</param>
/// <param name="Y">Its top edge.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
public sealed record DfpSliceDto(uint Id, string Name, int X, int Y, int Width, int Height)
{
    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// EXIF/XMP bodies live at metadata/exif.bin and metadata/xmp.xml; the manifest only flags their presence. IPTC
// (metadata/iptc.bin) has no flag: the reader loads the entry whenever it is present.
/// <summary>Which metadata the file holds.</summary>
/// <param name="HasExif">Whether there is EXIF.</param>
/// <param name="HasXmp">Whether there is XMP.</param>
public sealed record DfpMetadataRef(bool HasExif, bool HasXmp);

// Records one registered surface's own pixel dimensions + tile format so the resolver rebuilds it at its true
// extent rather than assuming canvas size. Format is a channels+depth token (Bgra8 | Bgra16 | Alpha8 | ...).
/// <summary>The size and the pixel format of a surface.</summary>
/// <param name="SurfaceId">Its id.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
/// <param name="Format">Its pixel format, such as <c>Bgra8</c>.</param>
public sealed record DfpSurfaceDto(int SurfaceId, int Width, int Height, string Format)
{
    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>Where the pixels of each tile are.</summary>
public sealed record DfpTileMap
{
    private readonly ImmutableArray<DfpTileEntry> _entries = [];

    /// <summary>Makes the map.</summary>
    /// <param name="entries">The tiles.</param>
    public DfpTileMap(ImmutableArray<DfpTileEntry> entries) => Entries = entries;

    /// <summary>The tiles.</summary>
    public ImmutableArray<DfpTileEntry> Entries
    {
        get => _entries;
        init => _entries = value.IsDefault ? [] : value;
    }
}

// (surfaceId, tileX, tileY) -> (chunk, offset, length, crc32, encoding[, uniformValue]); the tuple is shared
// with doc 11's recovery store. Encoding is one of Raw | Deflate | Uniform (Uniform inlines UniformValue).
/// <summary>Where the pixels of one tile are.</summary>
/// <param name="SurfaceId">The surface of the tile.</param>
/// <param name="TileX">The column of the tile.</param>
/// <param name="TileY">The row of the tile.</param>
/// <param name="Encoding">How the pixels are stored: <c>Raw</c>, <c>Deflate</c> or <c>Uniform</c>.</param>
/// <param name="Chunk">The chunk of the file that holds them.</param>
/// <param name="Offset">Their place in the chunk.</param>
/// <param name="Length">The stored bytes.</param>
/// <param name="Crc32">The checksum.</param>
/// <param name="UniformValue">The one pixel of a uniform tile.</param>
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
    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// The develop section (D30, FR-DEV-03): doc 15's DevelopState carried opaquely (Parameters) plus its source
// reference, base-layer id, and develop schema version. Typed develop (de)serialization is doc 15's.
/// <summary>How the base layer was developed.</summary>
/// <param name="Parameters">The settings, as they were written.</param>
/// <param name="Source">What was developed.</param>
/// <param name="BaseLayerId">The layer that holds the result.</param>
/// <param name="SchemaVersion">The version of the settings.</param>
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
    /// <summary>
    /// The hash of the result's pixels, by which a reader knows whether they were changed since; null when unknown.
    /// </summary>
    public string? CommittedSha256 { get; init; }

    // D113: absent at identity, so an untouched document writes the section v0.35 wrote.
    /// <summary>How the photograph was turned and straightened; null when it was not.</summary>
    public DfpDevelopGeometryDto? Geometry { get; init; }

    // Always written. An older build carries it through a save untouched, which is what lets this
    // build notice a base layer that build reshaped.
    /// <summary>The place and the size of the result.</summary>
    public DfpBaseShapeDto? BaseShape { get; init; }

    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// Orientation is the EXIF Orientation value, 1 to 8 (doc 10 §Develop geometry).
/// <summary>How a photograph was turned and straightened.</summary>
/// <param name="Orientation">The orientation as in EXIF, 1 to 8.</param>
/// <param name="Angle">The angle of the straightening, in degrees.</param>
/// <param name="OriginX">How far the turned photograph is moved to the right, in pixels.</param>
/// <param name="OriginY">How far the turned photograph is moved down, in pixels.</param>
public sealed record DfpDevelopGeometryDto(int Orientation, double Angle, double OriginX, double OriginY);

// Format is the surface table's token (Bgra8 | Bgra16).
/// <summary>The place and the size of a developed layer.</summary>
/// <param name="X">Its left edge.</param>
/// <param name="Y">Its top edge.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
/// <param name="Format">Its pixel format.</param>
public sealed record DfpBaseShapeDto(int X, int Y, int Width, int Height, string? Format);

// Kind is raw | embedded. A raw source stores path + SHA-256 only (never RAW bytes); an embedded source
// persists its pristine pixels as an ordinary surface (EmbeddedSurfaceId) in the tile map.
/// <summary>What was developed.</summary>
/// <param name="Kind"><c>raw</c> for a camera raw file beside the document, <c>embedded</c> for pixels inside it.</param>
/// <param name="Path">The path of the raw file.</param>
/// <param name="Sha256">The hash of the raw file.</param>
/// <param name="EmbeddedSurfaceId">The surface with the embedded pixels.</param>
public sealed record DfpDevelopSourceDto(string? Kind, string? Path, string? Sha256, int? EmbeddedSurfaceId)
{
    // JsonElement, not DfpRawCameraDto, for the same reason DfpDevelopDto.Parameters is one line
    // apart from it: this section's contract is that an unreadable recipe degrades to a warning and
    // never fails the open (spec §3.2 -- "not as a failed open"). A typed member cannot keep that
    // promise, because a type mismatch anywhere in the block -- "camMul": "not an array" -- faults the
    // MANIFEST parse, long before ReadDevelop's try can turn it into a warning, and takes the baked
    // picture and every layer down with it to save a colour block ReadDevelop would have discarded.
    // Parsed and validated inside ReadDevelop instead, where a failure already has a defined outcome.
    /// <summary>The colours of the camera, a <see cref="DfpRawCameraDto"/>, as they were written.</summary>
    public JsonElement? Camera { get; init; }

    /// <summary>What a newer version wrote, kept as it is.</summary>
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
/// <summary>The colours of a camera, as its raw decoder gave them.</summary>
/// <param name="CamMul">The white balance of the shot.</param>
/// <param name="PreMul">The white balance of daylight.</param>
/// <param name="RgbCam">The matrix from the camera's colours to sRGB.</param>
/// <param name="Make">The maker.</param>
/// <param name="Model">The model.</param>
public sealed record DfpRawCameraDto(float[] CamMul, float[] PreMul, float[] RgbCam, string Make, string Model)
{
    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}
