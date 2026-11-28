// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdcolor.c and src/jccolor.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Imaging.Pixels;

internal enum RgbLayout
{
    Rgb,
    Rgba,
    Bgra,
}

// jdcolor.c's ycc_rgb_convert, grayscale_convert, gray_rgb_convert, ycck_cmyk_convert and jccolor.c's
// rgb_ycc_convert and rgb_gray_convert with their precomputed SCALEBITS 16 tables, at 8 bits and, over ushort
// samples, at 12 and 16 bits. As in libjpeg-turbo's 16-bit build, 16 bits has only the copies and gray to RGB; its
// YCbCr, YCCK and RGB-to-gray conversions throw. Samples index the tables masked to the depth, as jccolor.c masks
// 12-bit input, so a sample above the maximum cannot reach past a table. The range_limit lookups are clamps, which
// they equal over every index these conversions produce. RGBA and BGRA outputs carry opaque alpha.
internal static partial class JpegColor
{
    private static readonly SimdWidth Width = SimdSupport.Detected;

    private const int ScaleBits = 16;
    private const int OneHalf = 1 << (ScaleBits - 1);

    private static readonly Tables Tables8 = new(255);
    private static readonly Tables Tables12 = new(4095);

    public static void YCbCrToRgb(
        ReadOnlySpan<byte> y,
        ReadOnlySpan<byte> cb,
        ReadOnlySpan<byte> cr,
        Span<byte> output,
        int width,
        RgbLayout layout
    )
    {
        switch (Width)
        {
            case SimdWidth.V256:
                YCbCrToRgbV256(y, cb, cr, output, width, layout);
                break;
            case SimdWidth.V128:
                YCbCrToRgbV128(y, cb, cr, output, width, layout);
                break;
            default:
                YCbCrToRgbScalar(y, cb, cr, output, width, layout);
                break;
        }
    }

    public static void YCbCrToRgbScalar(
        ReadOnlySpan<byte> y,
        ReadOnlySpan<byte> cb,
        ReadOnlySpan<byte> cr,
        Span<byte> output,
        int width,
        RgbLayout layout
    ) => YCbCrToRgbCore(y, cb, cr, output, width, layout, Tables8);

    public static void YCbCrToRgb(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        Span<ushort> output,
        int width,
        RgbLayout layout,
        int bits
    ) => YCbCrToRgbCore(y, cb, cr, output, width, layout, TablesFor(bits));

    public static void YCbCrToGray(ReadOnlySpan<byte> y, Span<byte> output, int width) => Copy(y, output, width);

    public static void YCbCrToGray(ReadOnlySpan<ushort> y, Span<ushort> output, int width, int bits)
    {
        CheckDepth(bits);
        Copy(y, output, width);
    }

    public static void GrayToRgb(ReadOnlySpan<byte> gray, Span<byte> output, int width, RgbLayout layout) =>
        GrayToRgbCore(gray, output, width, layout, 255);

    public static void GrayToRgb(ReadOnlySpan<ushort> gray, Span<ushort> output, int width, RgbLayout layout, int bits)
    {
        CheckDepth(bits);
        GrayToRgbCore(gray, output, width, layout, (1 << bits) - 1);
    }

    public static void YcckToCmyk(
        ReadOnlySpan<byte> y,
        ReadOnlySpan<byte> cb,
        ReadOnlySpan<byte> cr,
        ReadOnlySpan<byte> k,
        Span<byte> output,
        int width
    ) => YcckToCmykCore(y, cb, cr, k, output, width, Tables8);

    public static void YcckToCmyk(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        ReadOnlySpan<ushort> k,
        Span<ushort> output,
        int width,
        int bits
    ) => YcckToCmykCore(y, cb, cr, k, output, width, TablesFor(bits));

    public static void RgbToYCbCr(ReadOnlySpan<byte> rgb, int width, RgbLayout layout, Span<byte> y, Span<byte> cb, Span<byte> cr)
    {
        switch (Width)
        {
            case SimdWidth.V256:
                RgbToYCbCrV256(rgb, width, layout, y, cb, cr);
                break;
            case SimdWidth.V128:
                RgbToYCbCrV128(rgb, width, layout, y, cb, cr);
                break;
            default:
                RgbToYCbCrScalar(rgb, width, layout, y, cb, cr);
                break;
        }
    }

    public static void RgbToYCbCrScalar(
        ReadOnlySpan<byte> rgb,
        int width,
        RgbLayout layout,
        Span<byte> y,
        Span<byte> cb,
        Span<byte> cr
    ) => RgbToYCbCrCore(rgb, width, layout, y, cb, cr, Tables8);

    public static void RgbToYCbCr(
        ReadOnlySpan<ushort> rgb,
        int width,
        RgbLayout layout,
        Span<ushort> y,
        Span<ushort> cb,
        Span<ushort> cr,
        int bits
    ) => RgbToYCbCrCore(rgb, width, layout, y, cb, cr, TablesFor(bits));

    public static void RgbToGray(ReadOnlySpan<byte> rgb, int width, RgbLayout layout, Span<byte> gray) =>
        RgbToGrayCore(rgb, width, layout, gray, Tables8);

