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
/// <summary>A layer of a <c>.dfp</c> file.</summary>
[JsonConverter(typeof(DfpNodeDtoConverter))]
public abstract record DfpNodeDto
{
    /// <summary>Its id.</summary>
    public uint Id { get; init; }

    /// <summary>Its name.</summary>
    public string Name { get; init; } = "";

    /// <summary>Whether it is shown.</summary>
    public bool Visible { get; init; } = true;

    /// <summary>The opacity, 0 to 1.</summary>
    public float Opacity { get; init; } = 1f;

    // Dormant until FR-DOC-19 surfaces it, but persisted from v1 so a future reader keeps it.
    /// <summary>The opacity without the effects, 0 to 1.</summary>
    public float FillOpacity { get; init; } = 1f;

    /// <summary>The name of the blend mode.</summary>
    public string BlendMode { get; init; } = "Normal";

    /// <summary>What is locked, as flags.</summary>
    public byte Locks { get; init; }

    /// <summary>Whether it is clipped to the layer below.</summary>
    public bool ClipsToBelow { get; init; }

    /// <summary>The mask, if there is one.</summary>
    public DfpMaskDto? Mask { get; init; }

    private readonly ImmutableArray<DfpEffectDto> _effects = [];

    // Normalize default→empty: source-gen's parameterized creator passes default(ImmutableArray) for a property
    // absent from JSON (bypassing the field initializer), and a default ImmutableArray throws when re-serialized.
    // Absent-effects is the common forward-compat case, so it must land as an empty (enumerable) array.
    /// <summary>The effects.</summary>
    public ImmutableArray<DfpEffectDto> Effects
    {
        get => _effects;
        init => _effects = value.IsDefault ? [] : value;
    }

    // Plain setter (not init): STJ requires extension data to be set after construction, never bound to a
    // constructor parameter — which source-gen would otherwise do for the record's required/init members.
    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>A layer of pixels.</summary>
public sealed record DfpRasterDto : DfpNodeDto
{
    /// <summary>The surface with the pixels.</summary>
    public int SurfaceId { get; init; }

    /// <summary>The left edge on the canvas.</summary>
    public int OffsetX { get; init; }

    /// <summary>The top edge on the canvas.</summary>
    public int OffsetY { get; init; }
}

/// <summary>A group of layers.</summary>
public sealed record DfpGroupDto : DfpNodeDto
{
    private readonly ImmutableArray<DfpNodeDto> _children = [];

    /// <summary>The layers in it.</summary>
    public ImmutableArray<DfpNodeDto> Children
    {
        get => _children;
        init => _children = value.IsDefault ? [] : value;
    }
}

// The opaque payloads (Parameters/Content) are nullable JsonElement: a default JsonElement is Undefined and
// cannot be written, so an unpopulated node must serialize as an absent field, not crash. The mapping layer
// (Task 8) always populates these for real layers; absence means "no payload yet".
/// <summary>An adjustment layer.</summary>
public sealed record DfpAdjustmentDto : DfpNodeDto
{
    /// <summary>The name of the adjustment.</summary>
    public string AdjustmentKind { get; init; } = "";

    /// <summary>Its settings, as they were written.</summary>
    public JsonElement? Parameters { get; init; } // doc 06 AdjustmentParameters record, carried opaque
}

/// <summary>A filter layer.</summary>
public sealed record DfpLiveFilterDto : DfpNodeDto
{
    /// <summary>The name of the filter.</summary>
    public string FilterKind { get; init; } = "";

    /// <summary>Its settings, as they were written.</summary>
    public JsonElement? Parameters { get; init; }
}

// FillContent (Stage 3 T1) round-trips opaque in M1 (doc-10 canon #2); typed use lands in Stage 9.
/// <summary>A fill layer.</summary>
public sealed record DfpFillDto : DfpNodeDto
{
    /// <summary>The fill, as it was written.</summary>
    public JsonElement? Content { get; init; }
}

/// <summary>A text layer.</summary>
public sealed record DfpTextDto : DfpNodeDto
{
    /// <summary>The text, as it was written.</summary>
    public JsonElement? Content { get; init; } // doc 07 TextContent
}

/// <summary>A shape layer.</summary>
public sealed record DfpShapeDto : DfpNodeDto
{
    /// <summary>The shape, as it was written.</summary>
    public JsonElement? Content { get; init; } // doc 07 ShapeContent
}

/// <summary>A placed picture, which keeps its own pixels.</summary>
public record DfpPlacedDto : DfpNodeDto
{
    /// <summary>The surface with the picture's own pixels.</summary>
    public int SourceSurfaceId { get; init; }

    // Matrix3x2D (not double[]) so this affine shares Matrix3x2DJsonConverter's element-order guarantee with
    // every other transform in the format instead of relying on convention.
    /// <summary>Where and how the picture lies on the canvas.</summary>
    public Matrix3x2D Transform { get; init; } = Matrix3x2D.Identity;
}

/// <summary>A placed picture that stays linked to its file.</summary>
public sealed record DfpLinkedDto : DfpPlacedDto
{
    /// <summary>The path of the file.</summary>
    public string SourcePath { get; init; } = "";
}

// Forward-compat placeholder: an unrecognized node kind is imported carrying its verbatim JSON (Raw) so it
// re-serializes byte-for-identity. Id is extracted from the raw object for the layer-tree placeholder; the
// remaining fields are unknown by definition and preserved wholesale rather than mapped. Handled entirely by
// DfpNodeDtoConverter (never source-gen), so it needs no [JsonExtensionData] of its own.
/// <summary>A layer of a kind this version does not know.</summary>
public sealed record DfpUnknownDto : DfpNodeDto
{
    /// <summary>The layer, as it was written.</summary>
    public JsonElement Raw { get; init; }
}

/// <summary>The mask of a layer.</summary>
/// <param name="SurfaceId">The surface with its pixels.</param>
/// <param name="DefaultValue">The value outside them.</param>
/// <param name="OffsetX">The left edge on the canvas.</param>
/// <param name="OffsetY">The top edge on the canvas.</param>
/// <param name="Enabled">Whether it is switched on.</param>
/// <param name="Linked">Whether it moves with the layer.</param>
public sealed record DfpMaskDto(int SurfaceId, byte DefaultValue, int OffsetX, int OffsetY, bool Enabled, bool Linked)
{
    // A body property (not a primary-constructor parameter) so STJ can bind extension data post-construction
    // on this otherwise-positional record.
    /// <summary>What a newer version wrote, kept as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

// One layer effect (doc 02/07 LayerEffect). Kind is the stable effect name (DropShadow/OuterGlow/Stroke);
// Parameters carries the concrete effect record opaquely (Task 8 maps kind <-> concrete type).
/// <summary>An effect of a layer.</summary>
/// <param name="Kind">The name of the effect.</param>
/// <param name="Parameters">Its settings, as they were written.</param>
public sealed record DfpEffectDto(string Kind, JsonElement Parameters);
