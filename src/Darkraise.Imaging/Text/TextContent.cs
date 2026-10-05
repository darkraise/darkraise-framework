using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;

namespace Darkraise.Imaging.Text;

public enum TextKind : byte
{
    Point,
    Paragraph,
}

public enum TextAlignment : byte
{
    Left,
    Center,
    Right,
    Justify,
}

public enum FontStyle : byte
{
    Normal,
    Italic,
    Oblique,
}

public readonly record struct FontWeight(ushort Value);

public sealed record TextStyle
{
    public required string FontFamily { get; init; }
    public FontWeight Weight { get; init; }
    public FontStyle Style { get; init; }
    public double SizePt { get; init; }
    public ColorRgba Color { get; init; }
    public TextAlignment Alignment { get; init; }
    public double? LineHeightFactor { get; init; }
    public double TrackingPerMille { get; init; }
}

public sealed record RunStyleOverrides(
    string? FontFamily,
    FontWeight? Weight,
    FontStyle? Style,
    double? SizePt,
    ColorRgba? Color,
    double? TrackingPerMille,
    double? BaselineShiftPt
);

public readonly record struct StyleRun(
    int StartUtf16,
    int LengthUtf16,
    RunStyleOverrides Overrides
);

public sealed record TextContent : ITransformableContent
{
    public required TextKind Kind { get; init; }
    public required string Text { get; init; }
    public required TextStyle Style { get; init; }
    public ImmutableArray<StyleRun> Runs { get; init; } = ImmutableArray<StyleRun>.Empty;
    public PointD Anchor { get; init; }
    public SizeD BoxSize { get; init; }
    public Matrix3x2D Transform { get; init; } = Matrix3x2D.Identity;

    // A text layer carries ink once it has non-empty text. Defined here rather than in LayerCompositor,
    // which is where it used to live privately, so the compositor's "is this worth rasterizing" and the
    // type tool's "is this worth committing" are one rule and cannot drift into two.
    public bool HasInk => !string.IsNullOrEmpty(Text);

    // Free-Transform adapter (FR-DOC-11): an affine composes into the editable Transform and stays
    // parametric; a projective/mesh map returns false so the app offers a rasterize.
    public bool TryApplyTransform(
        in TransformModel model,
        [NotNullWhen(true)] out ITransformableContent? transformed
    ) => TextTransformable.TryCompose(this, model, out transformed);

    // A neutral placeholder for layers that carry no authored text yet (dormant TextLayer, round-trip
    // scaffolding). Never laid out by the dormant compositor arm, so the style values are inert defaults.
    public static readonly TextContent Empty = new()
    {
        Kind = TextKind.Point,
        Text = string.Empty,
        Style = new TextStyle
        {
            FontFamily = "Segoe UI",
            Weight = new FontWeight(400),
            SizePt = 12,
        },
    };
}
