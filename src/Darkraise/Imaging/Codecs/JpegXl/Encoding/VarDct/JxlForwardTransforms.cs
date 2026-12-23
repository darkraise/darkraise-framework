// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_transforms-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The forward transforms, one instance per thread: it owns their scratch.
internal sealed class JxlForwardTransforms
{
    private const int BlockDim = 8;

    // k4x4AFVBasisTranspose: for each pixel, its share of the sixteen coefficients.
    private static readonly float[] AfvBasis =
    [
        0.25f,
        0.8769029297991420f,
        0f,
        0f,
        0f,
        -0.4105377591765233f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0.25f,
        0.2206518106944235f,
        0f,
        0f,
        -0.7071067811865474f,
        0.6235485373547691f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0.25f,
        -0.1014005039375376f,
        0.4067007583026075f,
        -0.2125574805828875f,
        0f,
        -0.0643507165794627f,
        -0.4517556589999482f,
        -0.3046847507248690f,
        0.3017929516615495f,
        0.4082482904638627f,
        0.1747866975480809f,
        -0.2110560104933578f,
        -0.1426608480880726f,
        -0.1381354035075859f,
        -0.1743760259965107f,
        0.1135498731499434f,
        0.25f,
        -0.1014005039375375f,
        0.4444481661973445f,
        0.3085497062849767f,
        0f,
        -0.0643507165794627f,
        0.1585450355184006f,
        0.5112616136591823f,
        0.2579236279634118f,
        0f,
        0.0812611176717539f,
        0.1856718091610980f,
        -0.3416446842253372f,
        0.3302282550303788f,
        0.0702790691196284f,
        -0.0741750459581035f,
        0.25f,
        0.2206518106944236f,
        0f,
        0f,
        0.7071067811865476f,
        0.6235485373547694f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0f,
        0.25f,
        -0.1014005039375378f,
        0f,
        0.4706702258572536f,
        0f,
        -0.0643507165794628f,
        -0.0403851516082220f,
        0f,
        0.1627234014286620f,
        0f,
        0f,
        0f,
        0.7367497537172237f,
        0.0875511500058708f,
        -0.2921026642334881f,
        0.1940289303259434f,
        0.25f,
        -0.1014005039375377f,
        0.1957439937204294f,
        -0.1621205195722993f,
        0f,
        -0.0643507165794628f,
        0.0074182263792424f,
        -0.2904801297289980f,
        0.0952002265347504f,
        0f,
        -0.3675398009862027f,
        0.4921585901373873f,
        0.2462710772207515f,
        -0.0794670660590957f,
        0.3623817333531167f,
        -0.4351904965232280f,
        0.25f,
        -0.1014005039375376f,
        0.2929100136981264f,
        0f,
        0f,
        -0.0643507165794627f,
        0.3935103426921017f,
        -0.0657870154914280f,
        0f,
        -0.4082482904638628f,
        -0.3078822139579090f,
        -0.3852501370925192f,
        -0.0857401903551931f,
        -0.4613374887461511f,
        0f,
        0.2191868483885747f,
        0.25f,
        -0.1014005039375376f,
        -0.4067007583026072f,
        -0.2125574805828705f,
        0f,
        -0.0643507165794627f,
        -0.4517556589999464f,
        0.3046847507248840f,
        0.3017929516615503f,
        -0.4082482904638635f,
        -0.1747866975480813f,
        0.2110560104933581f,
        -0.1426608480880734f,
        -0.1381354035075829f,
        -0.1743760259965108f,
        0.1135498731499426f,
        0.25f,
        -0.1014005039375377f,
        -0.1957439937204287f,
        -0.1621205195722833f,
        0f,
        -0.0643507165794628f,
        0.0074182263792444f,
        0.2904801297290076f,
        0.0952002265347505f,
        0f,
        0.3675398009862011f,
        -0.4921585901373891f,
        0.2462710772207514f,
        -0.0794670660591026f,
        0.3623817333531165f,
        -0.4351904965232251f,
        0.25f,
        -0.1014005039375375f,
        0f,
        -0.4706702258572528f,
        0f,
        -0.0643507165794627f,
        0.1107416575309343f,
        0f,
        -0.1627234014286617f,
        0f,
        0f,
        0f,
        0.1488339922711357f,
        0.4972464710953509f,
        0.2921026642334879f,
        0.5550443808910661f,
        0.25f,
        -0.1014005039375377f,
        0.1137907446044809f,
        -0.1464291867126764f,
        0f,
        -0.0643507165794628f,
        0.0829816309488205f,
        -0.2388977352334460f,
        -0.3531238544981630f,
        -0.4082482904638630f,
        0.4826689115059883f,
        0.1741941265991622f,
        -0.0476868035022925f,
        0.1253805944856366f,
        -0.4326608024727445f,
        -0.2546827712406646f,
        0.25f,
        -0.1014005039375377f,
        -0.4444481661973438f,
        0.3085497062849487f,
        0f,
        -0.0643507165794628f,
        0.1585450355183970f,
        -0.5112616136592012f,
        0.2579236279634129f,
        0f,
        -0.0812611176717504f,
        -0.1856718091610990f,
        -0.3416446842253373f,
        0.3302282550303805f,
        0.0702790691196282f,
        -0.0741750459581023f,
        0.25f,
        -0.1014005039375376f,
        -0.2929100136981264f,
        0f,
        0f,
        -0.0643507165794627f,
        0.3935103426921022f,
        0.0657870154914254f,
        0f,
        0.4082482904638634f,
        0.3078822139579031f,
        0.3852501370925211f,
        -0.0857401903551927f,
        -0.4613374887461554f,
        0f,
        0.2191868483885728f,
        0.25f,
        -0.1014005039375376f,
        -0.1137907446044814f,
        -0.1464291867126654f,
        0f,
        -0.0643507165794627f,
        0.0829816309488214f,
        0.2388977352334547f,
        -0.3531238544981624f,
        0.4082482904638630f,
        -0.4826689115059858f,
        -0.1741941265991621f,
        -0.0476868035022928f,
        0.1253805944856431f,
        -0.4326608024727457f,
        -0.2546827712406641f,
        0.25f,
        -0.1014005039375374f,
        0f,
        0.4251149611657548f,
        0f,
        -0.0643507165794626f,
        -0.4517556589999480f,
        0f,
        -0.6035859033230976f,
        0f,
        0f,
        0f,
        -0.1426608480880724f,
        -0.1381354035075845f,
        0.3487520519930227f,
        0.1135498731499429f,
    ];

