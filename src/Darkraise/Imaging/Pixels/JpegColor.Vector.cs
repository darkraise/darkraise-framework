// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdcolor.c and src/jccolor.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Pixels;

// The 8-bit YCbCr conversions in 32-bit lanes, 16 pixels a step: each table entry is computed as the multiply that
// built it, which no 8-bit value overflows, so the lanes equal the table lookups. Pixels are packed into and out of
// the interleaved layout through 32-bit staging rows; the tail goes through the scalar path.
internal static partial class JpegColor
{
    private const int Step = 16;

    private static readonly int CrToR = Fix(1.40200);
    private static readonly int CbToB = Fix(1.77200);
    private static readonly int CrToG = -Fix(0.71414);
    private static readonly int CbToG = -Fix(0.34414);
    private static readonly int RToY = Fix(0.29900);
    private static readonly int GToY = Fix(0.58700);
    private static readonly int BToY = Fix(0.11400);
    private static readonly int RToCb = -Fix(0.16874);
    private static readonly int GToCb = -Fix(0.33126);
    private static readonly int Half = Fix(0.50000);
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
        Span<int> red = stackalloc int[Step],
            green = stackalloc int[Step],
            blue = stackalloc int[Step];
        int col = 0;
        for (; col + Step <= width; col += Step)
        {
            for (int half = 0; half < Step; half += 8)
            {
                (Vector256<int> r, Vector256<int> g, Vector256<int> b) = YccToRgb(
                    Load256(y, col + half),
                    Load256(cb, col + half),
                    Load256(cr, col + half)
                );
                r.CopyTo(red[half..]);
                g.CopyTo(green[half..]);
                b.CopyTo(blue[half..]);
            }
            Pack(red, green, blue, output[(col * pixel)..], layout);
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
        Span<int> red = stackalloc int[Step],
            green = stackalloc int[Step],
            blue = stackalloc int[Step];
        int col = 0;
        for (; col + Step <= width; col += Step)
        {
            for (int quarter = 0; quarter < Step; quarter += 4)
            {
                (Vector128<int> r, Vector128<int> g, Vector128<int> b) = YccToRgb(
                    Load128(y, col + quarter),
                    Load128(cb, col + quarter),
                    Load128(cr, col + quarter)
                );
                r.CopyTo(red[quarter..]);
                g.CopyTo(green[quarter..]);
                b.CopyTo(blue[quarter..]);
            }
            Pack(red, green, blue, output[(col * pixel)..], layout);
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
        Span<int> red = stackalloc int[Step],
            green = stackalloc int[Step],
            blue = stackalloc int[Step];
        int col = 0;
        for (; col + Step <= width; col += Step)
        {
            Unpack(rgb[(col * pixel)..], layout, red, green, blue);
            for (int half = 0; half < Step; half += 8)
            {
                (Vector256<int> luma, Vector256<int> b, Vector256<int> r) = RgbToYcc(
                    Vector256.Create<int>(red.Slice(half, 8)),
                    Vector256.Create<int>(green.Slice(half, 8)),
                    Vector256.Create<int>(blue.Slice(half, 8))
                );
                Store(luma, y.Slice(col + half, 8));
                Store(b, cb.Slice(col + half, 8));
                Store(r, cr.Slice(col + half, 8));
            }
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
        Span<int> red = stackalloc int[Step],
            green = stackalloc int[Step],
            blue = stackalloc int[Step];
        int col = 0;
        for (; col + Step <= width; col += Step)
        {
            Unpack(rgb[(col * pixel)..], layout, red, green, blue);
            for (int quarter = 0; quarter < Step; quarter += 4)
            {
                (Vector128<int> luma, Vector128<int> b, Vector128<int> r) = RgbToYcc(
                    Vector128.Create<int>(red.Slice(quarter, 4)),
                    Vector128.Create<int>(green.Slice(quarter, 4)),
                    Vector128.Create<int>(blue.Slice(quarter, 4))
                );
                Store(luma, y.Slice(col + quarter, 4));
                Store(b, cb.Slice(col + quarter, 4));
                Store(r, cr.Slice(col + quarter, 4));
            }
        }
        RgbToYCbCrCore(rgb[(col * pixel)..], width - col, layout, y[col..], cb[col..], cr[col..], Tables8);
    }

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

    private static (Vector256<int>, Vector256<int>, Vector256<int>) RgbToYcc(Vector256<int> r, Vector256<int> g, Vector256<int> b)
    {
        Vector256<int> chromaBias = Vector256.Create((128 << ScaleBits) + OneHalf - 1);
        Vector256<int> y = ((r * RToY) + (g * GToY) + (b * BToY) + Vector256.Create(OneHalf)) >> ScaleBits;
        Vector256<int> cb = ((r * RToCb) + (g * GToCb) + (b * Half) + chromaBias) >> ScaleBits;
        Vector256<int> cr = ((r * Half) + (g * GToCr) + (b * BToCr) + chromaBias) >> ScaleBits;
        return (y, cb, cr);
    }

    private static (Vector128<int>, Vector128<int>, Vector128<int>) RgbToYcc(Vector128<int> r, Vector128<int> g, Vector128<int> b)
    {
        Vector128<int> chromaBias = Vector128.Create((128 << ScaleBits) + OneHalf - 1);
        Vector128<int> y = ((r * RToY) + (g * GToY) + (b * BToY) + Vector128.Create(OneHalf)) >> ScaleBits;
        Vector128<int> cb = ((r * RToCb) + (g * GToCb) + (b * Half) + chromaBias) >> ScaleBits;
        Vector128<int> cr = ((r * Half) + (g * GToCr) + (b * BToCr) + chromaBias) >> ScaleBits;
        return (y, cb, cr);
    }

    private static Vector256<int> Load256(ReadOnlySpan<byte> samples, int start)
    {
        Span<int> eight = stackalloc int[8];
        for (int i = 0; i < 8; i++)
            eight[i] = samples[start + i];
        return Vector256.Create<int>(eight);
    }

    private static Vector128<int> Load128(ReadOnlySpan<byte> samples, int start)
    {
        Span<int> four = stackalloc int[4];
        for (int i = 0; i < 4; i++)
            four[i] = samples[start + i];
        return Vector128.Create<int>(four);
    }

    private static void Store(Vector256<int> values, Span<byte> destination)
    {
        for (int i = 0; i < 8; i++)
            destination[i] = (byte)values[i];
    }

    private static void Store(Vector128<int> values, Span<byte> destination)
    {
        for (int i = 0; i < 4; i++)
            destination[i] = (byte)values[i];
    }

    private static void Pack(
        ReadOnlySpan<int> red,
        ReadOnlySpan<int> green,
        ReadOnlySpan<int> blue,
        Span<byte> output,
        RgbLayout layout
    )
    {
        int pixel = PixelSize(layout);
        (int r, int g, int b, int a) = Offsets(layout);
        for (int i = 0, o = 0; i < Step; i++, o += pixel)
        {
            output[o + r] = (byte)red[i];
            output[o + g] = (byte)green[i];
            output[o + b] = (byte)blue[i];
            if (a >= 0)
                output[o + a] = 255;
        }
    }

    private static void Unpack(ReadOnlySpan<byte> rgb, RgbLayout layout, Span<int> red, Span<int> green, Span<int> blue)
    {
        int pixel = PixelSize(layout);
        (int r, int g, int b, _) = Offsets(layout);
        for (int i = 0, o = 0; i < Step; i++, o += pixel)
        {
            red[i] = rgb[o + r];
            green[i] = rgb[o + g];
            blue[i] = rgb[o + b];
        }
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
