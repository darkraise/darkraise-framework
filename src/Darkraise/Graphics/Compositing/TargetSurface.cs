using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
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

    private const uint White = 0xFFFFFFFF;

    private readonly PixelBuffer _target;
    private readonly int _pixelBytes;
    private readonly Vector4[] _row;
    private readonly bool _isBytes;
    private readonly bool _isBgr;

    // What an opaque ink makes of a white pixel for each coverage; 0 where that is not known yet.
    private readonly uint[] _onWhite = new uint[256];
    private Vector4 _inkOnWhite;

    internal TargetSurface(PixelBuffer target, PointI origin)
        : base(new RectI(origin.X, origin.Y, target.Width, target.Height))
    {
        if (!PixelConverter.CanConvert(target.Format, Working) || !PixelConverter.CanConvert(Working, target.Format))
            throw new NotSupportedException($"A canvas cannot draw on a {target.Format} picture.");
        _target = target;
        _pixelBytes = target.Format.BytesPerPixel(0);
        _row = new Vector4[target.Width];
        _isBgr = target.Format == PixelFormat.Bgra8;
        _isBytes = _isBgr || target.Format == PixelFormat.Rgba8;
    }

    internal override void Composite(int x, int y, ReadOnlySpan<Vector4> colors, ReadOnlySpan<float> shape, PaintBlend blend)
    {
        if (_isBytes)
        {
            CompositeBytes(MemoryMarshal.Cast<byte, uint>(Row(x, y, colors.Length)), colors, blend);
            return;
        }

        // A clear colour changes nothing, and going through multiplied floats would lose the colour of a clear pixel.
        for (int at = 0; at < colors.Length; )
        {
            int count = 0;
            while (at + count < colors.Length && colors[at + count] != Vector4.Zero)
                count++;
            if (count > 0)
                CompositeRun(x + at, y, colors.Slice(at, count), blend);
            at += count + 1;
        }
    }

    // The same with 8-bit pixels of four parts, one at a time.
    private void CompositeBytes(Span<uint> pixels, ReadOnlySpan<Vector4> colors, PaintBlend blend)
    {
        for (int i = 0; i < colors.Length; i++)
        {
            Vector4 upper = colors[i];
            if (upper == Vector4.Zero)
                continue;
            if (upper.W == 1 && blend == PaintBlend.Normal)
            {
                pixels[i] = ToPixel(upper);
                continue;
            }

            Vector4 lower = FromPixel(pixels[i]);
            pixels[i] = ToPixel(
                blend == PaintBlend.Normal ? upper + (lower * (1 - upper.W)) : Blending.Over(lower, upper, blend)
            );
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector4 FromPixel(uint pixel)
    {
        Vector128<uint> parts = Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalarUnsafe(pixel).AsByte()));
        if (_isBgr)
            parts = Vector128.Shuffle(parts, Vector128.Create(2u, 1, 0, 3));
        Vector4 color = (Vector128.ConvertToSingle(parts.AsInt32()) * (1 / 255f)).AsVector4();
        return color.W == 1 ? color : (color with { W = 1 }) * color.W;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ToPixel(Vector4 color)
    {
        if (color.W is > 0 and < 1)
            color = (color / color.W) with { W = color.W };
        color = Vector4.Clamp(color, Vector4.Zero, Vector4.One);
        Vector128<int> parts = Vector128.ConvertToInt32((color.AsVector128() * 255f) + Vector128.Create(0.5f));
        if (_isBgr)
            parts = Vector128.Shuffle(parts, Vector128.Create(2, 1, 0, 3));
        Vector128<short> shorts = Vector128.Narrow(parts, parts);
        return Vector128.Narrow(shorts.AsUInt16(), shorts.AsUInt16()).AsUInt32().ToScalar();
    }

    private void CompositeRun(int x, int y, ReadOnlySpan<Vector4> colors, PaintBlend blend)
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

    internal override bool TryCopy(int x, int y, ReadOnlySpan<uint> pixels)
    {
        if (!_isBytes)
            return false;
        Span<uint> row = MemoryMarshal.Cast<byte, uint>(Row(x, y, pixels.Length));
        if (!_isBgr)
        {
            pixels.CopyTo(row);
            return true;
        }

        for (int i = 0; i < pixels.Length; i++)
        {
            uint pixel = pixels[i];
            row[i] = (pixel & 0xFF00FF00) | ((pixel >> 16) & 0xFF) | ((pixel & 0xFF) << 16);
        }

        return true;
    }

    internal override bool TryCover(int x, int y, ReadOnlySpan<byte> coverage, Vector4 color)
    {
        if (!_isBytes)
            return false;
        if (color != _inkOnWhite)
        {
            _inkOnWhite = color;
            Array.Clear(_onWhite);
        }

        Span<uint> row = MemoryMarshal.Cast<byte, uint>(Row(x, y, coverage.Length));
        for (int i = 0; i < coverage.Length; i++)
        {
            byte covered = coverage[i];
            if (covered == 0)
                continue;
            uint under = row[i];
            if (under != White)
                row[i] = Cover(under, covered, color);
            else if (_onWhite[covered] is not 0 and var known)
                row[i] = known;
            else
                row[i] = _onWhite[covered] = Cover(White, covered, color);
        }

        return true;
    }

    private uint Cover(uint under, byte covered, Vector4 color)
    {
        Vector4 upper = color * (covered / 255f);
        return ToPixel(upper + (FromPixel(under) * (1 - upper.W)));
    }

    internal override void ReadBackdrop(int x, int y, Span<Vector4> colors) =>
        Convert(_target.Format, Row(x, y, colors.Length), Working, MemoryMarshal.AsBytes(colors), colors.Length);

    private Span<byte> Row(int x, int y, int count) =>
        _target.GetRow(0, y - Bounds.Y).Slice((x - Bounds.X) * _pixelBytes, count * _pixelBytes);

    private static void Convert(PixelFormat from, ReadOnlySpan<byte> source, PixelFormat to, Span<byte> target, int count) =>
        PixelConverter.ConvertRows(from, source, source.Length, to, target, target.Length, count, 1);
}
