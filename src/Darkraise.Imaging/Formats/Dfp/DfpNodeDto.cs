using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Dfp;

// Polymorphic layer-node DTO (doc 10 §Data structures) mirroring doc 02's LayerNode taxonomy. The "kind"
// discriminator is the persisted FILE FORMAT; the stable strings are raster/group/adjustment/liveFilter/
// fill/text/shape/placed/linked. A custom converter (DfpNodeDtoConverter) owns dispatch: STJ's built-in
// [JsonPolymorphic] cannot route an *unknown* discriminator to a designated type, but doc 10 requires an
// unrecognized kind to import as a hidden placeholder carrying the raw JSON (DfpUnknownDto) for round-trip.
// [JsonConverter] is not inherited by the derived records, so each concrete DTO still serializes via its own
// source-gen metadata; the converter only injects/reads the discriminator around them.
[JsonConverter(typeof(DfpNodeDtoConverter))]
public abstract record DfpNodeDto
{
    public uint Id { get; init; }
    public string Name { get; init; } = "";
    public bool Visible { get; init; } = true;
    public float Opacity { get; init; } = 1f;

    // Dormant until FR-DOC-19 surfaces it, but persisted from v1 so a future reader keeps it.
    public float FillOpacity { get; init; } = 1f;
    public string BlendMode { get; init; } = "Normal";
    public byte Locks { get; init; }
    public bool ClipsToBelow { get; init; }
    public DfpMaskDto? Mask { get; init; }

    private readonly ImmutableArray<DfpEffectDto> _effects = [];

    // Normalize default→empty: source-gen's parameterized creator passes default(ImmutableArray) for a property
    // absent from JSON (bypassing the field initializer), and a default ImmutableArray throws when re-serialized.
    // Absent-effects is the common forward-compat case, so it must land as an empty (enumerable) array.
    public ImmutableArray<DfpEffectDto> Effects
    {
        get => _effects;
        init => _effects = value.IsDefault ? [] : value;
    }

    // Plain setter (not init): STJ requires extension data to be set after construction, never bound to a
    // constructor parameter — which source-gen would otherwise do for the record's required/init members.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

public sealed record DfpRasterDto : DfpNodeDto
{
    public int SurfaceId { get; init; }
    public int OffsetX { get; init; }
    public int OffsetY { get; init; }
}

public sealed record DfpGroupDto : DfpNodeDto
{
    private readonly ImmutableArray<DfpNodeDto> _children = [];

    public ImmutableArray<DfpNodeDto> Children
    {
        get => _children;
        init => _children = value.IsDefault ? [] : value;
    }
}

// The opaque payloads (Parameters/Content) are nullable JsonElement: a default JsonElement is Undefined and
// cannot be written, so an unpopulated node must serialize as an absent field, not crash. The mapping layer
// (Task 8) always populates these for real layers; absence means "no payload yet".
public sealed record DfpAdjustmentDto : DfpNodeDto
{
    public string AdjustmentKind { get; init; } = "";
    public JsonElement? Parameters { get; init; } // doc 06 AdjustmentParameters record, carried opaque
}

public sealed record DfpLiveFilterDto : DfpNodeDto
{
    public string FilterKind { get; init; } = "";
    public JsonElement? Parameters { get; init; }
}

// FillContent (Stage 3 T1) round-trips opaque in M1 (doc-10 canon #2); typed use lands in Stage 9.
public sealed record DfpFillDto : DfpNodeDto
{
    public JsonElement? Content { get; init; }
}

public sealed record DfpTextDto : DfpNodeDto
{
    public JsonElement? Content { get; init; } // doc 07 TextContent
}

public sealed record DfpShapeDto : DfpNodeDto
{
    public JsonElement? Content { get; init; } // doc 07 ShapeContent
}

public record DfpPlacedDto : DfpNodeDto
{
    public int SourceSurfaceId { get; init; }

    // Matrix3x2D (not double[]) so this affine shares Matrix3x2DJsonConverter's element-order guarantee with
    // every other transform in the format instead of relying on convention.
    public Matrix3x2D Transform { get; init; } = Matrix3x2D.Identity;
}

public sealed record DfpLinkedDto : DfpPlacedDto
{
    public string SourcePath { get; init; } = "";
}

// Forward-compat placeholder: an unrecognized node kind is imported carrying its verbatim JSON (Raw) so it
// re-serializes byte-for-identity. Id is extracted from the raw object for the layer-tree placeholder; the
// remaining fields are unknown by definition and preserved wholesale rather than mapped. Handled entirely by
// DfpNodeDtoConverter (never source-gen), so it needs no [JsonExtensionData] of its own.
public sealed record DfpUnknownDto : DfpNodeDto
{
    public JsonElement Raw { get; init; }
}

public sealed record DfpMaskDto(
    int SurfaceId,
    byte DefaultValue,
    int OffsetX,
    int OffsetY,
    bool Enabled,
    bool Linked
)
{
    // A body property (not a primary-constructor parameter) so STJ can bind extension data post-construction
    // on this otherwise-positional record.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// One layer effect (doc 02/07 LayerEffect). Kind is the stable effect name (DropShadow/OuterGlow/Stroke);
// Parameters carries the concrete effect record opaquely (Task 8 maps kind <-> concrete type).
public sealed record DfpEffectDto(string Kind, JsonElement Parameters);
