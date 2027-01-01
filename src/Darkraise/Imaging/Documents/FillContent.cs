// Fill-layer content (FR-DOC-18). SolidFill/GradientFill are dormant in Stage 3: opaque `.dfp` round-trip
// (Stage 5 STJ), typed compositing in Stage 9.
//
// FillGradientSpec and FillGradientPlacement are not what GradientRenderer draws. The renderer, its sampler and the
// gradient tool take Ops.Paint.GradientSpec and Ops.Paint.GradientPlacement, which have an independent alpha-stop track
// plus Shape/Units/Reverse/Scale/Dither; the pair here carries colour stops and two endpoints and nothing else, which is
// why ProfileCommands needs a converter of its own for it. GradientKind below also names Angle, Reflected and Diamond,
// none of which any renderer implements.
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

public sealed record FillGradientSpec(ImmutableArray<GradientStop> Stops, GradientKind Kind)
{
    public static readonly FillGradientSpec Empty = new(ImmutableArray<GradientStop>.Empty, GradientKind.Linear);
}

public sealed record FillGradientPlacement(PointD Start, PointD End) // document-space endpoints
{
    public static readonly FillGradientPlacement Default = new(default, default);
}

public abstract record FillContent
{
    public sealed record SolidFill(ColorRgba Color) : FillContent;

    public sealed record GradientFill(FillGradientSpec Spec, FillGradientPlacement Placement) : FillContent;
}
