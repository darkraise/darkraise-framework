// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdcolor.c and src/jccolor.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Pixels;

// The 8-bit YCbCr conversions: each table entry is computed as the multiply that built it, which the lanes hold exactly, so
// that they equal the table lookups. To RGB a lane has 16 bits, a sample; from it 32, a whole pixel. The tail goes through
// the scalar path.
internal static partial class JpegColor
{
    // FIX of each factor: its 65536-fold, rounded.
    private const int CrToR = 91881;
    private const int CbToB = 116130;
    private const int CrToG = -46802;
    private const int CbToG = -22554;
    private const int RToY = 19595;
    private const int GToY = 38470;
    private const int BToY = 7471;
    private const int RToCb = -11059;
    private const int GToCb = -21709;
    private const int GToCr = -27439;
    private const int BToCr = -5329;

    private static ReadOnlySpan<byte> Spread => [0, 1, 2, 255, 3, 4, 5, 255, 6, 7, 8, 255, 9, 10, 11, 255];

    private static ReadOnlySpan<byte> Three => [0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14, 255, 255, 255, 255];

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void YCbCrToRgbV256(
        ReadOnlySpan<byte> y,
        ReadOnlySpan<byte> cb,
        ReadOnlySpan<byte> cr,
        Span<byte> output,
        int width,
        RgbLayout layout
    )
    {
        int pixel = CheckYCbCrToRgb(y.Length, cb.Length, cr.Length, output.Length, width, layout);
        bool redFirst = layout != RgbLayout.Bgra;
        int col = 0;
        // A step of three bytes a pixel writes four past its own.
        int writable = Math.Min(width, (output.Length - (pixel == 3 ? 4 : 0)) / pixel);
        for (; col + 16 <= writable; col += 16)
        {
            Vector256<short> luma = Widen256(ref MemoryMarshal.GetReference(y), col),
                blue = Widen256(ref MemoryMarshal.GetReference(cb), col) - Vector256.Create((short)128),
                red = Widen256(ref MemoryMarshal.GetReference(cr), col) - Vector256.Create((short)128);

            // What is left of a factor once whole multiples are taken off fits a product of 16 bits. The double of a chroma
            // leaves a bit more of the product, by which it is rounded.
            Vector256<short> r = luma + red + Half(SimdOps.MultiplyHigh(red + red, Vector256.Create((short)(CrToR - 65536))));
            Vector256<short> b =
                luma + blue + blue + Half(SimdOps.MultiplyHigh(blue + blue, Vector256.Create((short)(CbToB - 131072))));
            Vector256<short> weights = Vector256.Create((CbToG & 0xFFFF) | ((CrToG + 65536) << 16)).AsInt16();
            Vector256<int> round = Vector256.Create(OneHalf);
            Vector256<int> low = (SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(blue, red), weights) + round) >> ScaleBits,
                high = (SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(blue, red), weights) + round) >> ScaleBits;
            Vector256<short> g = luma - red + SimdOps.NarrowHalves(low, high);

