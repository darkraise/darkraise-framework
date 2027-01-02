using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>
/// The colour of every point a shape covers. A paint never changes once it is made, and one paint may serve several canvases
/// at the same time; a class derived from this one keeps both rules.
/// </summary>
public abstract class Paint
{
    /// <summary>Gives the colours of pixels that lie side by side.</summary>
    /// <param name="toPaint">
    /// Moves a point of the picture into the paint's space, the one its coordinates are in: the canvas's matrix, inverted. The
    /// first pixel's centre is at <c>x + 0.5</c>, <c>y + 0.5</c>.
    /// </param>
    /// <param name="x">The first pixel's x coordinate in the picture.</param>
    /// <param name="y">The pixels' y coordinate in the picture.</param>
    /// <param name="pixels">
    /// Receives red, green, blue and alpha, each 0 to 1 and the colours multiplied by the alpha. Its contents are undefined
    /// before the call.
    /// </param>
    public abstract void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels);

    /// <summary>The same paint moved, turned or resized before the canvas's matrix applies.</summary>
    /// <param name="matrix">
    /// Moves a point of this paint into the space the shapes are drawn in. A matrix that flattens everything gives a paint
    /// that paints nothing.
    /// </param>
    public Paint WithMatrix(Matrix3x2D matrix) => new TransformedPaint(this, matrix);

    // As the other, for a paint that may be long at one row.
    internal virtual void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels, CancellationToken cancellationToken) =>
        Fill(toPaint, x, y, pixels);

    // Whether GetPixels gives the colours too, all of them opaque.
    internal virtual bool HasPixels => false;

    // The colours of pixels that lie side by side, as those of a PixelFormat.Rgba8 picture.
    internal virtual ReadOnlySpan<uint> GetPixels(int x, int y, int count) => throw new NotSupportedException();

    // What painting an area takes beyond a step for each of its pixels, in pixels.
    internal virtual long CountWork(in Matrix3x2D toPaint, RectI area) => 0;

    internal static Vector4 Premultiply(Vector4 color) => (color with { W = 1 }) * color.W;

    internal static Vector4 FromBytes(ColorRgba color) => new Vector4(color.R, color.G, color.B, color.A) / 255;

    internal static Vector4 Checked(Vector4 color, string name)
    {
        // A comparison with a value that is not a number is false.
        bool valid = Vector4.GreaterThanOrEqualAll(color, Vector4.Zero) && Vector4.LessThanOrEqualAll(color, new Vector4(65504));
        return valid && color.W <= 1
            ? color
            : throw new ArgumentOutOfRangeException(name, color, "A colour's parts are not negative and its alpha is at most 1.");
    }
}
