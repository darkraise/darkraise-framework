using System.Numerics;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Pixels;

internal enum YCbCrStandard
{
    Bt601,
    Bt709,
    Bt2020Ncl,
}

// Samples are masked to their depth and shifted to 16 bits, so one set of offsets serves every depth: narrow-range
// black at 16 << 8 and the chroma centre at 1 << 15. Coefficients carry 20 fraction bits, which keeps the sum of
// their rounding errors under 0.1 of an output step at 16-bit output; a 16-bit sample times such a coefficient does
// not fit 32 bits, so each signed difference is split into its high byte (arithmetic shift) and low byte, the two
// partial sums are formed separately, and floor((256 * high + low + half) / 2^20) is recombined exactly as
// (high + ((low + half) >> 8)) >> 12. Black and white are exact because a luma coefficient's error times the luma
// range stays under half a step, and neutral chroma contributes exactly zero, so it gives R = G = B.
internal static class YCbCrMatrix
{
    private static readonly SimdWidth Width = SimdSupport.Detected;

    private const int FractionBits = 20;
    private const int Half = 1 << (FractionBits - 1);
    private const int NarrowBlack = 16 << 8;
    private const int ChromaCenter = 1 << 15;

    public static void Convert(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        Span<byte> output,
        int width,
        bool alpha
    )
    {
        switch (Width)
        {
            case SimdWidth.V256:
                ConvertV256(y, cb, cr, bits, standard, fullRange, output, width, alpha);
                break;
            case SimdWidth.V128:
                ConvertV128(y, cb, cr, bits, standard, fullRange, output, width, alpha);
                break;
            default:
                ConvertScalar(y, cb, cr, bits, standard, fullRange, output, width, alpha);
                break;
        }
    }

    public static void Convert(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        Span<ushort> output,
        int width,
        bool alpha
    )
    {
        switch (Width)
        {
            case SimdWidth.V256:
                ConvertV256(y, cb, cr, bits, standard, fullRange, output, width, alpha);
                break;
            case SimdWidth.V128:
                ConvertV128(y, cb, cr, bits, standard, fullRange, output, width, alpha);
                break;
            default:
                ConvertScalar(y, cb, cr, bits, standard, fullRange, output, width, alpha);
                break;
        }
    }

    public static void ConvertScalar(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        Span<byte> output,
        int width,
        bool alpha
    ) => Core(y, cb, cr, output, width, alpha, Prepare(y, cb, cr, bits, standard, fullRange, output.Length, width, alpha, 255));

    public static void ConvertScalar(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        Span<ushort> output,
        int width,
        bool alpha
    ) => Core(y, cb, cr, output, width, alpha, Prepare(y, cb, cr, bits, standard, fullRange, output.Length, width, alpha, 65535));

    public static void ConvertV128(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        Span<byte> output,
        int width,
        bool alpha
    ) =>
        Vector128Path(
            y,
            cb,
            cr,
            output,
            width,
            alpha,
            Prepare(y, cb, cr, bits, standard, fullRange, output.Length, width, alpha, 255)
        );

    public static void ConvertV128(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        Span<ushort> output,
        int width,
        bool alpha
    ) =>
        Vector128Path(
            y,
            cb,
            cr,
            output,
            width,
            alpha,
            Prepare(y, cb, cr, bits, standard, fullRange, output.Length, width, alpha, 65535)
        );

    public static void ConvertV256(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        Span<byte> output,
        int width,
        bool alpha
    ) =>
        Vector256Path(
            y,
            cb,
            cr,
            output,
            width,
            alpha,
            Prepare(y, cb, cr, bits, standard, fullRange, output.Length, width, alpha, 255)
        );

    public static void ConvertV256(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        Span<ushort> output,
        int width,
        bool alpha
    ) =>
        Vector256Path(
            y,
            cb,
            cr,
            output,
            width,
            alpha,
            Prepare(y, cb, cr, bits, standard, fullRange, output.Length, width, alpha, 65535)
        );

    private static void Core<T>(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        Span<T> output,
        int width,
        bool alpha,
        in Matrix m
    )
        where T : unmanaged, IBinaryInteger<T>
    {
        int channels = alpha ? 4 : 3;
        T opaque = T.CreateTruncating(m.Max);
        for (int i = 0; i < width; i++)
        {
            int dy = ((y[i] & m.Mask) << m.Shift) - m.LumaOffset;
            int db = ((cb[i] & m.Mask) << m.Shift) - ChromaCenter;
            int dr = ((cr[i] & m.Mask) << m.Shift) - ChromaCenter;
            int lumaHigh = (dy >> 8) * m.Luma,
                lumaLow = (dy & 0xFF) * m.Luma;
            int bh = db >> 8,
                bl = db & 0xFF,
                rh = dr >> 8,
                rl = dr & 0xFF;
            Span<T> pixel = output.Slice(i * channels, channels);
            pixel[0] = T.CreateTruncating(Round(lumaHigh + (rh * m.CrToR), lumaLow + (rl * m.CrToR), m.Max));
            pixel[1] = T.CreateTruncating(
                Round(lumaHigh + (bh * m.CbToG) + (rh * m.CrToG), lumaLow + (bl * m.CbToG) + (rl * m.CrToG), m.Max)
            );
            pixel[2] = T.CreateTruncating(Round(lumaHigh + (bh * m.CbToB), lumaLow + (bl * m.CbToB), m.Max));
            if (alpha)
                pixel[3] = opaque;
        }
    }

