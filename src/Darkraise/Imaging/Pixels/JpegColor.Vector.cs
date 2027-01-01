// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdcolor.c and src/jccolor.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Pixels;

// The 8-bit YCbCr conversions in 32-bit lanes: each table entry is computed as the multiply that built it, which no
// 8-bit value overflows, so the lanes equal the table lookups. A lane holds a whole pixel on its way into and out of
// the interleaved layout; the tail goes through the scalar path.
internal static partial class JpegColor
{
    private static readonly int CrToR = Fix(1.40200);
    private static readonly int CbToB = Fix(1.77200);
    private static readonly int CrToG = -Fix(0.71414);
    private static readonly int CbToG = -Fix(0.34414);
    private static readonly int RToY = Fix(0.29900);
    private static readonly int GToY = Fix(0.58700);
    private static readonly int BToY = Fix(0.11400);
    private static readonly int RToCb = -Fix(0.16874);
    private static readonly int GToCb = -Fix(0.33126);
    private static readonly int GToCr = -Fix(0.41869);
    private static readonly int BToCr = -Fix(0.08131);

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
        int col = 0;
        for (; col + 8 <= width; col += 8)
        {
            (Vector256<int> r, Vector256<int> g, Vector256<int> b) = YccToRgb(
                Load256(y, col),
                Load256(cb, col),
                Load256(cr, col)
            );
            Vector256<int> pixels = Pack(r, g, b, layout);
            if (pixel == 4)
            {
                pixels.AsByte().CopyTo(output.Slice(col * 4, 32));
            }
            else
            {
                StoreThree(pixels.GetLower(), output.Slice(col * 3, 12));
                StoreThree(pixels.GetUpper(), output.Slice((col * 3) + 12, 12));
            }
        }
        YCbCrToRgbCore(y[col..], cb[col..], cr[col..], output[(col * pixel)..], width - col, layout, Tables8);
    }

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
        int col = 0;
        for (; col + 4 <= width; col += 4)
        {
            (Vector128<int> r, Vector128<int> g, Vector128<int> b) = YccToRgb(
                Load128(y, col),
                Load128(cb, col),
                Load128(cr, col)
            );
            Vector128<int> pixels = Pack(r, g, b, layout);
            if (pixel == 4)
                pixels.AsByte().CopyTo(output.Slice(col * 4, 16));
            else
                StoreThree(pixels, output.Slice(col * 3, 12));
        }
        YCbCrToRgbCore(y[col..], cb[col..], cr[col..], output[(col * pixel)..], width - col, layout, Tables8);
    }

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
        int col = 0;
        // A step of three bytes a pixel reads four past its own.
        int readable = Math.Min(width, (rgb.Length - (pixel == 3 ? 4 : 0)) / pixel);
        for (; col + 16 <= readable; col += 16)
        {
            (Vector256<int> y0, Vector256<int> b0, Vector256<int> r0) = RgbToYcc(Load8(rgb[(col * pixel)..], pixel), layout);
            (Vector256<int> y1, Vector256<int> b1, Vector256<int> r1) = RgbToYcc(
                Load8(rgb[((col + 8) * pixel)..], pixel),
                layout
            );
            Store(y0, y1, y.Slice(col, 16));
            Store(b0, b1, cb.Slice(col, 16));
            Store(r0, r1, cr.Slice(col, 16));
        }
        RgbToYCbCrCore(rgb[(col * pixel)..], width - col, layout, y[col..], cb[col..], cr[col..], Tables8);
    }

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
        int col = 0;
        int readable = Math.Min(width, (rgb.Length - (pixel == 3 ? 4 : 0)) / pixel);
        for (; col + 8 <= readable; col += 8)
        {
            (Vector128<int> y0, Vector128<int> b0, Vector128<int> r0) = RgbToYcc(Load4(rgb[(col * pixel)..], pixel), layout);
            (Vector128<int> y1, Vector128<int> b1, Vector128<int> r1) = RgbToYcc(
                Load4(rgb[((col + 4) * pixel)..], pixel),
                layout
            );
            Store(y0, y1, y.Slice(col, 8));
            Store(b0, b1, cb.Slice(col, 8));
            Store(r0, r1, cr.Slice(col, 8));
        }
        RgbToYCbCrCore(rgb[(col * pixel)..], width - col, layout, y[col..], cb[col..], cr[col..], Tables8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector256<int>, Vector256<int>, Vector256<int>) YccToRgb(
        Vector256<int> y,
        Vector256<int> cb,
        Vector256<int> cr
    )
    {
        Vector256<int> center = Vector256.Create(128);
        Vector256<int> half = Vector256.Create(OneHalf);
        Vector256<int> blue = cb - center,
            red = cr - center;
        Vector256<int> r = y + (((red * CrToR) + half) >> ScaleBits);
        Vector256<int> g = y + (((blue * CbToG) + half + (red * CrToG)) >> ScaleBits);
        Vector256<int> b = y + (((blue * CbToB) + half) >> ScaleBits);
        Vector256<int> max = Vector256.Create(255);
        return (
            Vector256.Clamp(r, Vector256<int>.Zero, max),
            Vector256.Clamp(g, Vector256<int>.Zero, max),
            Vector256.Clamp(b, Vector256<int>.Zero, max)
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector128<int>, Vector128<int>, Vector128<int>) YccToRgb(
        Vector128<int> y,
        Vector128<int> cb,
        Vector128<int> cr
    )
    {
        Vector128<int> center = Vector128.Create(128);
        Vector128<int> half = Vector128.Create(OneHalf);
        Vector128<int> blue = cb - center,
            red = cr - center;
        Vector128<int> r = y + (((red * CrToR) + half) >> ScaleBits);
        Vector128<int> g = y + (((blue * CbToG) + half + (red * CrToG)) >> ScaleBits);
        Vector128<int> b = y + (((blue * CbToB) + half) >> ScaleBits);
        Vector128<int> max = Vector128.Create(255);
        return (
            Vector128.Clamp(r, Vector128<int>.Zero, max),
            Vector128.Clamp(g, Vector128<int>.Zero, max),
            Vector128.Clamp(b, Vector128<int>.Zero, max)
        );
    }

    // The products of 16 bits in pairs: red and blue lie 16 bits apart in a pixel. Green's share of the luma passes 16
    // bits and is even, so half of it is taken twice; the half of a chroma is a shift.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector256<int>, Vector256<int>, Vector256<int>) RgbToYcc(Vector256<int> pixels, RgbLayout layout)
    {
        bool redFirst = layout != RgbLayout.Bgra;
        Vector256<short> outer = (pixels & Vector256.Create(0x00FF00FF)).AsInt16();
        Vector256<short> green = ((pixels >>> 8) & Vector256.Create(0xFF)).AsInt16();
        Vector256<int> first = (pixels & Vector256.Create(0xFF)) << 15;
        Vector256<int> third = (pixels & Vector256.Create(0x00FF0000)) >>> 1;
        Vector256<int> chromaBias = Vector256.Create((128 << ScaleBits) + OneHalf - 1);
        Vector256<int> y =
            SimdOps.MultiplyAddAdjacent(outer, Pair256(redFirst ? RToY : BToY, redFirst ? BToY : RToY))
            + (SimdOps.MultiplyAddAdjacent(green, Pair256(GToY / 2, 0)) << 1)
            + Vector256.Create(OneHalf);
        Vector256<int> cb =
            SimdOps.MultiplyAddAdjacent(outer, Pair256(redFirst ? RToCb : 0, redFirst ? 0 : RToCb))
            + SimdOps.MultiplyAddAdjacent(green, Pair256(GToCb, 0))
            + (redFirst ? third : first)
            + chromaBias;
        Vector256<int> cr =
            SimdOps.MultiplyAddAdjacent(outer, Pair256(redFirst ? 0 : BToCr, redFirst ? BToCr : 0))
            + SimdOps.MultiplyAddAdjacent(green, Pair256(GToCr, 0))
            + (redFirst ? first : third)
            + chromaBias;
        return (y >> ScaleBits, cb >> ScaleBits, cr >> ScaleBits);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> Pair256(int low, int high) => Vector256.Create((low & 0xFFFF) | (high << 16)).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector128<int>, Vector128<int>, Vector128<int>) RgbToYcc(Vector128<int> pixels, RgbLayout layout)
    {
        bool redFirst = layout != RgbLayout.Bgra;
        Vector128<short> outer = (pixels & Vector128.Create(0x00FF00FF)).AsInt16();
        Vector128<short> green = ((pixels >>> 8) & Vector128.Create(0xFF)).AsInt16();
        Vector128<int> first = (pixels & Vector128.Create(0xFF)) << 15;
        Vector128<int> third = (pixels & Vector128.Create(0x00FF0000)) >>> 1;
        Vector128<int> chromaBias = Vector128.Create((128 << ScaleBits) + OneHalf - 1);
        Vector128<int> y =
            SimdOps.MultiplyAddAdjacent(outer, Pair128(redFirst ? RToY : BToY, redFirst ? BToY : RToY))
            + (SimdOps.MultiplyAddAdjacent(green, Pair128(GToY / 2, 0)) << 1)
            + Vector128.Create(OneHalf);
        Vector128<int> cb =
            SimdOps.MultiplyAddAdjacent(outer, Pair128(redFirst ? RToCb : 0, redFirst ? 0 : RToCb))
            + SimdOps.MultiplyAddAdjacent(green, Pair128(GToCb, 0))
            + (redFirst ? third : first)
            + chromaBias;
        Vector128<int> cr =
            SimdOps.MultiplyAddAdjacent(outer, Pair128(redFirst ? 0 : BToCr, redFirst ? BToCr : 0))
            + SimdOps.MultiplyAddAdjacent(green, Pair128(GToCr, 0))
            + (redFirst ? first : third)
            + chromaBias;
        return (y >> ScaleBits, cb >> ScaleBits, cr >> ScaleBits);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Pair128(int low, int high) => Vector128.Create((low & 0xFFFF) | (high << 16)).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> Load256(ReadOnlySpan<byte> samples, int start)
    {
        Vector128<byte> eight = Vector128
            .CreateScalarUnsafe(BinaryPrimitives.ReadUInt64LittleEndian(samples.Slice(start, 8)))
            .AsByte();
        return Vector256.WidenLower(Vector128.WidenLower(eight).ToVector256Unsafe()).AsInt32();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Load128(ReadOnlySpan<byte> samples, int start)
    {
        Vector128<byte> four = Vector128
            .CreateScalarUnsafe(BinaryPrimitives.ReadUInt32LittleEndian(samples.Slice(start, 4)))
            .AsByte();
        return Vector128.WidenLower(Vector128.WidenLower(four)).AsInt32();
    }

    // Eight pixels, a lane for each, its bytes from the lowest up.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> Load8(ReadOnlySpan<byte> rgb, int pixel) =>
        pixel == 4
            ? Vector256.Create<byte>(rgb[..32]).AsInt32()
            : Vector256.Create(SpreadThree(rgb[..16]), SpreadThree(rgb.Slice(12, 16)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Load4(ReadOnlySpan<byte> rgb, int pixel) =>
        pixel == 4 ? Vector128.Create<byte>(rgb[..16]).AsInt32() : SpreadThree(rgb[..16]);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> SpreadThree(ReadOnlySpan<byte> rgb) =>
        Vector128
            .Shuffle(
                Vector128.Create<byte>(rgb),
                Vector128.Create((byte)0, 1, 2, 255, 3, 4, 5, 255, 6, 7, 8, 255, 9, 10, 11, 255)
            )
            .AsInt32();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreThree(Vector128<int> pixels, Span<byte> destination)
    {
        Vector128<byte> packed = Vector128.Shuffle(
            pixels.AsByte(),
            Vector128.Create((byte)0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14, 255, 255, 255, 255)
        );
        BinaryPrimitives.WriteUInt64LittleEndian(destination, packed.AsUInt64()[0]);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[8..], packed.AsUInt32()[2]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store(Vector256<int> first, Vector256<int> second, Span<byte> destination)
    {
        Vector256<ushort> words = Vector256.Narrow(first.AsUInt32(), second.AsUInt32());
        Vector128.Narrow(words.GetLower(), words.GetUpper()).CopyTo(destination);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store(Vector128<int> first, Vector128<int> second, Span<byte> destination)
    {
        Vector128<ushort> words = Vector128.Narrow(first.AsUInt32(), second.AsUInt32());
        Vector128.Narrow(words, words).GetLower().CopyTo(destination);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> Pack(Vector256<int> red, Vector256<int> green, Vector256<int> blue, RgbLayout layout)
    {
        (int r, int g, int b, int a) = Offsets(layout);
        Vector256<int> pixels = (red << (8 * r)) | (green << (8 * g)) | (blue << (8 * b));
        return a >= 0 ? pixels | Vector256.Create(0xFF << (8 * a)) : pixels;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Pack(Vector128<int> red, Vector128<int> green, Vector128<int> blue, RgbLayout layout)
    {
        (int r, int g, int b, int a) = Offsets(layout);
        Vector128<int> pixels = (red << (8 * r)) | (green << (8 * g)) | (blue << (8 * b));
        return a >= 0 ? pixels | Vector128.Create(0xFF << (8 * a)) : pixels;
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
