// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_transforms-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The inverse transforms up to 64x64 as the encoder's searches use them: JxlTransforms' values with a multiply-add that
// rounds twice (JxlFloat8). One instance per thread: it owns the scratch.
internal sealed class JxlInverseTransforms
{
    private const int BlockDim = 8;

    // k4x4AFVBasis: for each coefficient, its share of the sixteen pixels.
    private static readonly float[] AfvBasis = CreateAfvBasis();

    private readonly float[] _block = new float[32];
    private readonly float[] _scratch = new float[JxlForwardDct.ScratchSize(64, 64)];

    // TransformToPixels: coefficients, overwritten, to pixels, stride apart. The two must not overlap.
    public void ToPixels(JxlAcStrategyType strategy, Span<float> coefficients, Span<float> pixels, int stride)
    {
        switch (strategy)
        {
            case JxlAcStrategyType.Identity:
                Identity(coefficients, pixels, stride);
                break;
            case JxlAcStrategyType.Dct2X2:
                Expand2X2(2, coefficients, BlockDim, coefficients);
                Expand2X2(4, coefficients, BlockDim, coefficients);
                Expand2X2(8, coefficients, stride, pixels);
                break;
            case JxlAcStrategyType.Dct4X4:
                Dct4X4(coefficients, pixels, stride);
                break;
            case JxlAcStrategyType.Dct4X8:
                TwoHalves(4, 8, coefficients, pixels, 4 * stride, stride);
                break;
            case JxlAcStrategyType.Dct8X4:
                TwoHalves(8, 4, coefficients, pixels, 4, stride);
                break;
            case JxlAcStrategyType.Afv0 or JxlAcStrategyType.Afv1 or JxlAcStrategyType.Afv2 or JxlAcStrategyType.Afv3:
                Afv(strategy - JxlAcStrategyType.Afv0, coefficients, pixels, stride);
                break;
            default:
                JxlForwardDct.Inverse(
                    JxlAcStrategy.CoveredBlocksY(strategy) * BlockDim,
                    JxlAcStrategy.CoveredBlocksX(strategy) * BlockDim,
                    coefficients,
                    pixels,
                    stride,
                    _scratch
                );
                break;
        }
    }

