using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Pixels;

/// <summary>
/// Converts rows of pixels between interleaved 8- and 16-bit gray and RGB(A) sources and the four RGBA targets.
/// Gray is replicated to red, green and blue; a missing alpha becomes opaque.
/// </summary>
public static class PixelConverter
{
    private static readonly PixelFormat[] Sources =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.GrayAlpha8,
        PixelFormat.GrayAlpha16,
        PixelFormat.Rgb8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
    ];

    private static readonly PixelFormat[] Targets =
    [
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
    ];

    /// <summary>Whether <see cref="ConvertRows"/> supports converting <paramref name="from"/> to <paramref name="to"/>.</summary>
    /// <param name="from">The source format.</param>
    /// <param name="to">The target format.</param>
    public static bool CanConvert(PixelFormat from, PixelFormat to) =>
        Array.IndexOf(Sources, from) >= 0 && Array.IndexOf(Targets, to) >= 0;

    /// <summary>Converts <paramref name="rows"/> rows of <paramref name="width"/> pixels.</summary>
    /// <param name="from">The source format.</param>
    /// <param name="source">The source rows.</param>
    /// <param name="sourceStride">The byte distance between source rows.</param>
    /// <param name="to">The target format.</param>
    /// <param name="destination">The destination rows; bytes past each row's pixels are left untouched.</param>
    /// <param name="destinationStride">The byte distance between destination rows.</param>
    /// <param name="width">The pixels per row.</param>
    /// <param name="rows">The number of rows.</param>
    /// <exception cref="NotSupportedException">The pair is not supported.</exception>
    public static void ConvertRows(
        PixelFormat from,
        ReadOnlySpan<byte> source,
        int sourceStride,
        PixelFormat to,
        Span<byte> destination,
        int destinationStride,
        int width,
        int rows
    )
    {
        if (!CanConvert(from, to))
        {
            throw new NotSupportedException($"Converting {from} to {to} is not supported.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(rows);
        int sourceRow = from.MinStride(0, width);
        int destinationRow = to.MinStride(0, width);
        ArgumentOutOfRangeException.ThrowIfLessThan(sourceStride, sourceRow);
        ArgumentOutOfRangeException.ThrowIfLessThan(destinationStride, destinationRow);
        if (rows == 0)
        {
            return;
        }

        if (source.Length < Required(rows, sourceStride, sourceRow))
        {
            throw new ArgumentException("The source is too small for the rows.", nameof(source));
        }

        if (destination.Length < Required(rows, destinationStride, destinationRow))
        {
            throw new ArgumentException("The destination is too small for the rows.", nameof(destination));
        }

        bool source16 = from.SampleType == SampleType.UInt16;
        bool target16 = to.SampleType == SampleType.UInt16;
        int sourceChannels = from.ChannelCount;
        (int red, int green, int blue) =
            from.ColorModel == ColorModel.Gray ? (0, 0, 0)
            : from.ChannelOrder == ChannelOrder.Bgr ? (2, 1, 0)
            : (0, 1, 2);
        int alpha = from.AlphaMode == AlphaMode.None ? -1 : sourceChannels - 1;
        int max = source16 ? ushort.MaxValue : byte.MaxValue;
        (int targetRed, int targetBlue) = to.ChannelOrder == ChannelOrder.Bgr ? (2, 0) : (0, 2);

        for (int y = 0; y < rows; y++)
        {
            ReadOnlySpan<byte> sourceLine = source.Slice(y * sourceStride, sourceRow);
            Span<byte> destinationLine = destination.Slice(y * destinationStride, destinationRow);
            for (int x = 0; x < width; x++)
            {
                int pixel = x * sourceChannels;
                int target = x * 4;
                int a = alpha < 0 ? max : Read(sourceLine, pixel + alpha, source16);
                Write(destinationLine, target + targetRed, Read(sourceLine, pixel + red, source16), source16, target16);
                Write(destinationLine, target + 1, Read(sourceLine, pixel + green, source16), source16, target16);
                Write(destinationLine, target + targetBlue, Read(sourceLine, pixel + blue, source16), source16, target16);
                Write(destinationLine, target + 3, a, source16, target16);
            }
        }
    }

    private static long Required(int rows, int stride, int row) => ((long)(rows - 1) * stride) + row;

    private static int Read(ReadOnlySpan<byte> line, int sample, bool wide) =>
        wide ? MemoryMarshal.Read<ushort>(line.Slice(sample * 2, 2)) : line[sample];

    private static void Write(Span<byte> line, int sample, int value, bool sourceWide, bool targetWide)
    {
        if (targetWide)
        {
            ushort wide = sourceWide ? (ushort)value : SampleDepth.Expand8To16((byte)value);
            MemoryMarshal.Write(line.Slice(sample * 2, 2), in wide);
        }
        else
        {
            line[sample] = sourceWide ? SampleDepth.Reduce16To8((ushort)value) : (byte)value;
        }
    }
}
