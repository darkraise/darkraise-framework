using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Scene;

/// <summary>Where the colours of a shape come from.</summary>
internal abstract record SvgPaint
{
    /// <summary>Whether it is measured in the box of the shape it paints, which is not known yet.</summary>
    internal virtual bool NeedsBox => false;
}

internal sealed record SvgSolid(ColorRgba Color) : SvgPaint;

/// <summary>A linear gradient from a point to another, or a radial one from a focus to a circle.</summary>
internal sealed record SvgGradient(
    PointD Start,
    PointD End,
    double? Radius,
    bool IsBoxRelative,
    Matrix3x2D Transform,
    GradientSpread Spread,
    ImmutableArray<GradientStop> Stops
) : SvgPaint
{
    internal override bool NeedsBox => IsBoxRelative;
}

/// <summary>A picture that is repeated.</summary>
/// <param name="Root">What one tile shows.</param>
/// <param name="Area">One tile.</param>
/// <param name="IsBoxRelative">Whether the tile is measured in the shape's box.</param>
/// <param name="IsContentBoxRelative">Whether what it shows is measured in the shape's box.</param>
/// <param name="Transform">From the tile's coordinates to the shape's.</param>
/// <param name="ViewBox">What is fitted into the tile, while that has not been done.</param>
internal sealed record SvgPattern(
    SvgGroup Root,
    RectD Area,
    bool IsBoxRelative,
    bool IsContentBoxRelative,
    Matrix3x2D Transform,
    Syntax.SvgViewBox? ViewBox
) : SvgPaint
{
    internal override bool NeedsBox => IsBoxRelative || IsContentBoxRelative;
}

/// <summary>Whose box and coordinates a paint taken from a context is measured in.</summary>
/// <param name="IsShape">Whether it is a shape's with markers; otherwise it is a <c>use</c>'s, known once its children are.</param>
/// <param name="RootTransform">From the shape's coordinates to the scene's root.</param>
/// <param name="Bounds">The shape's box, or null for one without an area.</param>
internal sealed record SvgPaintContext(bool IsShape, Matrix3x2D RootTransform = default, RectD? Bounds = null);

internal sealed record SvgFill(SvgPaint Paint, double Opacity, FillRule Rule, SvgPaintContext? Context = null)
{
    internal static readonly SvgFill Black = new(new SvgSolid(Syntax.SvgColors.Black), 1, FillRule.NonZero);
}

internal sealed record SvgStroke(SvgPaint Paint, double Opacity, Stroke Pen, SvgPaintContext? Context = null);
