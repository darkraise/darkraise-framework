using System.Text.Json.Serialization;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Formats.Dfp;

// AOT-safe, reflection-free serialization for the .dfp manifest (NFR-12): zero AOT/source-gen warnings is a
// build gate. Every serializable root is registered so no reflection path exists — the manifest DTO graph,
// plus each Stage-3/4 payload record the mapping layer (Task 8) (de)serializes through an opaque JsonElement:
// doc 07 TextContent/ShapeContent (+ their polymorphic ShapeGeometry/PaintSpec bases), doc 05 GradientSpec/
// GradientPlacement, doc 06 AdjustmentParameters records, and the doc 02/07 layer-effect records.
//
// FILE-FORMAT options (stable across versions): camelCase names; enums as strings (resilient to enum
// reordering, unlike numeric ordinals); nulls omitted; affines via Matrix3x2DJsonConverter (6-element array).
[JsonSourceGenerationOptions(
    MaxDepth = DfpJson.MaxDepth,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    Converters = new[] { typeof(Matrix3x2DJsonConverter) }
)]
// Manifest DTO graph.
[JsonSerializable(typeof(DfpManifest))]
[JsonSerializable(typeof(DfpNodeDto))]
[JsonSerializable(typeof(DfpRasterDto))]
[JsonSerializable(typeof(DfpGroupDto))]
[JsonSerializable(typeof(DfpAdjustmentDto))]
[JsonSerializable(typeof(DfpLiveFilterDto))]
[JsonSerializable(typeof(DfpFillDto))]
[JsonSerializable(typeof(DfpTextDto))]
[JsonSerializable(typeof(DfpShapeDto))]
[JsonSerializable(typeof(DfpPlacedDto))]
[JsonSerializable(typeof(DfpLinkedDto))]
[JsonSerializable(typeof(DfpSurfaceDto))]
[JsonSerializable(typeof(DfpTileMap))]
[JsonSerializable(typeof(DfpDevelopDto))]
[JsonSerializable(typeof(DfpRawCameraDto))]
// doc 07 text/shape content (ShapeGeometry/PaintSpec are polymorphic bases).
[JsonSerializable(typeof(TextContent))]
[JsonSerializable(typeof(ShapeContent))]
[JsonSerializable(typeof(ShapeGeometry))]
[JsonSerializable(typeof(PaintSpec))]
// doc 05 gradient (the single GradientSpec + GradientPlacement pair shared by presets and .dfp).
[JsonSerializable(typeof(GradientSpec))]
[JsonSerializable(typeof(GradientPlacement))]
// doc 06 adjustment parameter records (tier 1; unknown-kind params stay opaque JsonElement).
[JsonSerializable(typeof(CurvesParameters))]
[JsonSerializable(typeof(LevelsParameters))]
[JsonSerializable(typeof(HueSaturationParameters))]
[JsonSerializable(typeof(BrightnessContrastParameters))]
[JsonSerializable(typeof(ExposureParameters))]
[JsonSerializable(typeof(VibranceParameters))]
[JsonSerializable(typeof(ColorBalanceParameters))]
[JsonSerializable(typeof(BlackAndWhiteParameters))]
[JsonSerializable(typeof(InvertParameters))]
// doc 02/07 layer-effect records.
[JsonSerializable(typeof(DropShadowEffect))]
[JsonSerializable(typeof(OuterGlowEffect))]
[JsonSerializable(typeof(StrokeEffect))]
internal sealed partial class DfpJsonContext : JsonSerializerContext { }
