using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>
/// How much of what is drawn shows at each point of a picture. <see cref="Canvas.EndMask"/> makes one, and
/// <see cref="Canvas.Mask"/> applies it. It never changes, and any canvas of the same picture may use it.
/// </summary>
public sealed class Mask
{
    private readonly RectI _bounds;
    private readonly byte[] _values;
    private readonly float _outside;

    internal Mask(RectI bounds, ReadOnlySpan<Vector4> colors, MaskKind kind, Vector4 backdrop, ReadOnlySpan<byte> transfer)
    {
        _bounds = bounds;
        _values = new byte[colors.Length];
        for (int i = 0; i < colors.Length; i++)
            _values[i] = Value(colors[i], kind, backdrop, transfer);
        _outside = Value(Vector4.Zero, kind, backdrop, transfer) / 255f;
    }

    // A mask whose values are weighted sums of the colours' parts, where alpha is the last.
    internal Mask(RectI bounds, ReadOnlySpan<Vector4> colors, Vector4 weights)
    {
        _bounds = bounds;
        _values = new byte[colors.Length];
        for (int i = 0; i < colors.Length; i++)
            _values[i] = (byte)((Math.Clamp(Vector4.Dot(colors[i], weights), 0, 1) * 255) + 0.5f);
    }

    // Multiplies the values of a row of pixels by the mask.
    internal void Apply(int x, int y, Span<float> values)
    {
        bool inside = y >= _bounds.Y && y < _bounds.Bottom;
        for (int i = 0; i < values.Length; i++)
        {
            int at = x + i;
            values[i] *=
                inside && at >= _bounds.X && at < _bounds.Right
                    ? _values[((y - _bounds.Y) * _bounds.Width) + at - _bounds.X] / 255f
                    : _outside;
        }
    }

    private static byte Value(Vector4 color, MaskKind kind, Vector4 backdrop, ReadOnlySpan<byte> transfer)
    {
        float value = kind == MaskKind.Alpha ? color.W : Blending.Luminosity(color + (backdrop * (1 - color.W)));
        byte level = (byte)((Math.Clamp(value, 0, 1) * 255) + 0.5f);
        return transfer.IsEmpty ? level : transfer[level];
    }
}
