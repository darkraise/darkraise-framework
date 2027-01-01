using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Scene;

/// <summary>A chain of effects on the picture of a group.</summary>
/// <param name="Region">The part of the picture it works on and shows, in the group's coordinates.</param>
/// <param name="Steps">The effects in the order they are made; the last one's picture is the result.</param>
internal sealed record SvgFilter(RectD Region, IReadOnlyList<SvgFilterStep> Steps)
{
    /// <summary>The input that is the group itself.</summary>
    internal const int Source = -1;

    /// <summary>The input that is the group's alpha in black.</summary>
    internal const int SourceAlpha = -2;

    /// <summary>The parts of the document that <c>feImage</c> draws.</summary>
    internal IReadOnlyList<SvgFilterPicture> Pictures { get; } = [.. Steps.OfType<SvgFilterPicture>()];
}

/// <summary>One effect.</summary>
/// <param name="Inputs">The steps whose pictures it works on, or one of the constants of <see cref="SvgFilter"/>.</param>
internal abstract record SvgFilterStep(params int[] Inputs)
{
    /// <summary>The part of the picture it makes, in the group's coordinates.</summary>
    internal RectD Region { get; init; }

    /// <summary>What <c>feTile</c> repeats of it.</summary>
    internal RectD Tile { get; init; }

    /// <summary>Whether it works on linear light instead of sRGB values.</summary>
    internal bool IsLinear { get; init; }
}

internal sealed record SvgFilterBlend(int Upper, int Lower, PaintBlend Mode) : SvgFilterStep(Upper, Lower);

/// <summary>Four rows of five numbers for colours that are not multiplied by their alpha.</summary>
internal sealed record SvgFilterMatrix(int Input, float[] Values) : SvgFilterStep(Input);

/// <summary>A table of 256 values for red, green, blue and alpha; null leaves a channel as it is.</summary>
internal sealed record SvgFilterTransfer(int Input, byte[]?[] Tables) : SvgFilterStep(Input);

internal sealed record SvgFilterComposite(int Upper, int Lower, PorterDuff Operation) : SvgFilterStep(Upper, Lower);

internal sealed record SvgFilterArithmetic(int First, int Second, Vector4 Factors) : SvgFilterStep(First, Second);

internal enum SvgFilterEdge
{
    None,
    Duplicate,
    Wrap,
}

internal sealed record SvgFilterConvolve(
    int Input,
    float[] Kernel,
    int Columns,
    int Rows,
    int TargetX,
    int TargetY,
    float Divisor,
    float Bias,
    SvgFilterEdge Edge,
    bool KeepsAlpha
) : SvgFilterStep(Input);

// The channels are 0 to 3 for red, green, blue and alpha.
internal sealed record SvgFilterDisplacement(int Input, int Map, double Scale, int ChannelX, int ChannelY)
    : SvgFilterStep(Input, Map);

internal sealed record SvgFilterShadow(int Input, double X, double Y, double DeviationX, double DeviationY, ColorRgba Color)
    : SvgFilterStep(Input);

internal sealed record SvgFilterFlood(ColorRgba Color) : SvgFilterStep();

internal sealed record SvgFilterBlur(int Input, double DeviationX, double DeviationY) : SvgFilterStep(Input);

internal sealed record SvgFilterPicture(SvgGroup Root) : SvgFilterStep()
{
    /// <summary>Whether the paints in it are measured.</summary>
    internal bool IsPainted { get; set; }
}

internal sealed record SvgFilterMerge(params int[] Layers) : SvgFilterStep(Layers);

internal sealed record SvgFilterMorphology(int Input, bool IsDilation, double RadiusX, double RadiusY) : SvgFilterStep(Input);

internal sealed record SvgFilterOffset(int Input, double X, double Y) : SvgFilterStep(Input);

internal sealed record SvgFilterTile(int Input) : SvgFilterStep(Input);

internal sealed record SvgFilterNoise(
    double FrequencyX,
    double FrequencyY,
    int Octaves,
    int Seed,
    bool IsStitched,
    bool IsFractal
) : SvgFilterStep();

// The exponent says how sharp the highlights are, and is null for light that is scattered evenly.
internal sealed record SvgFilterLighting(
    int Input,
    SvgLight Light,
    double SurfaceScale,
    double Constant,
    double? Exponent,
    ColorRgba Color
) : SvgFilterStep(Input);

internal abstract record SvgLight;

/// <summary>Light that comes from one direction everywhere; the vector points to it.</summary>
internal sealed record SvgDistantLight(Vector3 Direction) : SvgLight;

internal record SvgPointLight(double X, double Y, double Z) : SvgLight;

// The angle, in degrees, is the one between the light's axis and the edge of what it lights; null for no edge.
internal sealed record SvgSpotLight(
    double X,
    double Y,
    double Z,
    double AtX,
    double AtY,
    double AtZ,
    double Exponent,
    double? ConeAngle
) : SvgPointLight(X, Y, Z);
