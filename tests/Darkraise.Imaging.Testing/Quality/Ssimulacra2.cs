// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/tools/ssimulacra2.cc, lib/jxl/enc_xyb.cc, lib/jxl/base/fast_math-inl.h, lib/jxl/cms/transfer_functions-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Testing.Quality;

/// <summary>
/// SSIMULACRA 2, the perceptual score libjxl's <c>ssimulacra2</c> prints: 100 for equal pictures, about 90 where the
/// difference cannot be seen, 70 for high, 50 for medium and 30 for low quality, and below zero for worse. At six scales
/// it compares the structure of both pictures, and the edges either has and the other lacks, in the XYB colour space.
/// </summary>
public static class Ssimulacra2
{
    private const int Scales = 6;
    private const int SmallestSide = 8;
    private const float C2 = 0.0009f;

    // Per channel the 1-norm and then the 4-norm of the structure, the new edges and the lost edges.
    private const int NormsPerChannel = 6;

    private const float OpsinBias = 0.0037930732552754493f;
    private const float M02 = 0.078f;
    private const float M00 = 0.30f;
    private const float M01 = 1.0f - M02 - M00;
    private const float M12 = 0.078f;
    private const float M10 = 0.23f;
    private const float M11 = 1.0f - M12 - M10;
    private const float M20 = 0.24342268924547819f;
    private const float M21 = 0.20476744424496821f;
    private const float M22 = 1.0f - M20 - M21;

    // Channel X, then Y, then B - Y; in each the scales from 1:1 down, and in each scale NormsPerChannel weights.
    private static ReadOnlySpan<double> Weights =>
        [
            0.0,
            0.0007376606707406586,
            0.0,
            0.0,
            0.0007793481682867309,
            0.0,
            0.0,
            0.0004371155730107379,
            0.0,
            1.1041726426657346,
            0.00066284834129271,
            0.00015231632783718752,
            0.0,
            0.0016406437456599754,
            0.0,
            1.8422455520539298,
            11.441172603757666,
            0.0,
            0.0007989109436015163,
            0.000176816438078653,
            0.0,
            1.8787594979546387,
            10.94906990605142,
            0.0,
            0.0007289346991508072,
            0.9677937080626833,
            0.0,
            0.00014003424285435884,
            0.9981766977854967,
            0.00031949755934435053,
            0.0004550992113792063,
            0.0,
            0.0,
            0.0013648766163243398,
            0.0,
            0.0,
            0.0,
            0.0,
            0.0,
            7.466890328078848,
            0.0,
            17.445833984131262,
            0.0006235601634041466,
            0.0,
            0.0,
            6.683678146179332,
            0.00037724407979611296,
            1.027889937768264,
            225.20515300849274,
            0.0,
            0.0,
            19.213238186143016,
            0.0011401524586618361,
            0.001237755635509985,
            176.39317598450694,
            0.0,
            0.0,
            24.43300999870476,
            0.28520802612117757,
            0.0004485436923833408,
            0.0,
            0.0,
            0.0,
            34.77906344483772,
            44.835625328877896,
            0.0,
            0.0,
            0.0,
            0.0,
            0.0,
            0.0,
            0.0,
            0.0,
            0.0008680556573291698,
            0.0,
            0.0,
            0.0,
            0.0,
            0.0,
            0.0005313191874358747,
            0.0,
            0.00016533814161379112,
            0.0,
            0.0,
            0.0,
            0.0,
            0.0,
            0.0004179171803251336,
            0.0017290828234722833,
            0.0,
            0.0020827005846636437,
            0.0,
            0.0,
            8.826982764996862,
            23.19243343998926,
            0.0,
            95.1080498811086,
            0.9863978034400682,
            0.9834382792465353,
            0.0012286405048278493,
            171.2667255897307,
            0.9807858872435379,
            0.0,
            0.0,
            0.0,
            0.0005130064588990679,
            0.0,
            0.00010854057858411537,
        ];

