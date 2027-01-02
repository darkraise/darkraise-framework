// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dsp/lossless.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.WebP;

// The inverse transforms in 128-bit lanes, each equal to its scalar twin.
internal static partial class Vp8LTransforms
{
    internal static void PredictRunV128(int mode, uint[] input, int at, uint[] output, int o, int width, int count)
    {
        int end = o + count;
        if (mode is 1 or 5 or 6 or 7 or (>= 10 and <= 13))
        {
            FromLeftV128(mode, input.AsSpan(at, count), output, o, width);
            return;
        }

        // These modes read the row above alone.
        for (; o + 4 <= end; o += 4, at += 4)
        {
            int top = o - width;
            Vector128<byte> predicted = mode switch
            {
                2 => LoadPixels(output, top),
                3 => LoadPixels(output, top + 1),
                4 => LoadPixels(output, top - 1),
                8 => Average(LoadPixels(output, top - 1), LoadPixels(output, top)),
                9 => Average(LoadPixels(output, top), LoadPixels(output, top + 1)),
                _ => Vector128.Create(ArgbBlack).AsByte(),
            };
            (LoadPixels(input, at) + predicted).AsUInt32().CopyTo(output, o);
        }
        PredictRunScalar(mode, input, at, output, o, width, end - o);
    }

    // The modes that read the pixel before, one pixel at a time with a 16-bit lane for each component.
    private static void FromLeftV128(int mode, ReadOnlySpan<uint> input, uint[] output, int o, int width)
    {
        Vector128<short> mask = Vector128.Create((short)0xff);
        ReadOnlySpan<uint> above = output.AsSpan(o - width - 1, input.Length + 2);
        Span<uint> row = output.AsSpan(o, input.Length);
        Vector128<short> left = Widen(output[o - 1]),
            topLeft = Widen(above[0]),
            top = Widen(above[1]);
        for (int x = 0; x < row.Length; x++)
        {
            Vector128<short> topRight = Widen(above[x + 2]);
            Vector128<short> predicted = mode switch
            {
                1 => left,
                5 => (((left + topRight) >> 1) + top) >> 1,
                6 => (left + topLeft) >> 1,
                7 => (left + top) >> 1,
                10 => (((left + topLeft) >> 1) + ((top + topRight) >> 1)) >> 1,
                11 => Nearer(left, top, topLeft),
                12 => Clamp(left + top - topLeft),
                _ => Half((left + top) >> 1, topLeft),
            };
            left = (predicted + Widen(input[x])) & mask;
            row[x] = Vector128.Narrow(left, left).AsUInt32().ToScalar();
            topLeft = top;
            top = topRight;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> LoadPixels(uint[] pixels, int at) => Vector128.Create(pixels.AsSpan(at, 4)).AsByte();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Widen(uint pixel) => Vector128.WidenLower(Vector128.CreateScalar(pixel).AsByte()).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Clamp(Vector128<short> values) =>
        Vector128.Min(Vector128.Max(values, Vector128<short>.Zero), Vector128.Create((short)255));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Average(Vector128<byte> a, Vector128<byte> b) =>
        (((a ^ b) & Vector128.Create((byte)0xfe)).AsUInt32() >>> 1).AsByte() + (a & b);

    // ClampedAddSubtractHalf, whose division rounds towards zero.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Half(Vector128<short> average, Vector128<short> topLeft)
    {
        Vector128<short> difference = average - topLeft;
        return Clamp(average + ((difference + (difference >>> 15)) >> 1));
    }

    // Select: the left pixel where the sum of its distances from the top-left one is over the top pixel's.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Nearer(Vector128<short> left, Vector128<short> top, Vector128<short> topLeft)
    {
        Vector128<int> sums = SimdOps.MultiplyAddAdjacent(
            Vector128.Abs(left - topLeft) - Vector128.Abs(top - topLeft),
            Vector128<short>.One
        );
        return sums.ToScalar() + sums.GetElement(1) <= 0 ? top : left;
    }

    internal static void AddGreenToBlueAndRedV128(uint[] input, int inOffset, int pixels, uint[] output, int outOffset)
    {
        int i = 0;
        for (; i + 4 <= pixels; i += 4)
        {
            Vector128<uint> argb = Vector128.Create(input.AsSpan(inOffset + i, 4));
            Vector128<uint> green = (argb >>> 8) & Vector128.Create(0xffu);
            (argb.AsByte() + (green | (green << 16)).AsByte()).AsUInt32().CopyTo(output, outOffset + i);
        }
        AddGreenToBlueAndRedScalar(input, inOffset + i, pixels - i, output, outOffset + i);
    }

    internal static void ColorRunV128(uint code, uint[] input, int at, uint[] output, int o, int count)
    {
        Vector128<short> greenToRed = Vector128.Create((sbyte)code & 0xffff).AsInt16(),
            greenToBlue = Vector128.Create((sbyte)(code >> 8) & 0xffff).AsInt16(),
            redToBlue = Vector128.Create((sbyte)(code >> 16) & 0xffff).AsInt16();
        Vector128<int> low = Vector128.Create(0xff);
        int x = 0;
        for (; x + 4 <= count; x += 4)
        {
            Vector128<int> argb = Vector128.Create(input.AsSpan(at + x, 4)).AsInt32();
            Vector128<short> green = ((argb << 16) >> 24).AsInt16();
            Vector128<int> red = (argb >>> 16) + (SimdOps.MultiplyAddAdjacent(green, greenToRed) >> 5);
            Vector128<int> blue =
                argb
                + (SimdOps.MultiplyAddAdjacent(green, greenToBlue) >> 5)
                + (SimdOps.MultiplyAddAdjacent(((red << 24) >> 24).AsInt16(), redToBlue) >> 5);
            Vector128<int> result = (argb & Vector128.Create(unchecked((int)0xff00ff00))) | ((red & low) << 16) | (blue & low);
            result.AsUInt32().CopyTo(output, o + x);
        }
        ColorRunScalar(code, input, at + x, output, o + x, count - x);
    }
}
