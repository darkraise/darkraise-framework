using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

// What a canvas draws on: the picture itself or a group's layer.
internal abstract class Surface(RectI bounds)
{
    internal RectI Bounds { get; } = bounds;

    // Whether Composite needs the shape.
    internal virtual bool KeepsShape => false;

    // Puts a row of colours, already multiplied by all that makes them fainter, on top. shape says how much of each pixel
    // the object covers, whatever its alpha.
    internal abstract void Composite(int x, int y, ReadOnlySpan<Vector4> colors, ReadOnlySpan<float> shape, PaintBlend blend);

    // Replaces a row by one opaque colour; false when the surface needs Composite for it.
    internal abstract bool TryFill(int x, int y, int count, Vector4 color);

    // What a group that starts now has under it.
    internal abstract void ReadBackdrop(int x, int y, Span<Vector4> colors);
}
