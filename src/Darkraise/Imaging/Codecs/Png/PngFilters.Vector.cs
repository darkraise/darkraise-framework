using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Codecs.Png;

// A pixel of 3, 4, 6 or 8 bytes at a time, since each needs the one before it; the row above alone is added 16 bytes at a
// time.
internal static partial class PngFilters
{
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void UnfilterV128(byte type, Span<byte> row, ReadOnlySpan<byte> previous, int unit)
    {
        previous = previous[..row.Length];
        ref byte to = ref MemoryMarshal.GetReference(row);
        ref byte above = ref MemoryMarshal.GetReference(previous);
        int i = 0;
        if (type == 2)
        {
            for (; i + 16 <= row.Length; i += 16)
                (Vector128.LoadUnsafe(ref to, (nuint)i) + Vector128.LoadUnsafe(ref above, (nuint)i)).StoreUnsafe(
                    ref to,
                    (nuint)i
                );
            for (; i < row.Length; i++)
                row[i] += previous[i];
            return;
        }

        // Eight bytes are read at a pixel, whatever its size.
        Vector128<byte> left = Vector128<byte>.Zero;
        Vector128<short> wideLeft = Vector128<short>.Zero,
            corner = Vector128<short>.Zero;
        for (; i + 8 <= row.Length; i += unit)
        {
            Vector128<byte> pixel = Load(ref to, i);
            switch (type)
            {
                case 1:
                    left += pixel;
                    break;
                case 3:
                    Vector128<byte> up = Load(ref above, i);
                    left = pixel + (left & up) + (((left ^ up) >>> 1) & Vector128.Create((byte)0x7F));
                    break;
                default:
                    Vector128<short> wideUp = Vector128.WidenLower(Load(ref above, i)).AsInt16();
                    wideLeft =
                        (Vector128.WidenLower(pixel).AsInt16() + Paeth(wideLeft, wideUp, corner)) & Vector128.Create((short)0xFF);
                    corner = wideUp;
                    left = Vector128.Narrow(wideLeft, wideLeft).AsByte();
                    break;
            }
            Store(left, ref Unsafe.Add(ref to, i), unit);
        }

        for (; i < row.Length; i++)
        {
            byte a = i < unit ? (byte)0 : row[i - unit],
                b = previous[i],
                c = i < unit ? (byte)0 : previous[i - unit];
            row[i] += type switch
            {
                1 => a,
                3 => (byte)((a + b) >> 1),
                _ => Paeth(a, b, c),
            };
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Load(ref byte from, int at) =>
        Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref from, at))).AsByte();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store(Vector128<byte> pixel, ref byte to, int unit)
    {
        if (unit == 8)
        {
            Unsafe.WriteUnaligned(ref to, pixel.AsUInt64().ToScalar());
            return;
        }
        uint four = pixel.AsUInt32().ToScalar();
        if (unit != 3)
        {
            Unsafe.WriteUnaligned(ref to, four);
            if (unit == 6)
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref to, 4), pixel.AsUInt16().GetElement(2));
            return;
        }
        Unsafe.WriteUnaligned(ref to, (ushort)four);
        Unsafe.Add(ref to, 2) = (byte)(four >> 16);
    }

    // The neighbour nearest to a + b - c, the left one and then the one above first when they are as near.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Paeth(Vector128<short> a, Vector128<short> b, Vector128<short> c)
    {
        Vector128<short> fromA = b - c,
            fromB = a - c,
            fromC = Vector128.Abs(fromA + fromB);
        fromA = Vector128.Abs(fromA);
        fromB = Vector128.Abs(fromB);
        Vector128<short> nearest = Vector128.Min(fromA, Vector128.Min(fromB, fromC));
        return Vector128.ConditionalSelect(
            Vector128.Equals(nearest, fromA),
            a,
            Vector128.ConditionalSelect(Vector128.Equals(nearest, fromB), b, c)
        );
    }
}