    public static void RgbToGray(ReadOnlySpan<ushort> rgb, int width, RgbLayout layout, Span<ushort> gray, int bits) =>
        RgbToGrayCore(rgb, width, layout, gray, TablesFor(bits));

    private static void YCbCrToRgbCore<T>(
        ReadOnlySpan<T> y,
        ReadOnlySpan<T> cb,
        ReadOnlySpan<T> cr,
        Span<T> output,
        int width,
        RgbLayout layout,
        Tables t
    )
        where T : unmanaged, IBinaryInteger<T>
    {
        int pixel = PixelSize(layout);
        CheckWidth(width);
        CheckLength(y.Length, width, nameof(y));
        CheckLength(cb.Length, width, nameof(cb));
        CheckLength(cr.Length, width, nameof(cr));
        CheckLength(output.Length, width * pixel, nameof(output));
        (int r, int g, int b, int a) = Offsets(layout);
        T alpha = T.CreateTruncating(t.Max);
        for (int col = 0, o = 0; col < width; col++, o += pixel)
        {
            int luma = int.CreateTruncating(y[col]) & t.Max;
            int blue = int.CreateTruncating(cb[col]) & t.Max;
            int red = int.CreateTruncating(cr[col]) & t.Max;
            output[o + r] = T.CreateTruncating(Math.Clamp(luma + t.CrR[red], 0, t.Max));
            output[o + g] = T.CreateTruncating(Math.Clamp(luma + ((t.CbG[blue] + t.CrG[red]) >> ScaleBits), 0, t.Max));
            output[o + b] = T.CreateTruncating(Math.Clamp(luma + t.CbB[blue], 0, t.Max));
            if (a >= 0)
                output[o + a] = alpha;
        }
    }

    private static void YcckToCmykCore<T>(
        ReadOnlySpan<T> y,
        ReadOnlySpan<T> cb,
        ReadOnlySpan<T> cr,
        ReadOnlySpan<T> k,
        Span<T> output,
        int width,
        Tables t
    )
        where T : unmanaged, IBinaryInteger<T>
    {
        CheckWidth(width);
        CheckLength(y.Length, width, nameof(y));
        CheckLength(cb.Length, width, nameof(cb));
        CheckLength(cr.Length, width, nameof(cr));
        CheckLength(k.Length, width, nameof(k));
        CheckLength(output.Length, width * 4, nameof(output));
        for (int col = 0, o = 0; col < width; col++, o += 4)
        {
            int luma = int.CreateTruncating(y[col]) & t.Max;
            int blue = int.CreateTruncating(cb[col]) & t.Max;
            int red = int.CreateTruncating(cr[col]) & t.Max;
            output[o] = T.CreateTruncating(Math.Clamp(t.Max - (luma + t.CrR[red]), 0, t.Max));
            output[o + 1] = T.CreateTruncating(Math.Clamp(t.Max - (luma + ((t.CbG[blue] + t.CrG[red]) >> ScaleBits)), 0, t.Max));
            output[o + 2] = T.CreateTruncating(Math.Clamp(t.Max - (luma + t.CbB[blue]), 0, t.Max));
            output[o + 3] = k[col];
        }
    }

    private static void RgbToYCbCrCore<T>(
        ReadOnlySpan<T> rgb,
        int width,
        RgbLayout layout,
        Span<T> y,
        Span<T> cb,
        Span<T> cr,
        Tables t
    )
        where T : unmanaged, IBinaryInteger<T>
    {
        int pixel = PixelSize(layout);
        CheckWidth(width);
        CheckLength(rgb.Length, width * pixel, nameof(rgb));
        CheckLength(y.Length, width, nameof(y));
        CheckLength(cb.Length, width, nameof(cb));
        CheckLength(cr.Length, width, nameof(cr));
        (int r, int g, int b, _) = Offsets(layout);
        int[] tab = t.Rgb;
        int size = t.Max + 1;
        for (int col = 0, i = 0; col < width; col++, i += pixel)
        {
            int red = int.CreateTruncating(rgb[i + r]) & t.Max;
            int green = int.CreateTruncating(rgb[i + g]) & t.Max;
            int blue = int.CreateTruncating(rgb[i + b]) & t.Max;
            y[col] = T.CreateTruncating((tab[red] + tab[green + size] + tab[blue + (2 * size)]) >> ScaleBits);
            cb[col] = T.CreateTruncating((tab[red + (3 * size)] + tab[green + (4 * size)] + tab[blue + (5 * size)]) >> ScaleBits);
            cr[col] = T.CreateTruncating((tab[red + (5 * size)] + tab[green + (6 * size)] + tab[blue + (7 * size)]) >> ScaleBits);
        }
    }