    /// <summary>
    /// The score of <paramref name="distorted"/> against <paramref name="original"/>, at most 100. The samples of both
    /// are read as sRGB; a profile is not looked at.
    /// </summary>
    /// <param name="original">The original, <see cref="PixelFormat.Rgb8"/> or <see cref="PixelFormat.Rgb16"/>.</param>
    /// <param name="distorted">A picture of the same size in either format.</param>
    /// <exception cref="ArgumentException">
    /// The pictures differ in size, a side is under 8 pixels, or a format is another one.
    /// </exception>
    public static double Score(EnginePixelBuffer original, EnginePixelBuffer distorted)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(distorted);
        if (original.Width != distorted.Width || original.Height != distorted.Height)
            throw new ArgumentException("The pictures differ in size.", nameof(distorted));
        if (original.Width < SmallestSide || original.Height < SmallestSide)
            throw new ArgumentException($"Each side must be at least {SmallestSide} pixels.", nameof(original));

        var size = PlaneSize.Create(original.Width, original.Height);
        float[][] light1 = ReadLinear(original, size, nameof(original));
        float[][] light2 = ReadLinear(distorted, size, nameof(distorted));
        var maps = new ErrorMaps(size);
        var norms = new List<double[]>(Scales);
        for (int scale = 0; scale < Scales && size.Width >= SmallestSide && size.Height >= SmallestSide; scale++)
        {
            if (scale > 0)
            {
                Halve(light1, size);
                Halve(light2, size);
                size = size.Half;
            }

            norms.Add(maps.Measure(light1, light2, size));
        }