    private readonly float[] _block = new float[64];

    private float[] _scratch = new float[JxlForwardDct.ScratchSize(64, 64)];

    // TransformFromPixels: the block at pixels[pixelOffset], stride apart, to its coefficients in the natural layout of
    // the strategy, 64 per covered block. coefficients and pixels must not overlap.
    public void FromPixels(
        JxlAcStrategyType strategy,
        ReadOnlySpan<float> pixels,
        int pixelOffset,
        int stride,
        Span<float> coefficients
    )
    {
        int rows = JxlAcStrategy.CoveredBlocksY(strategy) * BlockDim;
        int cols = JxlAcStrategy.CoveredBlocksX(strategy) * BlockDim;
        pixels = pixels.Slice(pixelOffset, ((rows - 1) * stride) + cols);
        coefficients = coefficients[..(rows * cols)];
        switch (strategy)
        {
            case JxlAcStrategyType.Identity:
                Identity(pixels, stride, coefficients);
                break;
            case JxlAcStrategyType.Dct2X2:
                Average2X2(8, pixels, stride, coefficients);
                Average2X2(4, coefficients, BlockDim, coefficients);
                Average2X2(2, coefficients, BlockDim, coefficients);
                break;
            case JxlAcStrategyType.Dct4X4:
                Dct4X4(pixels, stride, coefficients);
                break;
            case JxlAcStrategyType.Dct4X8:
                TwoHalves(4, 8, pixels, 4 * stride, stride, coefficients);
                break;
            case JxlAcStrategyType.Dct8X4:
                TwoHalves(8, 4, pixels, 4, stride, coefficients);
                break;
            case JxlAcStrategyType.Afv0 or JxlAcStrategyType.Afv1 or JxlAcStrategyType.Afv2 or JxlAcStrategyType.Afv3:
                Afv(strategy - JxlAcStrategyType.Afv0, pixels, stride, coefficients);
                break;
            default:
                JxlForwardDct.Forward(rows, cols, pixels, stride, coefficients, Scratch(rows, cols));
                break;
        }
    }

