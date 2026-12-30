using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Graphics;

// A picture's pixels, multiplied by their alpha: 16-bit integers, or floats when it had floats.
internal sealed class ImageLevel
{
    private const float FromShort = 1f / 65535;

    private readonly ushort[]? _shorts;
    private readonly Vector4[]? _floats;

    private ImageLevel(int width, int height, bool floats)
    {
        (Width, Height) = (width, height);
        long count = (long)width * height;
        if (count * 4 > Array.MaxLength)
            throw new ImageLimitExceededException($"A picture of {width}x{height} pixels is too large to paint with.");
        if (floats)
            _floats = new Vector4[count];
        else
            _shorts = new ushort[count * 4];
    }

    internal int Width { get; }

    internal int Height { get; }

    internal Vector4 this[int x, int y]
    {
        get
        {
            int at = (y * Width) + x;
            if (_floats is not null)
                return _floats[at];
            ReadOnlySpan<ushort> p = _shorts.AsSpan(at * 4, 4);
            return new Vector4(p[0], p[1], p[2], p[3]) * FromShort;
        }
        private set
        {
            int at = (y * Width) + x;
            if (_floats is not null)
            {
                _floats[at] = value;
                return;
            }

            Span<ushort> p = _shorts.AsSpan(at * 4, 4);
            for (int i = 0; i < 4; i++)
                p[i] = (ushort)((value[i] * 65535) + 0.5f);
        }
    }

    internal static ImageLevel Read(PixelBuffer image)
    {
        bool floats = image.Format.SampleType is SampleType.Float16 or SampleType.Float32;
        var format = new PixelFormat(
            ColorModel.Rgb,
            floats ? SampleType.Float32 : SampleType.UInt16,
            AlphaMode.Premultiplied,
            ChannelOrder.Rgb
        );
        if (!PixelConverter.CanConvert(image.Format, format))
            throw new NotSupportedException($"A canvas cannot paint with a {image.Format} picture.");
        var level = new ImageLevel(image.Width, image.Height, floats);
        for (int y = 0; y < image.Height; y++)
        {
            Span<byte> row = floats
                ? MemoryMarshal.AsBytes(level._floats.AsSpan(y * image.Width, image.Width))
                : MemoryMarshal.AsBytes(level._shorts.AsSpan(y * image.Width * 4, image.Width * 4));
            ReadOnlySpan<byte> source = image.GetRow(0, y);
            PixelConverter.ConvertRows(image.Format, source, source.Length, format, row, row.Length, image.Width, 1);
        }

        if (floats)
        {
            foreach (ref Vector4 pixel in level._floats.AsSpan())
            {
                // Zero for what is negative or not a number; the alpha is at most 1.
                pixel = Vector4.ConditionalSelect(Vector4.GreaterThan(pixel, Vector4.Zero), pixel, Vector4.Zero);
                pixel = Vector4.Min(pixel, new Vector4(65504, 65504, 65504, 1));
            }
        }

        return level;
    }

    // The picture and each half of the one before it, down to one pixel.
    internal static ImageLevel[] Halve(ImageLevel full)
    {
        var levels = new List<ImageLevel> { full };
        while (levels[^1] is { } last && (last.Width > 1 || last.Height > 1))
        {
            var half = new ImageLevel(Math.Max(1, last.Width / 2), Math.Max(1, last.Height / 2), last._floats is not null);
            Vector3[] across = Shares(last.Width, half.Width),
                down = Shares(last.Height, half.Height);
            for (int y = 0; y < half.Height; y++)
            {
                for (int x = 0; x < half.Width; x++)
                    half[x, y] = Average(last, x * 2, y * 2, across[x], down[y]);
            }

            levels.Add(half);
        }

        return [.. levels];
    }

    private static Vector4 Average(ImageLevel from, int left, int top, Vector3 across, Vector3 down)
    {
        Vector4 sum = Vector4.Zero;
        for (int y = 0; y < 3 && top + y < from.Height; y++)
        {
            for (int x = 0; x < 3 && left + x < from.Width; x++)
                sum += from[left + x, top + y] * (across[x] * down[y]);
        }

        return Vector4.Min(sum, new Vector4(65504, 65504, 65504, 1));
    }

    // How much of each new pixel comes from old pixel 2i, 2i + 1 and 2i + 2, by the area they share.
    private static Vector3[] Shares(int from, int to)
    {
        var shares = new Vector3[to];
        if (from == 1)
        {
            shares[0] = Vector3.UnitX;
            return shares;
        }

        double size = (double)from / to;
        for (int i = 0; i < to; i++)
        {
            double start = (i * size) - (2 * i),
                end = start + size;
            for (int k = 0; k < 3; k++)
                shares[i][k] = (float)(Math.Max(0, Math.Min(end, k + 1) - Math.Max(start, k)) / size);
        }

        return shares;
    }
}