        return Combine(norms);
    }

    // A small picture has fewer scales. The weights then follow each other without a gap, as in the origin, so its
    // later channels take weights meant for other scales.
    private static double Combine(List<double[]> scales)
    {
        double sum = 0;
        int weight = 0;
        for (int channel = 0; channel < 3; channel++)
        {
            foreach (double[] norms in scales)
            {
                foreach (double norm in norms.AsSpan(channel * NormsPerChannel, NormsPerChannel))
                {
                    sum += Weights[weight++] * norm;
                }
            }
        }

        sum *= 0.9562382616834844;
        sum = (2.326765642916932 * sum) - (0.020884521182843837 * sum * sum) + (6.248496625763138e-05 * sum * sum * sum);
        return sum > 0 ? 100.0 - (10.0 * Math.Pow(sum, 0.6276336467831387)) : 100.0;
    }

    private static float[][] ReadLinear(EnginePixelBuffer picture, PlaneSize size, string parameter)
    {
        bool wide = picture.Format == PixelFormat.Rgb16;
        if (!wide && picture.Format != PixelFormat.Rgb8)
            throw new ArgumentException($"SSIMULACRA 2 reads Rgb8 or Rgb16, not {picture.Format}.", parameter);

        float[] linear = new float[wide ? 65536 : 256];
        float scale = 1.0f / (linear.Length - 1);
        for (int i = 0; i < linear.Length; i++)
        {
            linear[i] = LinearFromSrgb(i * scale);
        }

        float[][] planes = [size.Allocate(), size.Allocate(), size.Allocate()];
        for (int y = 0; y < size.Height; y++)
        {
            ReadOnlySpan<byte> row = picture.GetRow(0, y);
            ReadOnlySpan<ushort> wideRow = wide ? MemoryMarshal.Cast<byte, ushort>(row) : default;
            for (int channel = 0; channel < 3; channel++)
            {
                Span<float> to = size.Row(planes[channel], y);
                for (int x = 0; x < to.Length; x++)
                {
                    int sample = (x * 3) + channel;
                    to[x] = linear[wide ? wideRow[sample] : row[sample]];
                }
            }
        }

        return planes;
    }

    private static float LinearFromSrgb(float x)
    {
        const float LowDivisor = 1.0f / 12.92f;
        if (x <= 0.04045f)
            return x * LowDivisor;

        ReadOnlySpan<float> p = [2.200248328e-04f, 1.043637593e-02f, 1.624820318e-01f, 7.961564959e-01f, 8.210152774e-01f];
        ReadOnlySpan<float> q = [2.631846970e-01f, 1.076976492e+00f, 4.987528350e-01f, -5.512498495e-02f, 6.521209011e-03f];
        float yp = p[4],
            yq = q[4];
        for (int i = 3; i >= 0; i--)
        {
            yp = MathF.FusedMultiplyAdd(yp, x, p[i]);
            yq = MathF.FusedMultiplyAdd(yq, x, q[i]);
        }

        return yp / yq;
    }

    // Averages of two by two, the last column and row repeated. A sample is written at or before the first one it is
    // read from, so the plane is its own output.
    private static void Halve(float[][] planes, PlaneSize size)
    {
        PlaneSize half = size.Half;
        foreach (float[] plane in planes)
        {
            for (int y = 0; y < half.Height; y++)
            {
                ReadOnlySpan<float> upper = size.Row(plane, 2 * y);
                ReadOnlySpan<float> lower = size.Row(plane, Math.Min((2 * y) + 1, size.Height - 1));
                Span<float> to = half.Row(plane, y);
                for (int x = 0; x < to.Length; x++)
                {
                    int left = 2 * x,
                        right = Math.Min(left + 1, upper.Length - 1);
                    to[x] = (upper[left] + upper[right] + lower[left] + lower[right]) * 0.25f;
                }
            }
        }
    }

    // XYB with X and B - Y moved and scaled to about 0 to 1. The origin first clamps negative sums of the matrix, which
    // sRGB samples never give.
    private static void ToPositiveXyb(float[][] light, float[][] xyb, PlaneSize size)
    {
        Vector256<float> bias = Vector256.Create(OpsinBias),
            shift = Vector256.Create(-(float)Math.Cbrt(OpsinBias)),
            half = Vector256.Create(0.5f);
        for (int y = 0; y < size.Height; y++)
        {
            ReadOnlySpan<Vector256<float>> red = size.Vectors(light[0], y),
                green = size.Vectors(light[1], y),
                blue = size.Vectors(light[2], y);
            Span<Vector256<float>> toX = size.Vectors(xyb[0], y),
                toY = size.Vectors(xyb[1], y),
                toB = size.Vectors(xyb[2], y);
            for (int x = 0; x < red.Length; x++)
            {
                Vector256<float> r = red[x],
                    g = green[x],
                    b = blue[x];
                Vector256<float> l = CubeRootAndAdd(Mix(M00, r, M01, g, M02, b, bias), shift);
                Vector256<float> m = CubeRootAndAdd(Mix(M10, r, M11, g, M12, b, bias), shift);
                Vector256<float> s = CubeRootAndAdd(Mix(M20, r, M21, g, M22, b, bias), shift);
                Vector256<float> luma = half * (l + m);
                toX[x] = (half * (l - m) * Vector256.Create(14f)) + Vector256.Create(0.42f);
                toY[x] = luma + Vector256.Create(0.01f);
                toB[x] = s - luma + Vector256.Create(0.55f);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Mix(
        float fromRed,
        Vector256<float> red,
        float fromGreen,
        Vector256<float> green,
        float fromBlue,
        Vector256<float> blue,
        Vector256<float> bias
    )
    {
        Vector256<float> sum = Vector256.FusedMultiplyAdd(Vector256.Create(fromBlue), blue, bias);
        sum = Vector256.FusedMultiplyAdd(Vector256.Create(fromGreen), green, sum);
        return Vector256.FusedMultiplyAdd(Vector256.Create(fromRed), red, sum);
    }

    // For positive x: Newton's iteration for its cube root's reciprocal, started from a third of the exponent.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> CubeRootAndAdd(Vector256<float> x, Vector256<float> add)
    {
        Vector256<float> third = Vector256.Create(1.0f / 3),
            minusThirdOfX = -(third * x);
        Vector256<int> exponent = Vector256.ShiftRightArithmetic(x.AsInt32(), 23);
        Vector256<float> r = (Vector256.Create(0x54800000) - (exponent * 0x002AAAAA)).AsSingle();
        for (int i = 0; i < 3; i++)
        {
            Vector256<float> square = r * r;
            r = Vector256.FusedMultiplyAdd(minusThirdOfX, square * square, Vector256.Create(4.0f / 3) * r);
        }

        Vector256<float> last = r * r;
        r = Vector256.FusedMultiplyAdd(third, Vector256.FusedMultiplyAdd(-x, last * last, r), r);
        return Vector256.FusedMultiplyAdd(r * r, x, add);
    }

    // The planes of one comparison beside its two linear pictures, thirteen in all, used again at every scale.
    private sealed class ErrorMaps(PlaneSize largest)
    {
        private readonly RecursiveGaussian _gaussian = new(largest);
        private readonly float[][] _xyb1 = [largest.Allocate(), largest.Allocate(), largest.Allocate()];
        private readonly float[][] _xyb2 = [largest.Allocate(), largest.Allocate(), largest.Allocate()];
        private readonly float[] _product = largest.Allocate();
        private readonly float[] _mean1 = largest.Allocate();
        private readonly float[] _mean2 = largest.Allocate();
        private readonly float[] _square1 = largest.Allocate();
        private readonly float[] _square2 = largest.Allocate();
        private readonly float[] _cross = largest.Allocate();

        public double[] Measure(float[][] light1, float[][] light2, PlaneSize size)
        {
            ToPositiveXyb(light1, _xyb1, size);
            ToPositiveXyb(light2, _xyb2, size);
            double[] norms = new double[3 * NormsPerChannel];
            for (int channel = 0; channel < 3; channel++)
            {
                float[] plane1 = _xyb1[channel],
                    plane2 = _xyb2[channel];
                BlurProduct(plane1, plane1, _square1, size);
                BlurProduct(plane2, plane2, _square2, size);
                BlurProduct(plane1, plane2, _cross, size);
                _gaussian.Blur(plane1, _mean1, size);
                _gaussian.Blur(plane2, _mean2, size);
                Span<double> to = norms.AsSpan(channel * NormsPerChannel, NormsPerChannel);
                CompareStructure(size, to);
                CompareEdges(plane1, plane2, size, to);
            }

            return norms;
        }

        private void BlurProduct(float[] a, float[] b, float[] output, PlaneSize size)
        {
            for (int y = 0; y < size.Height; y++)
            {
                ReadOnlySpan<Vector256<float>> rowA = size.Vectors(a, y),
                    rowB = size.Vectors(b, y);
                Span<Vector256<float>> to = size.Vectors(_product, y);
                for (int x = 0; x < to.Length; x++)
                {
                    to[x] = rowA[x] * rowB[x];
                }
            }

            _gaussian.Blur(_product, output, size);
        }

        // SSIM without the denominator of its luma term: the samples are already perceptually uniform.
        private void CompareStructure(PlaneSize size, Span<double> norms)
        {
            var sum = default(NormSum);
            for (int y = 0; y < size.Height; y++)
            {
                ReadOnlySpan<float> mean1 = size.Row(_mean1, y),
                    mean2 = size.Row(_mean2, y),
                    square1 = size.Row(_square1, y),
                    square2 = size.Row(_square2, y),
                    cross = size.Row(_cross, y);
                for (int x = 0; x < mean1.Length; x++)
                {
                    float mu1 = mean1[x],
                        mu2 = mean2[x];
                    float luma = (float)(1.0 - ((mu1 - mu2) * (mu1 - mu2)));
                    float numerator = (2 * (cross[x] - (mu1 * mu2))) + C2;
                    float denominator = square1[x] - (mu1 * mu1) + (square2[x] - (mu2 * mu2)) + C2;
                    sum.Add(1.0 - (luma * numerator / denominator));
                }
            }

            sum.Store(size, out norms[0], out norms[3]);
        }

        private void CompareEdges(float[] plane1, float[] plane2, PlaneSize size, Span<double> norms)
        {
            NormSum added = default,
                lost = default;
            for (int y = 0; y < size.Height; y++)
            {
                ReadOnlySpan<float> row1 = size.Row(plane1, y),
                    row2 = size.Row(plane2, y),
                    mean1 = size.Row(_mean1, y),
                    mean2 = size.Row(_mean2, y);
                for (int x = 0; x < row1.Length; x++)
                {
                    double change = ((1.0 + Math.Abs(row2[x] - mean2[x])) / (1.0 + Math.Abs(row1[x] - mean1[x]))) - 1.0;
                    added.Add(change);
                    lost.Add(-change);
                }
            }

            added.Store(size, out norms[1], out norms[4]);
            lost.Store(size, out norms[2], out norms[5]);
        }
    }

    // The 1-norm and the 4-norm of the positive values added.
    private struct NormSum
    {
        private double _first;
        private double _fourth;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Add(double value)
        {
            value = Math.Max(value, 0.0);
            _first += value;
            value *= value;
            _fourth += value * value;
        }

        public readonly void Store(PlaneSize size, out double first, out double fourth)
        {
            double share = 1.0 / ((double)size.Height * size.Width);
            first = share * _first;
            fourth = Math.Sqrt(Math.Sqrt(share * _fourth));
        }
    }
}