            Vector256<ushort> outer = Bytes(redFirst ? r : b),
                middle = Bytes(g),
                third = Bytes(redFirst ? b : r);
            Vector256<short> first = (outer | (middle << 8)).AsInt16(),
                last = (third | Vector256.Create((ushort)0xFF00)).AsInt16();
            Vector256<byte> pixels = SimdOps.ZipLower(first, last).AsByte(),
                after = SimdOps.ZipUpper(first, last).AsByte();
            ref byte to = ref Unsafe.Add(ref MemoryMarshal.GetReference(output), col * pixel);
            if (pixel == 4)
            {
                Vector256.Create(pixels.GetLower(), after.GetLower()).StoreUnsafe(ref to);
                Vector256.Create(pixels.GetUpper(), after.GetUpper()).StoreUnsafe(ref to, 32);
                continue;
            }
            Vector256<byte> three = Vector256.Create(Vector128.Create(Three), Vector128.Create(Three));
            pixels = SimdOps.Shuffle(pixels, three);
            after = SimdOps.Shuffle(after, three);
            pixels.GetLower().StoreUnsafe(ref to);
            after.GetLower().StoreUnsafe(ref to, 12);
            pixels.GetUpper().StoreUnsafe(ref to, 24);
            after.GetUpper().StoreUnsafe(ref to, 36);
        }
        YCbCrToRgbCore(y[col..], cb[col..], cr[col..], output[(col * pixel)..], width - col, layout, Tables8);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void YCbCrToRgbV128(
        ReadOnlySpan<byte> y,
        ReadOnlySpan<byte> cb,
        ReadOnlySpan<byte> cr,
        Span<byte> output,
        int width,
        RgbLayout layout
    )
    {
        int pixel = CheckYCbCrToRgb(y.Length, cb.Length, cr.Length, output.Length, width, layout);
        bool redFirst = layout != RgbLayout.Bgra;
        int col = 0;
        // A step of three bytes a pixel writes four past its own.
        int writable = Math.Min(width, (output.Length - (pixel == 3 ? 4 : 0)) / pixel);
        for (; col + 8 <= writable; col += 8)
        {
            Vector128<short> luma = Widen128(ref MemoryMarshal.GetReference(y), col),
                blue = Widen128(ref MemoryMarshal.GetReference(cb), col) - Vector128.Create((short)128),
                red = Widen128(ref MemoryMarshal.GetReference(cr), col) - Vector128.Create((short)128);

            // What is left of a factor once whole multiples are taken off fits a product of 16 bits. The double of a chroma
            // leaves a bit more of the product, by which it is rounded.
            Vector128<short> r = luma + red + Half(SimdOps.MultiplyHigh(red + red, Vector128.Create((short)(CrToR - 65536))));
            Vector128<short> b =
                luma + blue + blue + Half(SimdOps.MultiplyHigh(blue + blue, Vector128.Create((short)(CbToB - 131072))));
            Vector128<short> weights = Vector128.Create((CbToG & 0xFFFF) | ((CrToG + 65536) << 16)).AsInt16();
            Vector128<int> round = Vector128.Create(OneHalf);
            Vector128<int> low = (SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(blue, red), weights) + round) >> ScaleBits,
                high = (SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(blue, red), weights) + round) >> ScaleBits;
            Vector128<short> g = luma - red + Vector128.NarrowWithSaturation(low, high);

            Vector128<ushort> outer = Bytes(redFirst ? r : b),
                middle = Bytes(g),
                third = Bytes(redFirst ? b : r);
            Vector128<short> first = (outer | (middle << 8)).AsInt16(),
                last = (third | Vector128.Create((ushort)0xFF00)).AsInt16();
            Vector128<byte> pixels = SimdOps.ZipLower(first, last).AsByte(),
                after = SimdOps.ZipUpper(first, last).AsByte();
            ref byte to = ref Unsafe.Add(ref MemoryMarshal.GetReference(output), col * pixel);
            if (pixel == 4)
            {
                pixels.StoreUnsafe(ref to);
                after.StoreUnsafe(ref to, 16);
                continue;
            }
            Vector128<byte> three = Vector128.Create(Three);
            SimdOps.Shuffle(pixels, three).StoreUnsafe(ref to);
            SimdOps.Shuffle(after, three).StoreUnsafe(ref to, 12);
        }
        YCbCrToRgbCore(y[col..], cb[col..], cr[col..], output[(col * pixel)..], width - col, layout, Tables8);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void RgbToYCbCrV256(
        ReadOnlySpan<byte> rgb,
        int width,
        RgbLayout layout,
        Span<byte> y,
        Span<byte> cb,
        Span<byte> cr
    )
    {
        int pixel = CheckRgbToYCbCr(rgb.Length, width, layout, y.Length, cb.Length, cr.Length);
        bool redFirst = layout != RgbLayout.Bgra;
        Vector256<short> lumaOuter = Pair256(redFirst ? RToY : BToY, redFirst ? BToY : RToY),
            blueOuter = Pair256(redFirst ? -RToCb : -OneHalf, redFirst ? -OneHalf : -RToCb),
            redOuter = Pair256(redFirst ? -OneHalf : -BToCr, redFirst ? -BToCr : -OneHalf);
        int col = 0;
        // A step of three bytes a pixel reads four past its own.
        int readable = Math.Min(width, (rgb.Length - (pixel == 3 ? 4 : 0)) / pixel);
        for (; col + 16 <= readable; col += 16)
        {
            ref byte from = ref Unsafe.Add(ref MemoryMarshal.GetReference(rgb), col * pixel);
            Vector256<byte> first = Load256(ref from, pixel),
                second = Load256(ref Unsafe.Add(ref from, 8 * pixel), pixel);
            Vector256<short> outer = (first.AsInt32() & Vector256.Create(0x00FF00FF)).AsInt16(),
                outer2 = (second.AsInt32() & Vector256.Create(0x00FF00FF)).AsInt16(),
                green = Greens(first),
                green2 = Greens(second);
            Store256(Luma(outer, green, lumaOuter), Luma(outer2, green2, lumaOuter), y, col);
            Store256(Chroma(outer, green, blueOuter, -GToCb), Chroma(outer2, green2, blueOuter, -GToCb), cb, col);
            Store256(Chroma(outer, green, redOuter, -GToCr), Chroma(outer2, green2, redOuter, -GToCr), cr, col);
        }
        RgbToYCbCrCore(rgb[(col * pixel)..], width - col, layout, y[col..], cb[col..], cr[col..], Tables8);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void RgbToYCbCrV128(
        ReadOnlySpan<byte> rgb,
        int width,
        RgbLayout layout,
        Span<byte> y,
        Span<byte> cb,
        Span<byte> cr
    )
    {
        int pixel = CheckRgbToYCbCr(rgb.Length, width, layout, y.Length, cb.Length, cr.Length);
        bool redFirst = layout != RgbLayout.Bgra;
        Vector128<short> lumaOuter = Pair128(redFirst ? RToY : BToY, redFirst ? BToY : RToY),
            blueOuter = Pair128(redFirst ? -RToCb : -OneHalf, redFirst ? -OneHalf : -RToCb),
            redOuter = Pair128(redFirst ? -OneHalf : -BToCr, redFirst ? -BToCr : -OneHalf);
        int col = 0;
        // A step of three bytes a pixel reads four past its own.
        int readable = Math.Min(width, (rgb.Length - (pixel == 3 ? 4 : 0)) / pixel);
        for (; col + 8 <= readable; col += 8)
        {
            ref byte from = ref Unsafe.Add(ref MemoryMarshal.GetReference(rgb), col * pixel);
            Vector128<byte> first = Load128(ref from, pixel),
                second = Load128(ref Unsafe.Add(ref from, 4 * pixel), pixel);
            Vector128<short> outer = (first.AsInt32() & Vector128.Create(0x00FF00FF)).AsInt16(),
                outer2 = (second.AsInt32() & Vector128.Create(0x00FF00FF)).AsInt16(),
                green = Greens(first),
                green2 = Greens(second);
            Store128(Luma(outer, green, lumaOuter), Luma(outer2, green2, lumaOuter), y, col);
            Store128(Chroma(outer, green, blueOuter, -GToCb), Chroma(outer2, green2, blueOuter, -GToCb), cb, col);
            Store128(Chroma(outer, green, redOuter, -GToCr), Chroma(outer2, green2, redOuter, -GToCr), cr, col);
        }
        RgbToYCbCrCore(rgb[(col * pixel)..], width - col, layout, y[col..], cb[col..], cr[col..], Tables8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> Widen256(ref byte samples, int start) =>
        Vector256.WidenLower(Vector128.LoadUnsafe(ref samples, (nuint)start).ToVector256Unsafe()).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> Half(Vector256<short> value) => (value + Vector256<short>.One) >> 1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ushort> Bytes(Vector256<short> value) =>
        Vector256.Min(Vector256.Max(value, Vector256<short>.Zero), Vector256.Create((short)255)).AsUInt16();

    // Green's share of the luma passes 16 bits and is even, so half of it is taken of each of a pair.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> Greens(Vector256<byte> pixels)
    {
        Vector256<int> green = (pixels.AsInt32() >>> 8) & Vector256.Create(0xFF);
        return (green | (green << 16)).AsInt16();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> Luma(Vector256<short> outer, Vector256<short> green, Vector256<short> weights) =>
        (
            SimdOps.MultiplyAddAdjacent(outer, weights)
            + SimdOps.MultiplyAddAdjacent(green, Vector256.Create((short)(GToY / 2)))
            + Vector256.Create(OneHalf)
        ) >> ScaleBits;

    // The weights are negated: a half fits 16 bits only below zero.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> Chroma(
        Vector256<short> outer,
        Vector256<short> green,
        Vector256<short> weights,
        [ConstantExpected] int greenWeight
    ) =>
        (
            Vector256.Create((128 << ScaleBits) + OneHalf - 1)
            - SimdOps.MultiplyAddAdjacent(outer, weights)
            - SimdOps.MultiplyAddAdjacent(green, Vector256.Create(greenWeight).AsInt16())
        ) >> ScaleBits;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> Pair256(int low, int high) => Vector256.Create((low & 0xFFFF) | (high << 16)).AsInt16();

    // Eight pixels, a lane for each, its bytes from the lowest up.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<byte> Load256(ref byte rgb, int pixel) =>
        pixel == 4
            ? Vector256.LoadUnsafe(ref rgb)
            : SimdOps.Shuffle(
                Vector256.Create(Vector128.LoadUnsafe(ref rgb), Vector128.LoadUnsafe(ref rgb, 12)),
                Vector256.Create(Vector128.Create(Spread), Vector128.Create(Spread))
            );

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store256(Vector256<int> first, Vector256<int> second, Span<byte> destination, int start)
    {
        Vector256<ushort> words = Vector256.Narrow(first.AsUInt32(), second.AsUInt32());
        Vector128
            .Narrow(words.GetLower(), words.GetUpper())
            .StoreUnsafe(ref MemoryMarshal.GetReference(destination), (nuint)start);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Widen128(ref byte samples, int start) =>
        Vector128
            .WidenLower(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref samples, start))).AsByte())
            .AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Half(Vector128<short> value) => (value + Vector128<short>.One) >> 1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Bytes(Vector128<short> value) =>
        Vector128.Min(Vector128.Max(value, Vector128<short>.Zero), Vector128.Create((short)255)).AsUInt16();

    // Green's share of the luma passes 16 bits and is even, so half of it is taken of each of a pair.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Greens(Vector128<byte> pixels)
    {
        Vector128<int> green = (pixels.AsInt32() >>> 8) & Vector128.Create(0xFF);
        return (green | (green << 16)).AsInt16();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Luma(Vector128<short> outer, Vector128<short> green, Vector128<short> weights) =>
        (
            SimdOps.MultiplyAddAdjacent(outer, weights)
            + SimdOps.MultiplyAddAdjacent(green, Vector128.Create((short)(GToY / 2)))
            + Vector128.Create(OneHalf)
        ) >> ScaleBits;

    // The weights are negated: a half fits 16 bits only below zero.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Chroma(
        Vector128<short> outer,
        Vector128<short> green,
        Vector128<short> weights,
        [ConstantExpected] int greenWeight
    ) =>
        (
            Vector128.Create((128 << ScaleBits) + OneHalf - 1)
            - SimdOps.MultiplyAddAdjacent(outer, weights)
            - SimdOps.MultiplyAddAdjacent(green, Vector128.Create(greenWeight).AsInt16())
        ) >> ScaleBits;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Pair128(int low, int high) => Vector128.Create((low & 0xFFFF) | (high << 16)).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Load128(ref byte rgb, int pixel) =>
        pixel == 4 ? Vector128.LoadUnsafe(ref rgb) : SimdOps.Shuffle(Vector128.LoadUnsafe(ref rgb), Vector128.Create(Spread));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store128(Vector128<int> first, Vector128<int> second, Span<byte> destination, int start)
    {
        Vector128<ushort> words = Vector128.Narrow(first.AsUInt32(), second.AsUInt32());
        Unsafe.WriteUnaligned(
            ref Unsafe.Add(ref MemoryMarshal.GetReference(destination), start),
            Vector128.Narrow(words, words).AsUInt64().ToScalar()
        );
    }

    private static int CheckYCbCrToRgb(int y, int cb, int cr, int output, int width, RgbLayout layout)
    {
        int pixel = PixelSize(layout);
        CheckWidth(width);
        CheckLength(y, width, nameof(y));
        CheckLength(cb, width, nameof(cb));
        CheckLength(cr, width, nameof(cr));
        CheckLength(output, width * pixel, nameof(output));
        return pixel;
    }

    private static int CheckRgbToYCbCr(int rgb, int width, RgbLayout layout, int y, int cb, int cr)
    {
        int pixel = PixelSize(layout);
        CheckWidth(width);
        CheckLength(rgb, width * pixel, nameof(rgb));
        CheckLength(y, width, nameof(y));
        CheckLength(cb, width, nameof(cb));
        CheckLength(cr, width, nameof(cr));
        return pixel;
    }
}
