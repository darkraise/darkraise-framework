using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>One colour everywhere.</summary>
public sealed class SolidPaint : Paint
{
    /// <summary>Creates the paint.</summary>
    /// <param name="color">The colour.</param>
    public SolidPaint(ColorRgba color)
        : this(FromBytes(color)) { }

    /// <summary>Creates the paint.</summary>
    /// <param name="color">Red, green, blue and alpha, 0 to 1, the colours not multiplied by the alpha.</param>
    /// <exception cref="ArgumentOutOfRangeException">A part is negative or not a number, or the alpha is more than 1.</exception>
    public SolidPaint(Vector4 color)
    {
        Color = Checked(color, nameof(color));
        Premultiplied = Premultiply(color);
    }

    /// <summary>Red, green, blue and alpha, the colours not multiplied by the alpha.</summary>
    public Vector4 Color { get; }

    internal Vector4 Premultiplied { get; }

    /// <inheritdoc/>
    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels) => pixels.Fill(Premultiplied);
}
