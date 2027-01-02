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
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void PredictRunV128(int mode, uint[] input, int at, uint[] output, int o, int width, int count)
    {
        int end = o + count;
        if (mode is 1 or 5 or 6 or 7 or (>= 10 and <= 13))
        {
            ReadOnlySpan<uint> pixels = input.AsSpan(at, count);
            switch (mode)
            {
                case 1:
                    SumV128(pixels, output, o);
                    break;
                case 5:
                    FromLeftV128<LeftTopRightTop>(pixels, output, o, width);
                    break;
                case 6:
                    FromLeftV128<LeftTopLeft>(pixels, output, o, width);
                    break;
                case 7:
                    FromLeftV128<LeftTop>(pixels, output, o, width);
                    break;
                case 10:
                    FromLeftV128<AllFour>(pixels, output, o, width);
                    break;
                case 11:
                    FromLeftV128<NearerOne>(pixels, output, o, width);
                    break;
                case 12:
                    FromLeftV128<Plane>(pixels, output, o, width);
                    break;
                default:
                    FromLeftV128<HalfPlane>(pixels, output, o, width);
                    break;
            }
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

    // Mode 1, where each pixel is the sum of all before it: four at a time.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void SumV128(ReadOnlySpan<uint> input, uint[] output, int o)
    {
        ref uint from = ref MemoryMarshal.GetReference(input);
        ref uint to = ref MemoryMarshal.GetReference(output.AsSpan(o, input.Length));
        uint left = output[o - 1];
        int x = 0;
        for (; x + 4 <= input.Length; x += 4)
        {
            Vector128<uint> sum = Vector128.LoadUnsafe(ref from, (nuint)x);
            sum = (sum.AsByte() + Vector128.Shuffle(sum, Vector128.Create(4u, 0, 1, 2)).AsByte()).AsUInt32();
            sum = (sum.AsByte() + Vector128.Shuffle(sum, Vector128.Create(4u, 4, 0, 1)).AsByte()).AsUInt32();
            sum = (sum.AsByte() + Vector128.Create(left).AsByte()).AsUInt32();
            sum.StoreUnsafe(ref to, (nuint)x);
            left = Unsafe.Add(ref to, x + 3);
        }

        for (; x < input.Length; x++)
            Unsafe.Add(ref to, x) = left = AddPixels(Unsafe.Add(ref from, x), left);
    }

    private interface IPredictor
    {
        static abstract Vector128<short> Predict(
            Vector128<short> left,
            Vector128<short> topLeft,
            Vector128<short> top,
            Vector128<short> topRight
        );
    }

    private readonly struct LeftTopRightTop : IPredictor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<short> Predict(
            Vector128<short> left,
            Vector128<short> topLeft,
            Vector128<short> top,
            Vector128<short> topRight
        ) => (((left + topRight) >> 1) + top) >> 1;
    }

    private readonly struct LeftTopLeft : IPredictor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<short> Predict(
            Vector128<short> left,
            Vector128<short> topLeft,
            Vector128<short> top,
            Vector128<short> topRight
        ) => (left + topLeft) >> 1;
    }

    private readonly struct LeftTop : IPredictor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<short> Predict(
            Vector128<short> left,
            Vector128<short> topLeft,
            Vector128<short> top,
            Vector128<short> topRight
        ) => (left + top) >> 1;
    }

    private readonly struct AllFour : IPredictor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<short> Predict(
            Vector128<short> left,
            Vector128<short> topLeft,
            Vector128<short> top,
            Vector128<short> topRight
        ) => (((left + topLeft) >> 1) + ((top + topRight) >> 1)) >> 1;
    }

    private readonly struct NearerOne : IPredictor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<short> Predict(
            Vector128<short> left,
            Vector128<short> topLeft,
            Vector128<short> top,
            Vector128<short> topRight
        ) => Nearer(left, top, topLeft);
    }

    private readonly struct Plane : IPredictor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<short> Predict(
            Vector128<short> left,
            Vector128<short> topLeft,
            Vector128<short> top,
            Vector128<short> topRight
        ) => Clamp(left + top - topLeft);
    }

    private readonly struct HalfPlane : IPredictor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<short> Predict(
            Vector128<short> left,
            Vector128<short> topLeft,
            Vector128<short> top,
            Vector128<short> topRight
        ) => Half((left + top) >> 1, topLeft);
    }

    // The modes that read the pixel before, one pixel at a time with a 16-bit lane for each component.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void FromLeftV128<TPredictor>(ReadOnlySpan<uint> input, uint[] output, int o, int width)
        where TPredictor : struct, IPredictor
    {
        Vector128<short> mask = Vector128.Create((short)0xff);
        ref uint from = ref MemoryMarshal.GetReference(input);
        ref uint above = ref MemoryMarshal.GetReference(output.AsSpan(o - width - 1, input.Length + 2));
        ref uint row = ref MemoryMarshal.GetReference(output.AsSpan(o, input.Length));
        Vector128<short> left = Widen(output[o - 1]),
            topLeft = Widen(above),
            top = Widen(Unsafe.Add(ref above, 1));
        for (int x = 0; x < input.Length; x++)
        {
            Vector128<short> topRight = Widen(Unsafe.Add(ref above, x + 2));
            left = (TPredictor.Predict(left, topLeft, top, topRight) + Widen(Unsafe.Add(ref from, x))) & mask;
            Unsafe.Add(ref row, x) = Vector128.Narrow(left, left).AsUInt32().ToScalar();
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

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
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

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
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
