using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Pixels;

/// <summary>
/// Converts rows of pixels between interleaved formats: any gray, gray-alpha or RGB-model source (any channel order,
/// alpha first or last), or <see cref="PixelFormat.Cmyk8"/> and <see cref="PixelFormat.Cmyk16"/> plain or inverted, to
/// any gray, gray-alpha or RGB-model target, with 8- and 16-bit integer, half and single samples and straight or
/// premultiplied alpha. Gray is replicated to red, green and blue; colour becomes gray by BT.601 weights; a missing
/// alpha becomes opaque, and a target without alpha receives the straight colour.
/// </summary>
public static partial class PixelConverter
{
    private static readonly SimdWidth Width = SimdSupport.Detected;

    /// <summary>Whether <see cref="ConvertRows"/> supports converting <paramref name="from"/> to <paramref name="to"/>.</summary>
    /// <param name="from">The source format.</param>
    /// <param name="to">The target format.</param>
    public static bool CanConvert(PixelFormat from, PixelFormat to) => IsSource(from) && IsTarget(to);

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
        switch (Width)
        {
            case SimdWidth.V256:
                ConvertRowsV256(from, source, sourceStride, to, destination, destinationStride, width, rows);
                break;
            case SimdWidth.V128:
                ConvertRowsV128(from, source, sourceStride, to, destination, destinationStride, width, rows);
                break;
            default:
                ConvertRowsScalar(from, source, sourceStride, to, destination, destinationStride, width, rows);
                break;
        }
    }

    internal static void ConvertRowsScalar(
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
        if (Check(from, source, sourceStride, to, destination, destinationStride, width, rows))
        {
            ConvertScalar(from, source, sourceStride, to, destination, destinationStride, width, rows);
        }
    }

    // The argument checks of ConvertRows; false when there are no rows to convert.
    private static bool Check(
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
            return false;
        }

        if (source.Length < Required(rows, sourceStride, sourceRow))
        {
            throw new ArgumentException("The source is too small for the rows.", nameof(source));
        }

        if (destination.Length < Required(rows, destinationStride, destinationRow))
        {
            throw new ArgumentException("The destination is too small for the rows.", nameof(destination));
        }

        return true;
    }

    private static void ConvertScalar(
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
        if (IsFloat(from.SampleType) || IsFloat(to.SampleType))
        {
            ConvertFloat(from, source, sourceStride, to, destination, destinationStride, width, rows);
        }
        else
        {
            ConvertInteger(from, source, sourceStride, to, destination, destinationStride, width, rows);
        }
    }

    private static bool IsTarget(PixelFormat format) =>
        format.Layout == PixelLayout.Interleaved
        && format.ColorModel is ColorModel.Gray or ColorModel.Rgb
        && format.SampleType is >= SampleType.UInt8 and <= SampleType.Float32
        && format.AlphaMode is >= AlphaMode.None and <= AlphaMode.Premultiplied;

    private static bool IsSource(PixelFormat format) =>
        IsTarget(format)
        || (
            format.Layout == PixelLayout.Interleaved
            && format.ColorModel == ColorModel.Cmyk
            && format.AlphaMode == AlphaMode.None
            && format.SampleType is SampleType.UInt8 or SampleType.UInt16
        );

    private static bool IsFloat(SampleType type) => type is SampleType.Float16 or SampleType.Float32;

    private static long Required(int rows, int stride, int row) => ((long)(rows - 1) * stride) + row;

    // Both sides integer: every step runs at the wider of the two depths, in 64-bit arithmetic, which the 16-bit
    // products need.
    private static void ConvertInteger(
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
        bool sourceWide = from.SampleType == SampleType.UInt16;
        bool targetWide = to.SampleType == SampleType.UInt16;
        bool widen = targetWide && !sourceWide;
        bool narrow = sourceWide && !targetWide;
        long max = sourceWide || targetWide ? ushort.MaxValue : byte.MaxValue;
        Channels s = Channels.Of(from);
        Channels t = Channels.Of(to);
        (bool unpremultiply, bool premultiply) = AlphaSteps(from, to);
        bool cmyk = from.ColorModel == ColorModel.Cmyk;
        bool toGray = to.ColorModel == ColorModel.Gray;
        bool fromGray = from.ColorModel == ColorModel.Gray;
        int sourceRow = from.MinStride(0, width);
        int destinationRow = to.MinStride(0, width);

        for (int y = 0; y < rows; y++)
        {
            ReadOnlySpan<byte> line = source.Slice(y * sourceStride, sourceRow);
            Span<byte> output = destination.Slice(y * destinationStride, destinationRow);
            for (int x = 0; x < width; x++)
            {
                int p = x * s.Count;
                int q = x * t.Count;
                long r,
                    g,
                    b;
                if (cmyk)
                {
                    long c = Read(line, p, sourceWide, widen),
                        m = Read(line, p + 1, sourceWide, widen),
                        ye = Read(line, p + 2, sourceWide, widen),
                        k = Read(line, p + 3, sourceWide, widen);
                    if (from.Inverted)
                    {
                        (r, g, b) = (Scale(c * k, max), Scale(m * k, max), Scale(ye * k, max));
                    }
                    else
                    {
                        (r, g, b) = (
                            Scale((max - c) * (max - k), max),
                            Scale((max - m) * (max - k), max),
                            Scale((max - ye) * (max - k), max)
                        );
                    }
                }
                else
                {
                    r = Read(line, p + s.Red, sourceWide, widen);
                    g = Read(line, p + s.Green, sourceWide, widen);
                    b = Read(line, p + s.Blue, sourceWide, widen);
                }

                long a = s.Alpha < 0 ? max : Read(line, p + s.Alpha, sourceWide, widen);
                if (unpremultiply)
                {
                    (r, g, b) = (Unpremultiply(r, a, max), Unpremultiply(g, a, max), Unpremultiply(b, a, max));
                }

                if (toGray)
                {
                    long gray = fromGray ? r : ((19595 * r) + (38470 * g) + (7471 * b) + 32768) >> 16;
                    Write(output, q, premultiply ? Scale(gray * a, max) : gray, targetWide, narrow);
                }
                else
                {
                    if (premultiply)
                    {
                        (r, g, b) = (Scale(r * a, max), Scale(g * a, max), Scale(b * a, max));
                    }

                    Write(output, q + t.Red, r, targetWide, narrow);
                    Write(output, q + t.Green, g, targetWide, narrow);
                    Write(output, q + t.Blue, b, targetWide, narrow);
                }

                if (t.Alpha >= 0)
                {
                    Write(output, q + t.Alpha, a, targetWide, narrow);
                }
            }
        }
    }

    // Either side float: every step runs in single precision; integer samples divide by their maximum.
    private static void ConvertFloat(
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
        SampleType sourceType = from.SampleType;
        SampleType targetType = to.SampleType;
        Channels s = Channels.Of(from);
        Channels t = Channels.Of(to);
        (bool unpremultiply, bool premultiply) = AlphaSteps(from, to);
        bool cmyk = from.ColorModel == ColorModel.Cmyk;
        bool toGray = to.ColorModel == ColorModel.Gray;
        bool fromGray = from.ColorModel == ColorModel.Gray;
        int sourceRow = from.MinStride(0, width);
        int destinationRow = to.MinStride(0, width);

        for (int y = 0; y < rows; y++)
        {
            ReadOnlySpan<byte> line = source.Slice(y * sourceStride, sourceRow);
            Span<byte> output = destination.Slice(y * destinationStride, destinationRow);
            for (int x = 0; x < width; x++)
            {
                int p = x * s.Count;
                int q = x * t.Count;
                float r,
                    g,
                    b;
                if (cmyk)
                {
                    float c = ReadFloat(line, p, sourceType),
                        m = ReadFloat(line, p + 1, sourceType),
                        ye = ReadFloat(line, p + 2, sourceType),
                        k = ReadFloat(line, p + 3, sourceType);
                    (r, g, b) = from.Inverted
                        ? (c * k, m * k, ye * k)
                        : ((1 - c) * (1 - k), (1 - m) * (1 - k), (1 - ye) * (1 - k));
                }
                else
                {
                    r = ReadFloat(line, p + s.Red, sourceType);
                    g = ReadFloat(line, p + s.Green, sourceType);
                    b = ReadFloat(line, p + s.Blue, sourceType);
                }

                float a = s.Alpha < 0 ? 1 : ReadFloat(line, p + s.Alpha, sourceType);
                if (unpremultiply)
                {
                    (r, g, b) = a == 0 ? (0, 0, 0) : (r / a, g / a, b / a);
                }

                if (toGray)
                {
                    float gray = fromGray ? r : (0.299f * r) + (0.587f * g) + (0.114f * b);
                    WriteFloat(output, q, premultiply ? gray * a : gray, targetType);
                }
                else
                {
                    if (premultiply)
                    {
                        (r, g, b) = (r * a, g * a, b * a);
                    }

                    WriteFloat(output, q + t.Red, r, targetType);
                    WriteFloat(output, q + t.Green, g, targetType);
                    WriteFloat(output, q + t.Blue, b, targetType);
                }

                if (t.Alpha >= 0)
                {
                    WriteFloat(output, q + t.Alpha, a, targetType);
                }
            }
        }
    }

    // Both premultiplied: no alpha step. Premultiplied to anything else: straight colour first.
    private static (bool Unpremultiply, bool Premultiply) AlphaSteps(PixelFormat from, PixelFormat to)
    {
        bool fromPremultiplied = from.AlphaMode == AlphaMode.Premultiplied;
        bool toPremultiplied = to.AlphaMode == AlphaMode.Premultiplied;
        return (fromPremultiplied && !toPremultiplied, !fromPremultiplied && toPremultiplied);
    }

    private static long Scale(long product, long max) => (product + (max / 2)) / max;

    private static long Unpremultiply(long c, long a, long max) => a == 0 ? 0 : Math.Min(max, ((c * max) + (a / 2)) / a);

    private static long Read(ReadOnlySpan<byte> line, int sample, bool wide, bool widen)
    {
        if (wide)
        {
            return MemoryMarshal.Read<ushort>(line.Slice(sample * 2, 2));
        }

        return widen ? SampleDepth.Expand8To16(line[sample]) : line[sample];
    }

    private static void Write(Span<byte> line, int sample, long value, bool wide, bool narrow)
    {
        if (wide)
        {
            ushort sixteen = (ushort)value;
            MemoryMarshal.Write(line.Slice(sample * 2, 2), in sixteen);
        }
        else
        {
            line[sample] = narrow ? SampleDepth.Reduce16To8((ushort)value) : (byte)value;
        }
    }

    private static float ReadFloat(ReadOnlySpan<byte> line, int sample, SampleType type) =>
        type switch
        {
            SampleType.UInt8 => line[sample] / 255f,
            SampleType.UInt16 => MemoryMarshal.Read<ushort>(line.Slice(sample * 2, 2)) / 65535f,
            SampleType.Float16 => (float)MemoryMarshal.Read<Half>(line.Slice(sample * 2, 2)),
            _ => MemoryMarshal.Read<float>(line.Slice(sample * 4, 4)),
        };

    private static void WriteFloat(Span<byte> line, int sample, float value, SampleType type)
    {
        switch (type)
        {
            case SampleType.UInt8:
                line[sample] = (byte)ToInteger(value, byte.MaxValue);
                break;
            case SampleType.UInt16:
                ushort sixteen = (ushort)ToInteger(value, ushort.MaxValue);
                MemoryMarshal.Write(line.Slice(sample * 2, 2), in sixteen);
                break;
            case SampleType.Float16:
                Half half = (Half)value;
                MemoryMarshal.Write(line.Slice(sample * 2, 2), in half);
                break;
            default:
                MemoryMarshal.Write(line.Slice(sample * 4, 4), in value);
                break;
        }
    }

    private static int ToInteger(float value, int max) =>
        float.IsNaN(value) ? 0 : (int)MathF.Round(Math.Clamp(value, 0f, 1f) * max, MidpointRounding.ToEven);

    // Sample indices within a pixel; gray has red, green and blue at 0, CMYK has its four inks at 0-3.
    private readonly record struct Channels(int Count, int Red, int Green, int Blue, int Alpha)
    {
        public static Channels Of(PixelFormat format)
        {
            int count = format.ChannelCount;
            int alpha =
                format.AlphaMode == AlphaMode.None ? -1
                : format.AlphaFirst ? 0
                : count - 1;
            int first = format.AlphaFirst ? 1 : 0;
            return format.ColorModel switch
            {
                ColorModel.Gray => new(count, 0, 0, 0, alpha),
                ColorModel.Cmyk => new(count, 0, 1, 2, alpha),
                _ when format.ChannelOrder == ChannelOrder.Bgr => new(count, first + 2, first + 1, first, alpha),
                _ => new(count, first, first + 1, first + 2, alpha),
            };
        }
    }
}