    // DCFromLowestFrequencies: a transform's coefficients to the DC of each block it covers, dcStride apart.
    public void DcFromLowestFrequencies(
        JxlAcStrategyType strategy,
        ReadOnlySpan<float> coefficients,
        Span<float> dc,
        int dcOffset,
        int dcStride
    )
    {
        int rows = JxlAcStrategy.CoveredBlocksY(strategy);
        int cols = JxlAcStrategy.CoveredBlocksX(strategy);
        if (rows == 1 && cols == 1)
        {
            dc[dcOffset] = coefficients[0];
            return;
        }

        // ReinterpretingIDCT: the lowest frequencies are those of a transform with one sample per block. The longer side
        // lies along the rows of coefficients.
        int shorter = Math.Min(rows, cols);
        int longer = Math.Max(rows, cols);
        Span<float> block = stackalloc float[shorter * longer];
        for (int y = 0; y < shorter; y++)
        {
            float scaleY = JxlDctScales.Resample(shorter * BlockDim, shorter, y);
            ReadOnlySpan<float> source = coefficients.Slice(y * longer * BlockDim, longer);
            for (int x = 0; x < longer; x++)
            {
                block[(y * longer) + x] = source[x] * scaleY * JxlDctScales.Resample(longer * BlockDim, longer, x);
            }
        }

        JxlForwardDct.Inverse(rows, cols, block, dc[dcOffset..], dcStride, Scratch(rows, cols));
    }

    private Span<float> Scratch(int rows, int cols)
    {
        int size = JxlForwardDct.ScratchSize(rows, cols);
        if (_scratch.Length < size)
        {
            _scratch = new float[size];
        }

        return _scratch;
    }