    // Four interleaved 4x4 blocks of samples less the one at (1, 1), which the block's mean gives back.
    private static void Identity(ReadOnlySpan<float> coefficients, Span<float> pixels, int stride)
    {
        Span<float> means = stackalloc float[4];
        Means(coefficients, means);
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                float residuals = 0;
                for (int i = 1; i < 16; i++)
                {
                    residuals += coefficients[((y + (i / 4 * 2)) * 8) + x + (i % 4 * 2)];
                }

                Span<float> block = pixels[((y * 4 * stride) + (x * 4))..];
                float centre = means[(y * 2) + x] - (residuals * (1.0f / 16));
                for (int iy = 0; iy < 4; iy++)
                {
                    for (int ix = 0; ix < 4; ix++)
                    {
                        block[(iy * stride) + ix] = coefficients[((y + (iy * 2)) * 8) + x + (ix * 2)] + centre;
                    }
                }

                // The mean's place holds no residual, so the first sample's is kept at (1, 1).
                block[0] = coefficients[((y + 2) * 8) + x + 2] + centre;
                block[stride + 1] = centre;
            }
        }
    }

    // IDCT2TopBlock: the size x size corner from 2x2 averages and differences.
    private static void Expand2X2(int size, ReadOnlySpan<float> block, int stride, Span<float> to)
    {
        Span<float> result = stackalloc float[64];
        int half = size / 2;
        for (int y = 0; y < half; y++)
        {
            for (int x = 0; x < half; x++)
            {
                float c00 = block[(y * BlockDim) + x];
                float c01 = block[(y * BlockDim) + half + x];
                float c10 = block[((y + half) * BlockDim) + x];
                float c11 = block[((y + half) * BlockDim) + half + x];
                result[(y * 2 * BlockDim) + (x * 2)] = c00 + c01 + c10 + c11;
                result[(y * 2 * BlockDim) + (x * 2) + 1] = c00 + c01 - c10 - c11;
                result[(((y * 2) + 1) * BlockDim) + (x * 2)] = c00 - c01 + c10 - c11;
                result[(((y * 2) + 1) * BlockDim) + (x * 2) + 1] = c00 - c01 - c10 + c11;
            }
        }

        for (int y = 0; y < size; y++)
        {
            result.Slice(y * BlockDim, size).CopyTo(to[(y * stride)..]);
        }
    }

    private void Dct4X4(ReadOnlySpan<float> coefficients, Span<float> pixels, int stride)
    {
        Span<float> means = stackalloc float[4];
        Means(coefficients, means);
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                Interleaved4X4(coefficients[((y * 8) + x)..], means[(y * 2) + x], pixels[((y * 4 * stride) + (x * 4))..], stride);
            }
        }
    }

    // The 4x4 block at every second column of every second row, its mean apart.
    private void Interleaved4X4(ReadOnlySpan<float> coefficients, float mean, Span<float> pixels, int stride)
    {
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                _block[(y * 4) + x] = coefficients[(y * 16) + (x * 2)];
            }
        }

        _block[0] = mean;
        JxlForwardDct.Inverse(4, 4, _block, pixels, stride, _scratch);
    }

    // DCT4X8 and DCT8X4: the rows of the two halves alternate, and their means are a sum and a difference.
    private void TwoHalves(int rows, int cols, ReadOnlySpan<float> coefficients, Span<float> pixels, int secondHalf, int stride)
    {
        Half(rows, cols, coefficients, coefficients[0] + coefficients[8], pixels, stride);
        Half(rows, cols, coefficients[8..], coefficients[0] - coefficients[8], pixels[secondHalf..], stride);
    }

    // A half of 32 samples from every second row, its mean apart.
    private void Half(int rows, int cols, ReadOnlySpan<float> coefficients, float mean, Span<float> pixels, int stride)
    {
        for (int y = 0; y < 4; y++)
        {
            coefficients.Slice(y * 16, 8).CopyTo(_block.AsSpan(y * 8));
        }

        _block[0] = mean;
        JxlForwardDct.Inverse(rows, cols, _block, pixels, stride, _scratch);
    }

    // The means of four interleaved blocks from their 2x2 transform.
    private static void Means(ReadOnlySpan<float> coefficients, Span<float> means)
    {
        float block00 = coefficients[0];
        float block01 = coefficients[1];
        float block10 = coefficients[8];
        float block11 = coefficients[9];
        means[0] = block00 + block01 + block10 + block11;
        means[1] = block00 + block01 - block10 - block11;
        means[2] = block00 - block01 + block10 - block11;
        means[3] = block00 - block01 - block10 + block11;
    }

    // AFVTransformToPixels: the parts JxlForwardTransforms.Afv describes, back to their corners.
    private void Afv(int kind, ReadOnlySpan<float> coefficients, Span<float> pixels, int stride)
    {
        int afvX = kind & 1;
        int afvY = kind / 2;
        float block00 = coefficients[0];
        float block01 = coefficients[1];
        float block10 = coefficients[8];
        Span<float> corner = stackalloc float[16];
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                corner[(y * 4) + x] = coefficients[(y * 16) + (x * 2)];
            }
        }

        corner[0] = (block00 + block10 + block01) * 4.0f;
        Span<float> samples = stackalloc float[16];
        AfvInverse4X4(corner, samples);
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                pixels[((y + (afvY * 4)) * stride) + (afvX * 4) + x] = samples[
                    ((afvY == 1 ? 3 - y : y) * 4) + (afvX == 1 ? 3 - x : x)
                ];
            }
        }

        Interleaved4X4(
            coefficients[1..],
            block00 + block10 - block01,
            pixels[((afvY * 4 * stride) + (afvX == 1 ? 0 : 4))..],
            stride
        );
        Half(4, 8, coefficients[8..], block00 - block10, pixels[((afvY == 1 ? 0 : 4) * stride)..], stride);
    }

    // AFVIDCT4x4.
    private static void AfvInverse4X4(ReadOnlySpan<float> coefficients, Span<float> pixels)
    {
        ref float basis = ref MemoryMarshal.GetArrayDataReference(AfvBasis);
        JxlFloat8 low = JxlFloat8.Splat(0);
        JxlFloat8 high = low;
        for (int i = 0; i < 16; i++)
        {
            JxlFloat8 coefficient = JxlFloat8.Splat(coefficients[i]);
            low = JxlFloat8.MulAdd(coefficient, JxlFloat8.Load(ref basis, (nuint)(i * 16)), low);
            high = JxlFloat8.MulAdd(coefficient, JxlFloat8.Load(ref basis, (nuint)((i * 16) + 8)), high);
        }

        JxlFloat8.Store(low, pixels);
        JxlFloat8.Store(high, pixels[8..]);
    }

    // The basis is orthogonal, so the forward transform of a corner with one pixel set holds that pixel's shares. The mean
    // is stored apart; its share is a quarter for all.
    private static float[] CreateAfvBasis()
    {
        var basis = new float[256];
        basis.AsSpan(0, 16).Fill(0.25f);
        var forward = new JxlForwardTransforms();
        Span<float> pixels = stackalloc float[64];
        Span<float> coefficients = stackalloc float[64];
        for (int pixel = 0; pixel < 16; pixel++)
        {
            pixels.Clear();
            pixels[(pixel / 4 * BlockDim) + (pixel % 4)] = 1;
            forward.FromPixels(JxlAcStrategyType.Afv0, pixels, 0, BlockDim, coefficients);
            for (int i = 1; i < 16; i++)
            {
                basis[(i * 16) + pixel] = coefficients[(i / 4 * 16) + (i % 4 * 2)];
            }
        }

        return basis;
    }
}
