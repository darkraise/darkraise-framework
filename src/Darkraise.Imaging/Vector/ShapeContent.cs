using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;

namespace Darkraise.Imaging.Vector;

// Vector shape model (doc 07 §Shape model, FR-TXT-06/07, D12). Parametric geometry + paint that
// ShapeParametricContent rasterizes into doc 01's compositor. Fill and stroke are optional; a bare
// LineGeometry is stroke-only (no fill). Freeform paths and polygons are deferred beyond v1.
//
// The polymorphic discriminators ("rectangle"/"ellipse"/"line") are the persisted .dfp FILE FORMAT
// (Stage 5 T7): they are written into manifest JSON, so they must stay stable across versions.
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(RectangleGeometry), "rectangle")]
[JsonDerivedType(typeof(EllipseGeometry), "ellipse")]
[JsonDerivedType(typeof(LineGeometry), "line")]
public abstract record ShapeGeometry;

// Axis-aligned rectangle with optional uniform corner radius (0 = square corners). The radius is clamped
// to half the shorter side at flatten time.
public sealed record RectangleGeometry(RectD Rect, double CornerRadius) : ShapeGeometry;

public sealed record EllipseGeometry(RectD Rect) : ShapeGeometry;

// An open segment with an arrowhead per end. Stroke-only: LineGeometry carries no fill region.
public sealed record LineGeometry(
    PointD Start,
    PointD End,
    ArrowheadSpec StartCap,
    ArrowheadSpec EndCap
) : ShapeGeometry;

public enum ArrowheadKind : byte
{
    None,
    Triangle,
    Open,
}

// LengthFactor/WidthFactor are multiples of the stroke width: the arrowhead is `LengthFactor * width`
// long and `WidthFactor * width` wide at its base.
public readonly record struct ArrowheadSpec(
    ArrowheadKind Kind,
    double LengthFactor,
    double WidthFactor
)
{
    public static ArrowheadSpec None => new(ArrowheadKind.None, 0, 0);
}

// Discriminators ("solid"/"gradient") are the persisted .dfp FILE FORMAT (Stage 5 T7); keep them stable.
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(SolidPaint), "solid")]
[JsonDerivedType(typeof(GradientPaint), "gradient")]
public abstract record PaintSpec;

public sealed record SolidPaint(ColorRgba Color) : PaintSpec;

public sealed record GradientPaint(GradientSpec Spec, GradientPlacement Placement) : PaintSpec;

public enum StrokeAlignment : byte
{
    Inside,
    Center,
    Outside,
}

// A stroke: paint, width in document pixels, alignment of the band relative to the path, and an optional
// dash pattern (on/off arc lengths, cycled) with a starting DashOffset in the arc-length domain.
public sealed record ShapeStroke(
    PaintSpec Paint,
    double Width,
    StrokeAlignment Alignment,
    ImmutableArray<double> DashPattern,
    double DashOffset
);

// A complete shape: geometry, optional fill and stroke, and a document-space Transform. Fill is painted
// first, stroke composited over it.
public sealed record ShapeContent(
    ShapeGeometry Geometry,
    PaintSpec? Fill,
    ShapeStroke? Stroke,
    Matrix3x2D Transform
) : ITransformableContent
{
    // Free-Transform adapter: an affine bakes into the geometry (axis-aligned scale+translate folds into the
    // parameters; residual rotation/shear composes into Transform); a projective/mesh map returns false so
    // the app offers a rasterize.
    public bool TryApplyTransform(
        in TransformModel model,
        [NotNullWhen(true)] out ITransformableContent? transformed
    ) => ShapeTransformable.TryBake(this, model, out transformed);
}
