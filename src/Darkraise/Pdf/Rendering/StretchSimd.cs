using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Pdf.Rendering;

/// <summary>The sums of an <see cref="ImageStretcher"/>'s rows.</summary>
internal static class StretchSimd
{
    /// <summary>Adds the bytes of a row, each times a weight.</summary>
    internal static void AddRow(ReadOnlySpan<byte> row, int weight, Span<int> sums, SimdWidth width)
    {
        int x = width switch
        {
            SimdWidth.V256 => AddRowV256(row, weight, sums),
            SimdWidth.V128 => AddRowV128(row, weight, sums),
            _ => 0,
        };
        for (; x < sums.Length; x++)
            sums[x] += row[x] * weight;
    }

    private static int AddRowV128(ReadOnlySpan<byte> row, int weight, Span<int> sums)
    {
        int x = 0;
        for (; x + 16 <= sums.Length; x += 16)
        {
            (Vector128<ushort> low, Vector128<ushort> high) = Vector128.Widen(Vector128.Create(row.Slice(x, 16)));
            Span<int> to = sums.Slice(x, 16);
            (Vector128.Create(to[..4]) + (Vector128.WidenLower(low).AsInt32() * weight)).CopyTo(to);
            (Vector128.Create(to.Slice(4, 4)) + (Vector128.WidenUpper(low).AsInt32() * weight)).CopyTo(to[4..]);
            (Vector128.Create(to.Slice(8, 4)) + (Vector128.WidenLower(high).AsInt32() * weight)).CopyTo(to[8..]);
            (Vector128.Create(to.Slice(12, 4)) + (Vector128.WidenUpper(high).AsInt32() * weight)).CopyTo(to[12..]);
        }

        return x;
    }

    private static int AddRowV256(ReadOnlySpan<byte> row, int weight, Span<int> sums)
    {
        int x = 0;
        for (; x + 16 <= sums.Length; x += 16)
        {
            Vector256<ushort> both = Vector256.WidenLower(Vector256.Create(Vector128.Create(row.Slice(x, 16)), default));
            Span<int> to = sums.Slice(x, 16);
            (Vector256.Create(to[..8]) + (Vector256.WidenLower(both).AsInt32() * weight)).CopyTo(to);
            (Vector256.Create(to.Slice(8, 8)) + (Vector256.WidenUpper(both).AsInt32() * weight)).CopyTo(to[8..]);
        }

        return x;
    }

    /// <summary>Makes the sums bytes again.</summary>
    internal static void StoreRow(ReadOnlySpan<int> sums, Span<byte> row, SimdWidth width)
    {
        int x = width == SimdWidth.Scalar ? 0 : StoreRowV128(sums, row);
        for (; x < row.Length; x++)
            row[x] = (byte)Math.Clamp(sums[x] >> 16, 0, 255);
    }

    private static int StoreRowV128(ReadOnlySpan<int> sums, Span<byte> row)
    {
        Vector128<short> none = Vector128<short>.Zero,
            most = Vector128.Create((short)255);
        int x = 0;
        for (; x + 8 <= row.Length; x += 8)
        {
            Vector128<short> both = Vector128.NarrowWithSaturation(
                Vector128.Create(sums.Slice(x, 4)) >> 16,
                Vector128.Create(sums.Slice(x + 4, 4)) >> 16
            );
            both = Vector128.Min(Vector128.Max(both, none), most);
            MemoryMarshal.Write(row.Slice(x, 8), Vector128.Narrow(both, both).AsInt64().ToScalar());
        }

        return x;
    }
}
