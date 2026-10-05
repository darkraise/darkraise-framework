// Fill-layer content (FR-DOC-18). SolidFill/GradientFill are dormant in Stage 3: opaque `.dfp` round-trip
// (Stage 5 STJ), typed compositing in Stage 9.
//
// The GradientSpec / GradientPlacement BELOW ARE NOT THE ONES GradientRenderer CONSUMES. This header
// claimed they were until v0.16 corrected it. The renderer, its sampler and the gradient tool all take
// Ops.Paint.GradientSpec / Ops.Paint.GradientPlacement, which carry an independent alpha-stop track plus
// Shape/Units/Reverse/Scale/Dither; the pair here carries colour stops and two endpoints and nothing
// else, which is why ProfileCommands needs a converter of its own for it. Both pairs are named
// GradientSpec and GradientPlacement, so importing the wrong one COMPILES and then silently drops the
// alpha track and the dither flag. GradientKind below also names Angle, Reflected and Diamond, none of
// which any renderer implements.
using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents;

public enum GradientKind : byte
{
    Linear,
    Radial,
    Angle,
    Reflected,
    Diamond,
}

public readonly record struct GradientStop(float Position, ColorRgba Color); // Position 0..1

public sealed record GradientSpec(ImmutableArray<GradientStop> Stops, GradientKind Kind)
{
    public static readonly GradientSpec Empty = new(
        ImmutableArray<GradientStop>.Empty,
        GradientKind.Linear
    );
}

public sealed record GradientPlacement(PointD Start, PointD End) // document-space endpoints
{
    public static readonly GradientPlacement Default = new(default, default);
}

public abstract record FillContent
{
    public sealed record SolidFill(ColorRgba Color) : FillContent;

    public sealed record GradientFill(GradientSpec Spec, GradientPlacement Placement) : FillContent;
}
