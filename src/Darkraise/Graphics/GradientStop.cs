using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>A gradient's colour at one place.</summary>
/// <param name="Offset">The place: 0 is the gradient's start and 1 its end.</param>
/// <param name="Color">Red, green, blue and alpha, 0 to 1, the colours not multiplied by the alpha.</param>
public readonly record struct GradientStop(double Offset, Vector4 Color)
{
    /// <summary>Creates a stop.</summary>
    /// <param name="offset">The place: 0 is the gradient's start and 1 its end.</param>
    /// <param name="color">The colour.</param>
    public GradientStop(double offset, ColorRgba color)
        : this(offset, Paint.FromBytes(color)) { }
}
