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
        // Most pixels are as the one before.
        Vector4 last = Vector4.Zero;
        byte value = Value(last, kind, backdrop, transfer);
        _outside = value / 255f;
        for (int i = 0; i < colors.Length; i++)
        {
            if (colors[i] != last)
            {
                last = colors[i];
                value = Value(last, kind, backdrop, transfer);
            }

            _values[i] = value;
        }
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
        int first = inside ? Math.Clamp(_bounds.X - x, 0, values.Length) : values.Length,
            last = Math.Clamp(_bounds.Right - x, first, values.Length);
        foreach (ref float value in values[..first])
            value *= _outside;
        if (first < last)
        {
            ReadOnlySpan<byte> row = _values.AsSpan(((y - _bounds.Y) * _bounds.Width) + x + first - _bounds.X, last - first);
            Span<float> covered = values[first..last];
            for (int i = 0; i < row.Length; i++)
                covered[i] *= row[i] / 255f;
        }

        foreach (ref float value in values[last..])
            value *= _outside;
    }

    private static byte Value(Vector4 color, MaskKind kind, Vector4 backdrop, ReadOnlySpan<byte> transfer)
    {
        float value = kind == MaskKind.Alpha ? color.W : Blending.Luminosity(color + (backdrop * (1 - color.W)));
        byte level = (byte)((Math.Clamp(value, 0, 1) * 255) + 0.5f);
        return transfer.IsEmpty ? level : transfer[level];
    }
}
