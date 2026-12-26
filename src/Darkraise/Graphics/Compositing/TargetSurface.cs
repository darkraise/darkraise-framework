using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

// The picture, in its own format.
internal sealed class TargetSurface : Surface
{
    private static readonly PixelFormat Working = new(
        ColorModel.Rgb,
        SampleType.Float32,
        AlphaMode.Premultiplied,
        ChannelOrder.Rgb
    );

    private readonly PixelBuffer _target;
    private readonly int _pixelBytes;
    private readonly Vector4[] _row;

    internal TargetSurface(PixelBuffer target, PointI origin)
        : base(new RectI(origin.X, origin.Y, target.Width, target.Height))
    {
        if (!PixelConverter.CanConvert(target.Format, Working) || !PixelConverter.CanConvert(Working, target.Format))
            throw new NotSupportedException($"A canvas cannot draw on a {target.Format} picture.");
        _target = target;
        _pixelBytes = target.Format.BytesPerPixel(0);
        _row = new Vector4[target.Width];
    }

    internal override void Composite(int x, int y, ReadOnlySpan<Vector4> colors, ReadOnlySpan<float> shape, PaintBlend blend)
    {
        Span<byte> pixels = Row(x, y, colors.Length);
        Span<Vector4> row = _row.AsSpan(0, colors.Length);
        Convert(_target.Format, pixels, Working, MemoryMarshal.AsBytes(row), row.Length);
        for (int i = 0; i < row.Length; i++)
            row[i] = Blending.Over(row[i], colors[i], blend);
        Convert(Working, MemoryMarshal.AsBytes(row), _target.Format, pixels, row.Length);
    }

    internal override bool TryFill(int x, int y, int count, Vector4 color)
    {
        Span<byte> pixels = Row(x, y, count);
        Convert(Working, MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in color)), _target.Format, pixels, 1);
        for (int done = _pixelBytes; done < pixels.Length; done *= 2)
            pixels[..Math.Min(done, pixels.Length - done)].CopyTo(pixels[done..]);
        return true;
    }

    internal override void ReadBackdrop(int x, int y, Span<Vector4> colors) =>
        Convert(_target.Format, Row(x, y, colors.Length), Working, MemoryMarshal.AsBytes(colors), colors.Length);

    private Span<byte> Row(int x, int y, int count) =>
        _target.GetRow(0, y - Bounds.Y).Slice((x - Bounds.X) * _pixelBytes, count * _pixelBytes);

    private static void Convert(PixelFormat from, ReadOnlySpan<byte> source, PixelFormat to, Span<byte> target, int count) =>
        PixelConverter.ConvertRows(from, source, source.Length, to, target, target.Length, count, 1);
}
