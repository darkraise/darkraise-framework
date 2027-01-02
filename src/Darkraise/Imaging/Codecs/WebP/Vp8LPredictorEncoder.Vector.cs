// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/predictor_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.WebP;

// The encoder's pixel loops in 128-bit lanes, each equal to its scalar twin. Every pixel is known here, so the predictors
// that read the left one take four at a time too.
internal static partial class Vp8LPredictorEncoder
{
    // Writes the residuals of the first pixels, a multiple of four, and gives their number.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int PredictorSubV128(int mode, ReadOnlySpan<uint> s, int inPos, int upperPos, int numPixels, Span<uint> output)
    {
        int count = numPixels & ~3;
        if (count == 0 || mode is 0 or > 13)
            return 0;
        output = output[..count];
        ref uint input = ref MemoryMarshal.GetReference(s.Slice(inPos, count));
        // The pixel before the first is there in every mode that reads it, and so is the one after the last.
        ref uint before = ref MemoryMarshal.GetReference(s.Slice(inPos - (mode is 2 or 3 or 4 or 8 or 9 ? 0 : 1), count));
        ref uint above = ref MemoryMarshal.GetReference(s.Slice(upperPos, count));
        ref uint target = ref MemoryMarshal.GetReference(output);
        for (int x = 0; x < count; x += 4)
        {
            Vector128<byte> left = Load(ref before, x);
            Vector128<byte> predicted = mode switch
            {
                1 => left,
                2 => Load(ref above, x),
                3 => Load(ref above, x + 1),
                4 => Load(ref above, x - 1),
                5 => Average(Average(left, Load(ref above, x + 1)), Load(ref above, x)),
                6 => Average(left, Load(ref above, x - 1)),
                7 => Average(left, Load(ref above, x)),
                8 => Average(Load(ref above, x - 1), Load(ref above, x)),
                9 => Average(Load(ref above, x), Load(ref above, x + 1)),
                10 => Average(Average(left, Load(ref above, x - 1)), Average(Load(ref above, x), Load(ref above, x + 1))),
                11 => Select(Load(ref above, x), left, Load(ref above, x - 1)),
                12 => AddSubtract(left, Load(ref above, x), Load(ref above, x - 1)),
                _ => AddSubtractHalf(Average(left, Load(ref above, x)), Load(ref above, x - 1)),
            };
            (Load(ref input, x) - predicted).AsUInt32().StoreUnsafe(ref target, (nuint)x);
        }

        return count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Load(ref uint pixels, int at) => Vector128.LoadUnsafe(ref Unsafe.Add(ref pixels, at)).AsByte();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Average(Vector128<byte> a, Vector128<byte> b) =>
        (((a ^ b) & Vector128.Create((byte)0xFE)).AsUInt16() >>> 1).AsByte() + (a & b);

    // The pixel of a or b that is nearer to a + b - c, a when they are as near.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Select(Vector128<byte> a, Vector128<byte> b, Vector128<byte> c)
    {
        Vector128<int> fromB = Distances(b, c),
            fromA = Distances(a, c);
        return Vector128.ConditionalSelect(Vector128.GreaterThan(fromB, fromA).AsByte(), b, a);
    }

    // The sum of the distances of the four components of each pixel.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Distances(Vector128<byte> a, Vector128<byte> b)
    {
        Vector128<byte> distance = Vector128.SubtractSaturate(a, b) | Vector128.SubtractSaturate(b, a);
        Vector128<short> pairs = ((distance.AsUInt16() & Vector128.Create((ushort)0xFF)) + (distance.AsUInt16() >>> 8)).AsInt16();
        return SimdOps.MultiplyAddAdjacent(pairs, Vector128<short>.One);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> AddSubtract(Vector128<byte> a, Vector128<byte> b, Vector128<byte> c) =>
        Vector128.Narrow(
            Clip(Vector128.WidenLower(a).AsInt16() + Vector128.WidenLower(b).AsInt16() - Vector128.WidenLower(c).AsInt16()),
            Clip(Vector128.WidenUpper(a).AsInt16() + Vector128.WidenUpper(b).AsInt16() - Vector128.WidenUpper(c).AsInt16())
        );

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> AddSubtractHalf(Vector128<byte> average, Vector128<byte> c)
    {
        return Vector128.Narrow(
            Half(Vector128.WidenLower(average).AsInt16(), Vector128.WidenLower(c).AsInt16()),
            Half(Vector128.WidenUpper(average).AsInt16(), Vector128.WidenUpper(c).AsInt16())
        );

        // The division rounds towards zero.
        static Vector128<ushort> Half(Vector128<short> a, Vector128<short> b)
        {
            Vector128<short> difference = a - b;
            return Clip(a + ((difference + (difference >>> 15)) >> 1));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Clip(Vector128<short> values) =>
        Vector128.Min(Vector128.Max(values, Vector128<short>.Zero), Vector128.Create((short)255)).AsUInt16();

    // Counts the first pixels, a multiple of eight, and gives their number.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int CountTransformedV128(ReadOnlySpan<uint> pixels, Multipliers m, bool red, Span<uint> histo)
    {
        int count = pixels.Length & ~7;
        ref uint from = ref MemoryMarshal.GetReference(pixels);
        ref uint counts = ref MemoryMarshal.GetReference(histo[..256]);
        Vector128<short> byGreen = Vector128.Create((short)(sbyte)(red ? m.GreenToRed : m.GreenToBlue)),
            byRed = Vector128.Create((short)(sbyte)m.RedToBlue);
        for (int x = 0; x < count; x += 8)
        {
            Vector128<uint> a = Vector128.LoadUnsafe(ref from, (nuint)x),
                b = Vector128.LoadUnsafe(ref from, (nuint)x + 4);
            Vector128<short> greenBlue = Vector128.Narrow(a, b).AsInt16(),
                alphaRed = Vector128.Narrow(a >>> 16, b >>> 16).AsInt16();
            Vector128<short> byGreenParts = ((greenBlue >> 8) * byGreen) >> 5;
            Vector128<short> result = red
                ? alphaRed - byGreenParts
                : greenBlue - byGreenParts - ((((alphaRed << 8) >> 8) * byRed) >> 5);
            ulong values = Vector128.Narrow(result, result).AsUInt64().ToScalar();
            for (int i = 0; i < 8; i++, values >>= 8)
                ++Unsafe.Add(ref counts, (int)(byte)values);
        }

        return count;
    }
}
