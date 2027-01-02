// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_xyb.cc, base/fast_math-inl.h, image_ops.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

internal static class JxlXybConverter
{
    private const int Lanes = 8;

    // -cbrtf(OpsinAbsorbanceBias0), written out: the cube root of the system library may differ in its last bit.
    private const float NegativeBiasRoot = -0.1559542f;

    // Fills row y of the image from its samples in linear light with sRGB primaries, 1.0 at 255 nits, and leaves them
    // unchanged. After the last row, Pad must run.
    public static void ConvertRow(
        ReadOnlySpan<float> red,
        ReadOnlySpan<float> green,
        ReadOnlySpan<float> blue,
        JxlXybImage image,
        int y
    )
    {
        int width = image.Width;
        red = red[..width];
        green = green[..width];
        blue = blue[..width];
        Span<float> rowX = image.Planes[0].AsSpan(y * image.Stride, image.Stride);
        Span<float> rowY = image.Planes[1].AsSpan(y * image.Stride, image.Stride);
        Span<float> rowB = image.Planes[2].AsSpan(y * image.Stride, image.Stride);
        int whole = width & ~(Lanes - 1);
        ConvertVectors(red[..whole], green[..whole], blue[..whole], rowX, rowY, rowB);
        if (whole < width)
        {
            // The row holds whole vectors, so only the samples need a padded copy.
            Span<float> tail = stackalloc float[3 * Lanes];
            tail.Clear();
            red[whole..].CopyTo(tail);
            green[whole..].CopyTo(tail[Lanes..]);
            blue[whole..].CopyTo(tail[(2 * Lanes)..]);
            ConvertVectors(
                tail[..Lanes],
                tail.Slice(Lanes, Lanes),
                tail.Slice(2 * Lanes, Lanes),
                rowX[whole..],
                rowY[whole..],
                rowB[whole..]
            );
        }
    }

    // PadImageToBlockMultipleInPlace.
    public static void Pad(JxlXybImage image)
    {
        foreach (float[] plane in image.Planes)
        {
            for (int y = 0; y < image.Height; y++)
            {
                Span<float> row = plane.AsSpan(y * image.Stride, image.Stride);
                row[image.Width..].Fill(row[image.Width - 1]);
            }

            ReadOnlySpan<float> last = plane.AsSpan((image.Height - 1) * image.Stride, image.Stride);
            for (int y = image.Height; y < image.PaddedHeight; y++)
            {
                last.CopyTo(plane.AsSpan(y * image.Stride));
            }
        }
    }

    // LinearRGBToXYB. The absorbances are not negative for any visible colour, so what is below zero is clamped.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ConvertVectors(
        ReadOnlySpan<float> red,
        ReadOnlySpan<float> green,
        ReadOnlySpan<float> blue,
        Span<float> x,
        Span<float> y,
        Span<float> b
    )
    {
        JxlFloat8 m00 = JxlFloat8.Splat(JxlOpsinParams.M00);
        JxlFloat8 m01 = JxlFloat8.Splat(JxlOpsinParams.M01);
        JxlFloat8 m02 = JxlFloat8.Splat(JxlOpsinParams.M02);
        JxlFloat8 m10 = JxlFloat8.Splat(JxlOpsinParams.M10);
        JxlFloat8 m11 = JxlFloat8.Splat(JxlOpsinParams.M11);
        JxlFloat8 m12 = JxlFloat8.Splat(JxlOpsinParams.M12);
        JxlFloat8 m20 = JxlFloat8.Splat(JxlOpsinParams.M20);
        JxlFloat8 m21 = JxlFloat8.Splat(JxlOpsinParams.M21);
        JxlFloat8 m22 = JxlFloat8.Splat(JxlOpsinParams.M22);
        JxlFloat8 bias = JxlFloat8.Splat(JxlOpsinParams.OpsinAbsorbanceBias0);
        JxlFloat8 half = JxlFloat8.Splat(0.5f);
        ref float reds = ref MemoryMarshal.GetReference(red);
        ref float greens = ref MemoryMarshal.GetReference(green);
        ref float blues = ref MemoryMarshal.GetReference(blue);
        ref float xs = ref MemoryMarshal.GetReference(x[..red.Length]);
        ref float ys = ref MemoryMarshal.GetReference(y[..red.Length]);
        ref float bs = ref MemoryMarshal.GetReference(b[..red.Length]);
        for (nuint i = 0; i < (nuint)red.Length; i += Lanes)
        {
            JxlFloat8 r = JxlFloat8.Load(ref reds, i);
            JxlFloat8 g = JxlFloat8.Load(ref greens, i);
            JxlFloat8 l = JxlFloat8.Load(ref blues, i);
            JxlFloat8 mixed0 = JxlFloat8.MulAdd(m00, r, JxlFloat8.MulAdd(m01, g, JxlFloat8.MulAdd(m02, l, bias)));
            JxlFloat8 mixed1 = JxlFloat8.MulAdd(m10, r, JxlFloat8.MulAdd(m11, g, JxlFloat8.MulAdd(m12, l, bias)));
            JxlFloat8 mixed2 = JxlFloat8.MulAdd(m20, r, JxlFloat8.MulAdd(m21, g, JxlFloat8.MulAdd(m22, l, bias)));
            JxlFloat8 longWave = BiasedCubeRoot(mixed0);
            JxlFloat8 mediumWave = BiasedCubeRoot(mixed1);
            JxlFloat8.Store(half * (longWave - mediumWave), ref xs, i);
            JxlFloat8.Store(half * (longWave + mediumWave), ref ys, i);
            JxlFloat8.Store(BiasedCubeRoot(mixed2), ref bs, i);
        }
    }

    // CubeRootAndAdd with the root of the bias taken off: Newton-Raphson steps to x^(-1/3) from an estimate that takes a
    // third off the exponent, then its square times x.
    private static JxlFloat8 BiasedCubeRoot(JxlFloat8 value)
    {
        JxlFloat8 zero = JxlFloat8.Splat(0);
        JxlFloat8 x = JxlFloat8.IfLess(value, zero, zero, value);
        JxlFloat8 third = JxlFloat8.Splat(1.0f / 3);
        JxlFloat8 fourThirds = JxlFloat8.Splat(4.0f / 3);
        JxlFloat8 scaled = third * x;
        Vector256<int> bits = x.Value.AsInt32();
        Vector256<int> estimate =
            Vector256.Create(0x54800000) - (Vector256.ShiftRightArithmetic(bits, 23) * Vector256.Create(0x002AAAAA));
        var root = new JxlFloat8(
            Vector256.ConditionalSelect(Vector256.Equals(bits, Vector256<int>.Zero), Vector256<int>.Zero, estimate).AsSingle()
        );
        JxlFloat8 square;
        for (int i = 0; i < 3; i++)
        {
            square = root * root;
            root = (fourThirds * root) - (scaled * (square * square));
        }

        square = root * root;
        root = JxlFloat8.MulAdd(third, root - (x * (square * square)), root);
        return JxlFloat8.MulAdd(root * root, x, JxlFloat8.Splat(NegativeBiasRoot));
    }
}