    private static void RgbToGrayCore<T>(ReadOnlySpan<T> rgb, int width, RgbLayout layout, Span<T> gray, Tables t)
        where T : unmanaged, IBinaryInteger<T>
    {
        int pixel = PixelSize(layout);
        CheckWidth(width);
        CheckLength(rgb.Length, width * pixel, nameof(rgb));
        CheckLength(gray.Length, width, nameof(gray));
        (int r, int g, int b, _) = Offsets(layout);
        int[] tab = t.Rgb;
        int size = t.Max + 1;
        for (int col = 0, i = 0; col < width; col++, i += pixel)
        {
            int red = int.CreateTruncating(rgb[i + r]) & t.Max;
            int green = int.CreateTruncating(rgb[i + g]) & t.Max;
            int blue = int.CreateTruncating(rgb[i + b]) & t.Max;
            gray[col] = T.CreateTruncating((tab[red] + tab[green + size] + tab[blue + (2 * size)]) >> ScaleBits);
        }
    }

    private static void GrayToRgbCore<T>(ReadOnlySpan<T> gray, Span<T> output, int width, RgbLayout layout, int max)
        where T : unmanaged, IBinaryInteger<T>
    {
        int pixel = PixelSize(layout);
        CheckWidth(width);
        CheckLength(gray.Length, width, nameof(gray));
        CheckLength(output.Length, width * pixel, nameof(output));
        (int r, int g, int b, int a) = Offsets(layout);
        T alpha = T.CreateTruncating(max);
        for (int col = 0, o = 0; col < width; col++, o += pixel)
        {
            output[o + r] = output[o + g] = output[o + b] = gray[col];
            if (a >= 0)
                output[o + a] = alpha;
        }
    }

    private static void Copy<T>(ReadOnlySpan<T> input, Span<T> output, int width)
        where T : unmanaged
    {
        CheckWidth(width);
        CheckLength(input.Length, width, nameof(input));
        CheckLength(output.Length, width, nameof(output));
        input[..width].CopyTo(output);
    }

    private static int PixelSize(RgbLayout layout) =>
        layout switch
        {
            RgbLayout.Rgb => 3,
            RgbLayout.Rgba or RgbLayout.Bgra => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, "Unknown RGB layout."),
        };

    // The red, green, blue and alpha offsets within a pixel; alpha -1 for a layout without one.
    private static (int R, int G, int B, int A) Offsets(RgbLayout layout) =>
        layout == RgbLayout.Rgb ? (0, 1, 2, -1)
        : layout == RgbLayout.Rgba ? (0, 1, 2, 3)
        : (2, 1, 0, 3);

    private static Tables TablesFor(int bits) =>
        bits switch
        {
            12 => Tables12,
            16 => throw new ArgumentOutOfRangeException(
                nameof(bits),
                bits,
                "libjpeg-turbo has no YCbCr, YCCK or RGB-to-gray conversion for 16-bit samples."
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(bits), bits, "The sample depth must be 12 or 16 bits."),
        };

    private static void CheckDepth(int bits)
    {
        if (bits is not (12 or 16))
            throw new ArgumentOutOfRangeException(nameof(bits), bits, "The sample depth must be 12 or 16 bits.");
    }

    private static void CheckWidth(int width) => ArgumentOutOfRangeException.ThrowIfNegative(width);

    private static void CheckLength(int length, int needed, string name)
    {
        if (length < needed)
            throw new ArgumentException($"The span holds {length} samples; the row needs {needed}.", name);
    }

    private static int Fix(double x) => (int)((x * (1L << ScaleBits)) + 0.5);

    // build_ycc_rgb_table's four decode tables and rgb_ycc_start's eight encode sections (R=>Y, G=>Y, B=>Y, R=>Cb,
    // G=>Cb, B=>Cb and R=>Cr, G=>Cr, B=>Cr) for one depth. Every entry fits in int at 12 bits.
    private sealed class Tables
    {
        public Tables(int max)
        {
            Max = max;
            int size = max + 1;
            int center = size / 2;
            CrR = new int[size];
            CbB = new int[size];
            CrG = new int[size];
            CbG = new int[size];
            Rgb = new int[8 * size];
            for (int i = 0; i <= max; i++)
            {
                long x = i - center;
                CrR[i] = (int)(((Fix(1.40200) * x) + OneHalf) >> ScaleBits);
                CbB[i] = (int)(((Fix(1.77200) * x) + OneHalf) >> ScaleBits);
                CrG[i] = (int)(-Fix(0.71414) * x);
                CbG[i] = (int)((-Fix(0.34414) * x) + OneHalf);

                Rgb[i] = Fix(0.29900) * i;
                Rgb[i + size] = Fix(0.58700) * i;
                Rgb[i + (2 * size)] = (Fix(0.11400) * i) + OneHalf;
                Rgb[i + (3 * size)] = -Fix(0.16874) * i;
                Rgb[i + (4 * size)] = -Fix(0.33126) * i;
                Rgb[i + (5 * size)] = (Fix(0.50000) * i) + (center << ScaleBits) + OneHalf - 1;
                Rgb[i + (6 * size)] = -Fix(0.41869) * i;
                Rgb[i + (7 * size)] = -Fix(0.08131) * i;
            }
        }

        public int Max { get; }

        public int[] CrR { get; }

        public int[] CbB { get; }

        public int[] CrG { get; }

        public int[] CbG { get; }

        public int[] Rgb { get; }
    }
}