    // Four 4x4 blocks: each one's mean, and its other samples less the one at (1, 1). Interleaved, coefficient (x, y) of
    // block (bx, by) lies at (bx + 2x, by + 2y).
    private static void Identity(ReadOnlySpan<float> pixels, int stride, Span<float> coefficients)
    {
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                ReadOnlySpan<float> block = pixels[((y * 4 * stride) + (x * 4))..];
                float sum = 0;
                for (int iy = 0; iy < 4; iy++)
                {
                    for (int ix = 0; ix < 4; ix++)
                    {
                        sum += block[(iy * stride) + ix];
                    }
                }

                float centre = block[stride + 1];
                for (int iy = 0; iy < 4; iy++)
                {
                    for (int ix = 0; ix < 4; ix++)
                    {
                        coefficients[((y + (iy * 2)) * 8) + x + (ix * 2)] = block[(iy * stride) + ix] - centre;
                    }
                }

                coefficients[((y + 2) * 8) + x + 2] = coefficients[(y * 8) + x];
                coefficients[(y * 8) + x] = sum * (1.0f / 16);
            }
        }

        Average4(coefficients);
    }

    // DCT2TopBlock: the size x size corner as 2x2 averages and differences, one quarter of the corner each.
    private static void Average2X2(int size, ReadOnlySpan<float> block, int stride, Span<float> coefficients)
    {
        Span<float> result = stackalloc float[64];
        int half = size / 2;
        for (int y = 0; y < half; y++)
        {
            for (int x = 0; x < half; x++)
            {
                float c00 = block[(y * 2 * stride) + (x * 2)];
                float c01 = block[(y * 2 * stride) + (x * 2) + 1];
                float c10 = block[(((y * 2) + 1) * stride) + (x * 2)];
                float c11 = block[(((y * 2) + 1) * stride) + (x * 2) + 1];
                result[(y * BlockDim) + x] = (c00 + c01 + c10 + c11) * 0.25f;
                result[(y * BlockDim) + half + x] = (c00 + c01 - c10 - c11) * 0.25f;
                result[((y + half) * BlockDim) + x] = (c00 - c01 + c10 - c11) * 0.25f;
                result[((y + half) * BlockDim) + half + x] = (c00 - c01 - c10 + c11) * 0.25f;
            }
        }

        for (int y = 0; y < size; y++)
        {
            result.Slice(y * BlockDim, size).CopyTo(coefficients[(y * BlockDim)..]);
        }
    }

    private void Dct4X4(ReadOnlySpan<float> pixels, int stride, Span<float> coefficients)
    {
        Span<float> scratch = Scratch(4, 4);
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                JxlForwardDct.Forward(4, 4, pixels[((y * 4 * stride) + (x * 4))..], stride, _block, scratch);
                for (int iy = 0; iy < 4; iy++)
                {
                    for (int ix = 0; ix < 4; ix++)
                    {
                        coefficients[((y + (iy * 2)) * 8) + x + (ix * 2)] = _block[(iy * 4) + ix];
                    }
                }
            }
        }

        Average4(coefficients);
    }

    // DCT4X8 and DCT8X4: the rows of the two halves alternate, and their means become a sum and a difference.
    private void TwoHalves(int rows, int cols, ReadOnlySpan<float> pixels, int secondHalf, int stride, Span<float> coefficients)
    {
        Span<float> scratch = Scratch(rows, cols);
        for (int half = 0; half < 2; half++)
        {
            JxlForwardDct.Forward(rows, cols, pixels[(half * secondHalf)..], stride, _block, scratch);
            for (int y = 0; y < 4; y++)
            {
                _block.AsSpan(y * 8, 8).CopyTo(coefficients[((half + (y * 2)) * 8)..]);
            }
        }

        float block0 = coefficients[0];
        float block1 = coefficients[8];
        coefficients[0] = (block0 + block1) * 0.5f;
        coefficients[8] = (block0 - block1) * 0.5f;
    }

    // The means of four interleaved blocks, as a 2x2 transform of their own.
    private static void Average4(Span<float> coefficients)
    {
        float block00 = coefficients[0];
        float block01 = coefficients[1];
        float block10 = coefficients[8];
        float block11 = coefficients[9];
        coefficients[0] = (block00 + block01 + block10 + block11) * 0.25f;
        coefficients[1] = (block00 + block01 - block10 - block11) * 0.25f;
        coefficients[8] = (block00 - block01 + block10 - block11) * 0.25f;
        coefficients[9] = (block00 - block01 - block10 + block11) * 0.25f;
    }

    // AFVTransformFromPixels: one 4x4 corner in the AFV basis at the even columns of the even rows, the 4x4 block beside
    // it at the odd columns, and the other 4x8 half on the odd rows.
    private void Afv(int kind, ReadOnlySpan<float> pixels, int stride, Span<float> coefficients)
    {
        int afvX = kind & 1;
        int afvY = kind / 2;
        Span<float> corner = stackalloc float[16];
        for (int iy = 0; iy < 4; iy++)
        {
            for (int ix = 0; ix < 4; ix++)
            {
                corner[((afvY == 1 ? 3 - iy : iy) * 4) + (afvX == 1 ? 3 - ix : ix)] = pixels[
                    ((iy + (4 * afvY)) * stride) + ix + (4 * afvX)
                ];
            }
        }

        Span<float> transformed = stackalloc float[16];
        AfvDct4X4(corner, transformed);
        JxlForwardDct.Forward(4, 4, pixels[((afvY * 4 * stride) + (afvX == 1 ? 0 : 4))..], stride, _block, Scratch(4, 4));
        for (int iy = 0; iy < 4; iy++)
        {
            for (int ix = 0; ix < 4; ix++)
            {
                coefficients[(iy * 2 * 8) + (ix * 2)] = transformed[(iy * 4) + ix];
                coefficients[(iy * 2 * 8) + (ix * 2) + 1] = _block[(iy * 4) + ix];
            }
        }

        JxlForwardDct.Forward(4, 8, pixels[((afvY == 1 ? 0 : 4) * stride)..], stride, _block, Scratch(4, 8));
        for (int iy = 0; iy < 4; iy++)
        {
            _block.AsSpan(iy * 8, 8).CopyTo(coefficients[((1 + (iy * 2)) * 8)..]);
        }

        float block00 = coefficients[0] * 0.25f;
        float block01 = coefficients[1];
        float block10 = coefficients[8];
        coefficients[0] = (block00 + block01 + (2 * block10)) * 0.25f;
        coefficients[1] = (block00 - block01) * 0.5f;
        coefficients[8] = (block00 + block01 - (2 * block10)) * 0.25f;
    }

    private static void AfvDct4X4(ReadOnlySpan<float> pixels, Span<float> coefficients)
    {
        ref float basis = ref MemoryMarshal.GetArrayDataReference(AfvBasis);
        JxlFloat8 low = JxlFloat8.Splat(0);
        JxlFloat8 high = low;
        for (int i = 0; i < 16; i++)
        {
            JxlFloat8 pixel = JxlFloat8.Splat(pixels[i]);
            low = JxlFloat8.MulAdd(pixel, JxlFloat8.Load(ref basis, (nuint)(i * 16)), low);
            high = JxlFloat8.MulAdd(pixel, JxlFloat8.Load(ref basis, (nuint)((i * 16) + 8)), high);
        }

        JxlFloat8.Store(low, coefficients);
        JxlFloat8.Store(high, coefficients[8..]);
    }
}