    private static int Round(int high, int low, int max) =>
        Math.Clamp((high + ((low + Half) >> 8)) >> (FractionBits - 8), 0, max);

    private static void Vector128Path<T>(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        Span<T> output,
        int width,
        bool alpha,
        in Matrix m
    )
        where T : unmanaged, IBinaryInteger<T>
    {
        const int Step = 8;
        int channels = alpha ? 4 : 3;
        Span<int> red = stackalloc int[Step],
            green = stackalloc int[Step],
            blue = stackalloc int[Step];
        int col = 0;
        for (; col + Step <= width; col += Step)
        {
            (Vector128<uint> y0, Vector128<uint> y1) = Vector128.Widen(Vector128.Create(y.Slice(col, Step)));
            (Vector128<uint> b0, Vector128<uint> b1) = Vector128.Widen(Vector128.Create(cb.Slice(col, Step)));
            (Vector128<uint> r0, Vector128<uint> r1) = Vector128.Widen(Vector128.Create(cr.Slice(col, Step)));
            Pixels(m, y0.AsInt32(), b0.AsInt32(), r0.AsInt32(), red, green, blue);
            Pixels(m, y1.AsInt32(), b1.AsInt32(), r1.AsInt32(), red[4..], green[4..], blue[4..]);
            Pack(red, green, blue, output[(col * channels)..], alpha, m.Max);
        }
        Core(y[col..], cb[col..], cr[col..], output[(col * channels)..], width - col, alpha, m);
    }

    private static void Vector256Path<T>(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        Span<T> output,
        int width,
        bool alpha,
        in Matrix m
    )
        where T : unmanaged, IBinaryInteger<T>
    {
        const int Step = 16;
        int channels = alpha ? 4 : 3;
        Span<int> red = stackalloc int[Step],
            green = stackalloc int[Step],
            blue = stackalloc int[Step];
        int col = 0;
        for (; col + Step <= width; col += Step)
        {
            (Vector256<uint> y0, Vector256<uint> y1) = Vector256.Widen(Vector256.Create(y.Slice(col, Step)));
            (Vector256<uint> b0, Vector256<uint> b1) = Vector256.Widen(Vector256.Create(cb.Slice(col, Step)));
            (Vector256<uint> r0, Vector256<uint> r1) = Vector256.Widen(Vector256.Create(cr.Slice(col, Step)));
            Pixels(m, y0.AsInt32(), b0.AsInt32(), r0.AsInt32(), red, green, blue);
            Pixels(m, y1.AsInt32(), b1.AsInt32(), r1.AsInt32(), red[8..], green[8..], blue[8..]);
            Pack(red, green, blue, output[(col * channels)..], alpha, m.Max);
        }
        Core(y[col..], cb[col..], cr[col..], output[(col * channels)..], width - col, alpha, m);
    }

    private static void Pixels(
        in Matrix m,
        Vector128<int> y,
        Vector128<int> cb,
        Vector128<int> cr,
        Span<int> red,
        Span<int> green,
        Span<int> blue
    )
    {
        Vector128<int> mask = Vector128.Create(m.Mask),
            low = Vector128.Create(0xFF),
            center = Vector128.Create(ChromaCenter);
        Vector128<int> dy = ((y & mask) << m.Shift) - Vector128.Create(m.LumaOffset);
        Vector128<int> db = ((cb & mask) << m.Shift) - center;
        Vector128<int> dr = ((cr & mask) << m.Shift) - center;
        Vector128<int> lumaHigh = (dy >> 8) * m.Luma,
            lumaLow = (dy & low) * m.Luma;
        Vector128<int> bh = db >> 8,
            bl = db & low,
            rh = dr >> 8,
            rl = dr & low;
        Round(lumaHigh + (rh * m.CrToR), lumaLow + (rl * m.CrToR), m.Max).CopyTo(red);
        Round(lumaHigh + (bh * m.CbToG) + (rh * m.CrToG), lumaLow + (bl * m.CbToG) + (rl * m.CrToG), m.Max).CopyTo(green);
        Round(lumaHigh + (bh * m.CbToB), lumaLow + (bl * m.CbToB), m.Max).CopyTo(blue);
    }

