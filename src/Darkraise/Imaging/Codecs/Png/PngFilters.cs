using System.Runtime.CompilerServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Png;

// The five PNG scanline filters. `unit` is the filter's byte distance to the pixel on the left: the bytes per
// complete pixel, rounded up to one byte. The row above the first row is all zeros.
internal static partial class PngFilters
{
    public const int Count = 5;

    public static void Unfilter(byte type, Span<byte> row, ReadOnlySpan<byte> previous, int unit)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(unit);
        if (previous.Length < row.Length)
            throw new ArgumentException(
                $"The row above has {previous.Length} bytes, fewer than the row's {row.Length}.",
                nameof(previous)
            );
        if (SimdSupport.Detected != SimdWidth.Scalar && type is >= 1 and <= 4 && (unit is 3 or 4 or 6 or 8))
            UnfilterV128(type, row, previous, unit);
        else
            UnfilterScalar(type, row, previous, unit);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void UnfilterScalar(byte type, Span<byte> row, ReadOnlySpan<byte> previous, int unit)
    {
        int head = Math.Min(unit, row.Length);
        switch (type)
        {
            case 0:
                return;
            case 1:
                for (int i = head; i < row.Length; i++)
                    row[i] += row[i - unit];
                return;
            case 2:
                for (int i = 0; i < row.Length; i++)
                    row[i] += previous[i];
                return;
            case 3:
                for (int i = 0; i < head; i++)
                    row[i] += (byte)(previous[i] >> 1);
                for (int i = head; i < row.Length; i++)
                    row[i] += (byte)((row[i - unit] + previous[i]) >> 1);
                return;
            case 4:
                for (int i = 0; i < head; i++)
                    row[i] += previous[i];
                for (int i = head; i < row.Length; i++)
                    row[i] += Paeth(row[i - unit], previous[i], previous[i - unit]);
                return;
            default:
                throw new MalformedFileException($"The PNG uses an unknown filter type {type}.");
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Filter(byte type, ReadOnlySpan<byte> row, ReadOnlySpan<byte> previous, int unit, Span<byte> residual)
    {
        int head = Math.Min(unit, row.Length);
        switch (type)
        {
            case 0:
                row.CopyTo(residual);
                return;
            case 1:
                row[..head].CopyTo(residual);
                for (int i = head; i < row.Length; i++)
                    residual[i] = (byte)(row[i] - row[i - unit]);
                return;
            case 2:
                for (int i = 0; i < row.Length; i++)
                    residual[i] = (byte)(row[i] - previous[i]);
                return;
            case 3:
                for (int i = 0; i < head; i++)
                    residual[i] = (byte)(row[i] - (previous[i] >> 1));
                for (int i = head; i < row.Length; i++)
                    residual[i] = (byte)(row[i] - ((row[i - unit] + previous[i]) >> 1));
                return;
            case 4:
                for (int i = 0; i < head; i++)
                    residual[i] = (byte)(row[i] - previous[i]);
                for (int i = head; i < row.Length; i++)
                    residual[i] = (byte)(row[i] - Paeth(row[i - unit], previous[i], previous[i - unit]));
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, "PNG filter types are 0 to 4.");
        }
    }

    // libpng's heuristic: the filter whose residuals, read as signed bytes, have the smallest absolute sum.
    // output receives the filter type byte followed by the residuals, so it is one byte longer than row.
    public static void FilterBest(
        ReadOnlySpan<byte> row,
        ReadOnlySpan<byte> previous,
        int unit,
        Span<byte> output,
        Span<byte> scratch
    )
    {
        var residual = scratch[..row.Length];
        long best = long.MaxValue;
        for (byte type = 0; type < Count; type++)
        {
            Filter(type, row, previous, unit, residual);
            long score = 0;
            foreach (byte b in residual)
                score += Math.Abs((int)(sbyte)b);
            if (score < best)
            {
                best = score;
                output[0] = type;
                residual.CopyTo(output[1..]);
            }
        }
    }

    public static byte Paeth(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
            return a;
        return pb <= pc ? b : c;
    }
}