    private static void Pixels(
        in Matrix m,
        Vector256<int> y,
        Vector256<int> cb,
        Vector256<int> cr,
        Span<int> red,
        Span<int> green,
        Span<int> blue
    )
    {
        Vector256<int> mask = Vector256.Create(m.Mask),
            low = Vector256.Create(0xFF),
            center = Vector256.Create(ChromaCenter);
        Vector256<int> dy = ((y & mask) << m.Shift) - Vector256.Create(m.LumaOffset);
        Vector256<int> db = ((cb & mask) << m.Shift) - center;
        Vector256<int> dr = ((cr & mask) << m.Shift) - center;
        Vector256<int> lumaHigh = (dy >> 8) * m.Luma,
            lumaLow = (dy & low) * m.Luma;
        Vector256<int> bh = db >> 8,
            bl = db & low,
            rh = dr >> 8,
            rl = dr & low;
        Round(lumaHigh + (rh * m.CrToR), lumaLow + (rl * m.CrToR), m.Max).CopyTo(red);
        Round(lumaHigh + (bh * m.CbToG) + (rh * m.CrToG), lumaLow + (bl * m.CbToG) + (rl * m.CrToG), m.Max).CopyTo(green);
        Round(lumaHigh + (bh * m.CbToB), lumaLow + (bl * m.CbToB), m.Max).CopyTo(blue);
    }

    private static Vector128<int> Round(Vector128<int> high, Vector128<int> low, int max) =>
        Vector128.Clamp(
            (high + ((low + Vector128.Create(Half)) >> 8)) >> (FractionBits - 8),
            Vector128<int>.Zero,
            Vector128.Create(max)
        );

    private static Vector256<int> Round(Vector256<int> high, Vector256<int> low, int max) =>
        Vector256.Clamp(
            (high + ((low + Vector256.Create(Half)) >> 8)) >> (FractionBits - 8),
            Vector256<int>.Zero,
            Vector256.Create(max)
        );

    private static void Pack<T>(
        ReadOnlySpan<int> red,
        ReadOnlySpan<int> green,
        ReadOnlySpan<int> blue,
        Span<T> output,
        bool alpha,
        int max
    )
        where T : unmanaged, IBinaryInteger<T>
    {
        int channels = alpha ? 4 : 3;
        T opaque = T.CreateTruncating(max);
        for (int i = 0; i < red.Length; i++)
        {
            Span<T> pixel = output.Slice(i * channels, channels);
            pixel[0] = T.CreateTruncating(red[i]);
            pixel[1] = T.CreateTruncating(green[i]);
            pixel[2] = T.CreateTruncating(blue[i]);
            if (alpha)
                pixel[3] = opaque;
        }
    }

    private static Matrix Prepare(
        ReadOnlySpan<ushort> y,
        ReadOnlySpan<ushort> cb,
        ReadOnlySpan<ushort> cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        int outputLength,
        int width,
        bool alpha,
        int outputMax
    )
    {
        if (bits is < 8 or > 16)
            throw new ArgumentOutOfRangeException(nameof(bits), bits, "The sample depth must be 8 to 16 bits.");
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        CheckLength(y.Length, width, nameof(y));
        CheckLength(cb.Length, width, nameof(cb));
        CheckLength(cr.Length, width, nameof(cr));
        CheckLength(outputLength, width * (alpha ? 4 : 3), "output");

        (double kr, double kb) = standard switch
        {
            YCbCrStandard.Bt601 => (0.299, 0.114),
            YCbCrStandard.Bt709 => (0.2126, 0.0722),
            YCbCrStandard.Bt2020Ncl => (0.2627, 0.0593),
            _ => throw new ArgumentOutOfRangeException(nameof(standard), standard, "Unknown YCbCr standard."),
        };
        double kg = 1 - kr - kb;
        int shift = 16 - bits;
        double lumaRange = fullRange ? ((1 << bits) - 1) << shift : 219 << 8;
        double chromaRange = fullRange ? lumaRange : 224 << 8;
        double luma = outputMax / lumaRange,
            chroma = outputMax / chromaRange;
        return new Matrix(
            shift,
            (1 << bits) - 1,
            fullRange ? 0 : NarrowBlack,
            Fix(luma),
            Fix(chroma * 2 * (1 - kr)),
            -Fix(chroma * 2 * kb * (1 - kb) / kg),
            -Fix(chroma * 2 * kr * (1 - kr) / kg),
            Fix(chroma * 2 * (1 - kb)),
            outputMax
        );
    }

    private static void CheckLength(int length, int needed, string name)
    {
        if (length < needed)
            throw new ArgumentException($"The span holds {length} samples; the row needs {needed}.", name);
    }

    private static int Fix(double x) => (int)Math.Round(x * (1 << FractionBits));

    private readonly record struct Matrix(
        int Shift,
        int Mask,
        int LumaOffset,
        int Luma,
        int CrToR,
        int CbToG,
        int CrToG,
        int CbToB,
        int Max
    );
}
