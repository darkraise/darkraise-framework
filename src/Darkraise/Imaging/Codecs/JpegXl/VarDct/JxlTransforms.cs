// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_transforms-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// A varblock's dequantised coefficients to pixels (TransformToPixels), and its lowest frequencies from the DC image
// (LowestFrequenciesFromDC). Highway's MulAdd is fused, as in JxlDct.
internal sealed class JxlTransforms
{
    private const int BlockDim = 8;

    private static readonly float[] AfvBasis =
    [
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        (float)0.25,
        0.876902929799142f,
        0.2206518106944235f,
        -0.10140050393753763f,
        -0.1014005039375375f,
        0.2206518106944236f,
        -0.10140050393753777f,
        -0.10140050393753772f,
        -0.10140050393753763f,
        -0.10140050393753758f,
        -0.10140050393753769f,
        -0.1014005039375375f,
        -0.10140050393753768f,
        -0.10140050393753768f,
        -0.10140050393753759f,
        -0.10140050393753763f,
        -0.10140050393753741f,
        (float)0.0,
        (float)0.0,
        0.40670075830260755f,
        0.44444816619734445f,
        (float)0.0,
        (float)0.0,
        0.19574399372042936f,
        0.2929100136981264f,
        -0.40670075830260716f,
        -0.19574399372042872f,
        (float)0.0,
        0.11379074460448091f,
        -0.44444816619734384f,
        -0.29291001369812636f,
        -0.1137907446044814f,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        -0.21255748058288748f,
        0.3085497062849767f,
        (float)0.0,
        0.4706702258572536f,
        -0.1621205195722993f,
        (float)0.0,
        -0.21255748058287047f,
        -0.16212051957228327f,
        -0.47067022585725277f,
        -0.1464291867126764f,
        0.3085497062849487f,
        (float)0.0,
        -0.14642918671266536f,
        0.4251149611657548f,
        (float)0.0,
        -0.7071067811865474f,
        (float)0.0,
        (float)0.0,
        0.7071067811865476f,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        -0.4105377591765233f,
        0.6235485373547691f,
        -0.06435071657946274f,
        -0.06435071657946266f,
        0.6235485373547694f,
        -0.06435071657946284f,
        -0.0643507165794628f,
        -0.06435071657946274f,
        -0.06435071657946272f,
        -0.06435071657946279f,
        -0.06435071657946266f,
        -0.06435071657946277f,
        -0.06435071657946277f,
        -0.06435071657946273f,
        -0.06435071657946274f,
        -0.0643507165794626f,
        (float)0.0,
        (float)0.0,
        -0.4517556589999482f,
        0.15854503551840063f,
        (float)0.0,
        -0.04038515160822202f,
        0.0074182263792423875f,
        0.39351034269210167f,
        -0.45175565899994635f,
        0.007418226379244351f,
        0.1107416575309343f,
        0.08298163094882051f,
        0.15854503551839705f,
        0.3935103426921022f,
        0.0829816309488214f,
        -0.45175565899994796f,
        (float)0.0,
        (float)0.0,
        -0.304684750724869f,
        0.5112616136591823f,
        (float)0.0,
        (float)0.0,
        -0.290480129728998f,
        -0.06578701549142804f,
        0.304684750724884f,
        0.2904801297290076f,
        (float)0.0,
        -0.23889773523344604f,
        -0.5112616136592012f,
        0.06578701549142545f,
        0.23889773523345467f,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        0.3017929516615495f,
        0.25792362796341184f,
        (float)0.0,
        0.16272340142866204f,
        0.09520022653475037f,
        (float)0.0,
        0.3017929516615503f,
        0.09520022653475055f,
        -0.16272340142866173f,
        -0.35312385449816297f,
        0.25792362796341295f,
        (float)0.0,
        -0.3531238544981624f,
        -0.6035859033230976f,
        (float)0.0,
        (float)0.0,
        0.40824829046386274f,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        -0.4082482904638628f,
        -0.4082482904638635f,
        (float)0.0,
        (float)0.0,
        -0.40824829046386296f,
        (float)0.0,
        0.4082482904638634f,
        0.408248290463863f,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        0.1747866975480809f,
        0.0812611176717539f,
        (float)0.0,
        (float)0.0,
        -0.3675398009862027f,
        -0.307882213957909f,
        -0.17478669754808135f,
        0.3675398009862011f,
        (float)0.0,
        0.4826689115059883f,
        -0.08126111767175039f,
        0.30788221395790305f,
        -0.48266891150598584f,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        -0.21105601049335784f,
        0.18567180916109802f,
        (float)0.0,
        (float)0.0,
        0.49215859013738733f,
        -0.38525013709251915f,
        0.21105601049335806f,
        -0.49215859013738905f,
        (float)0.0,
        0.17419412659916217f,
        -0.18567180916109904f,
        0.3852501370925211f,
        -0.1741941265991621f,
        (float)0.0,
        (float)0.0,
        (float)0.0,
        -0.14266084808807264f,
        -0.3416446842253372f,
        (float)0.0,
        0.7367497537172237f,
        0.24627107722075148f,
        -0.08574019035519306f,
        -0.14266084808807344f,
        0.24627107722075137f,
        0.14883399227113567f,
        -0.04768680350229251f,
        -0.3416446842253373f,
        -0.08574019035519267f,
        -0.047686803502292804f,
        -0.14266084808807242f,
        (float)0.0,
        (float)0.0,
        -0.13813540350758585f,
        0.3302282550303788f,
        (float)0.0,
        0.08755115000587084f,
        -0.07946706605909573f,
        -0.4613374887461511f,
        -0.13813540350758294f,
        -0.07946706605910261f,
        0.49724647109535086f,
        0.12538059448563663f,
        0.3302282550303805f,
        -0.4613374887461554f,
        0.12538059448564315f,
        -0.13813540350758452f,
        (float)0.0,
        (float)0.0,
        -0.17437602599651067f,
        0.0702790691196284f,
        (float)0.0,
        -0.2921026642334881f,
        0.3623817333531167f,
        (float)0.0,
        -0.1743760259965108f,
        0.36238173335311646f,
        0.29210266423348785f,
        -0.4326608024727445f,
        0.07027906911962818f,
        (float)0.0,
        -0.4326608024727457f,
        0.34875205199302267f,
        (float)0.0,
        (float)0.0,
        0.11354987314994337f,
        -0.07417504595810355f,
        (float)0.0,
        0.19402893032594343f,
        -0.435190496523228f,
        0.21918684838857466f,
        0.11354987314994257f,
        -0.4351904965232251f,
        0.5550443808910661f,
        -0.25468277124066463f,
        -0.07417504595810233f,
        0.2191868483885728f,
        -0.25468277124066413f,
        0.1135498731499429f,
    ];

    private readonly float[] _block = new float[64];
    private readonly float[] _coeff = new float[16];
    private readonly float[] _temp = new float[64];
    private readonly float[] _llf = new float[32 * 32];
    private readonly float[] _scratch = new float[JxlDct.ScratchSize(256, 256)];

    // TransformToPixels: the coefficients at coefficients[offset] (overwritten) to pixels[pixelOffset], stride apart.
    public void ToPixels(
        JxlAcStrategyType strategy,
        float[] coefficients,
        int offset,
        float[] pixels,
        int pixelOffset,
        int stride
    )
    {
        float[] c = coefficients;
        int o = offset;
        switch (strategy)
        {
            case JxlAcStrategyType.Identity:
            {
                float block00 = c[o];
                float block01 = c[o + 1];
                float block10 = c[o + 8];
                float block11 = c[o + 9];
                Span<float> dcs =
                [
                    block00 + block01 + block10 + block11,
                    block00 + block01 - block10 - block11,
                    block00 - block01 + block10 - block11,
                    block00 - block01 - block10 + block11,
                ];
                for (int y = 0; y < 2; y++)
                {
                    for (int x = 0; x < 2; x++)
                    {
                        float blockDc = dcs[(y * 2) + x];
                        float residualSum = 0;
                        for (int iy = 0; iy < 4; iy++)
                        {
                            for (int ix = 0; ix < 4; ix++)
                            {
                                if (ix == 0 && iy == 0)
                                {
                                    continue;
                                }

                                residualSum += c[o + ((y + (iy * 2)) * 8) + x + (ix * 2)];
                            }
                        }

                        int center = pixelOffset + (((4 * y) + 1) * stride) + (4 * x) + 1;
                        pixels[center] = blockDc - (residualSum * (1.0f / 16));
                        for (int iy = 0; iy < 4; iy++)
                        {
                            for (int ix = 0; ix < 4; ix++)
                            {
                                if (ix == 1 && iy == 1)
                                {
                                    continue;
                                }

                                pixels[pixelOffset + (((y * 4) + iy) * stride) + (x * 4) + ix] =
                                    c[o + ((y + (iy * 2)) * 8) + x + (ix * 2)] + pixels[center];
                            }
                        }

                        pixels[pixelOffset + (y * 4 * stride) + (x * 4)] = c[o + ((y + 2) * 8) + x + 2] + pixels[center];
                    }
                }

                break;
            }

            case JxlAcStrategyType.Dct8X4:
            {
                float block0 = c[o];
                float block1 = c[o + 8];
                Span<float> dcs = [block0 + block1, block0 - block1];
                for (int x = 0; x < 2; x++)
                {
                    _block[0] = dcs[x];
                    for (int iy = 0; iy < 4; iy++)
                    {
                        for (int ix = 0; ix < 8; ix++)
                        {
                            if (ix == 0 && iy == 0)
                            {
                                continue;
                            }

                            _block[(iy * 8) + ix] = c[o + ((x + (iy * 2)) * 8) + ix];
                        }
                    }

                    JxlDct.ScaledIdct(8, 4, _block, 0, pixels, pixelOffset + (x * 4), stride, _scratch);
                }

                break;
            }

            case JxlAcStrategyType.Dct4X8:
            {
                float block0 = c[o];
                float block1 = c[o + 8];
                Span<float> dcs = [block0 + block1, block0 - block1];
                for (int y = 0; y < 2; y++)
                {
                    _block[0] = dcs[y];
                    for (int iy = 0; iy < 4; iy++)
                    {
                        for (int ix = 0; ix < 8; ix++)
                        {
                            if (ix == 0 && iy == 0)
                            {
                                continue;
                            }

                            _block[(iy * 8) + ix] = c[o + ((y + (iy * 2)) * 8) + ix];
                        }
                    }

                    JxlDct.ScaledIdct(4, 8, _block, 0, pixels, pixelOffset + (y * 4 * stride), stride, _scratch);
                }

                break;
            }

            case JxlAcStrategyType.Dct4X4:
            {
                float block00 = c[o];
                float block01 = c[o + 1];
                float block10 = c[o + 8];
                float block11 = c[o + 9];
                Span<float> dcs =
                [
                    block00 + block01 + block10 + block11,
                    block00 + block01 - block10 - block11,
                    block00 - block01 + block10 - block11,
                    block00 - block01 - block10 + block11,
                ];
                for (int y = 0; y < 2; y++)
                {
                    for (int x = 0; x < 2; x++)
                    {
                        _block[0] = dcs[(y * 2) + x];
                        for (int iy = 0; iy < 4; iy++)
                        {
                            for (int ix = 0; ix < 4; ix++)
                            {
                                if (ix == 0 && iy == 0)
                                {
                                    continue;
                                }

                                _block[(iy * 4) + ix] = c[o + ((y + (iy * 2)) * 8) + x + (ix * 2)];
                            }
                        }

                        JxlDct.ScaledIdct(4, 4, _block, 0, pixels, pixelOffset + (y * 4 * stride) + (x * 4), stride, _scratch);
                    }
                }

                break;
            }

            case JxlAcStrategyType.Dct2X2:
            {
                Array.Copy(c, o, _block, 0, 64);
                Idct2TopBlock(2, _block);
                Idct2TopBlock(4, _block);
                Idct2TopBlock(8, _block);
                for (int y = 0; y < BlockDim; y++)
                {
                    Array.Copy(_block, y * BlockDim, pixels, pixelOffset + (y * stride), BlockDim);
                }

                break;
            }

            case JxlAcStrategyType.Afv0:
            case JxlAcStrategyType.Afv1:
            case JxlAcStrategyType.Afv2:
            case JxlAcStrategyType.Afv3:
                AfvToPixels(strategy - JxlAcStrategyType.Afv0, c, o, pixels, pixelOffset, stride);
                break;

            default:
            {
                int rows = 8 * JxlAcStrategy.CoveredBlocksY(strategy);
                int cols = 8 * JxlAcStrategy.CoveredBlocksX(strategy);
                JxlDct.ScaledIdct(rows, cols, c, o, pixels, pixelOffset, stride, _scratch);
                break;
            }
        }
    }

    // LowestFrequenciesFromDC: the varblock's DC samples at dc[dcOffset], dcStride apart, to its lowest frequencies at
    // llf[llfOffset].
    public void LowestFrequenciesFromDc(
        JxlAcStrategyType strategy,
        float[] dc,
        int dcOffset,
        int dcStride,
        float[] llf,
        int llfOffset
    )
    {
        int rows = JxlAcStrategy.CoveredBlocksY(strategy);
        int cols = JxlAcStrategy.CoveredBlocksX(strategy);
        if (strategy is < JxlAcStrategyType.Dct16X16 or (>= JxlAcStrategyType.Dct4X8 and <= JxlAcStrategyType.Afv3))
        {
            llf[llfOffset] = dc[dcOffset];
            return;
        }

        // ReinterpretingDCT<8 rows, 8 cols, rows, cols, rows, cols>.
        int stride = 8 * Math.Max(rows, cols);
        JxlDct.ScaledDct(rows, cols, dc, dcOffset, dcStride, _llf, 0, _scratch, 0);
        if (rows < cols)
        {
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < cols; x++)
                {
                    llf[llfOffset + (y * stride) + x] =
                        _llf[(y * cols) + x]
                        * JxlDctScales.Resample(rows, 8 * rows, y)
                        * JxlDctScales.Resample(cols, 8 * cols, x);
                }
            }
        }
        else
        {
            for (int y = 0; y < cols; y++)
            {
                for (int x = 0; x < rows; x++)
                {
                    llf[llfOffset + (y * stride) + x] =
                        _llf[(y * rows) + x]
                        * JxlDctScales.Resample(cols, 8 * cols, y)
                        * JxlDctScales.Resample(rows, 8 * rows, x);
                }
            }
        }
    }

    // IDCT2TopBlock<S>: the top S x S corner of an 8 x 8 block, in place.
    private void Idct2TopBlock(int s, float[] block)
    {
        int half = s / 2;
        for (int y = 0; y < half; y++)
        {
            for (int x = 0; x < half; x++)
            {
                float c00 = block[(y * BlockDim) + x];
                float c01 = block[(y * BlockDim) + half + x];
                float c10 = block[((y + half) * BlockDim) + x];
                float c11 = block[((y + half) * BlockDim) + half + x];
                _temp[(y * 2 * BlockDim) + (x * 2)] = c00 + c01 + c10 + c11;
                _temp[(y * 2 * BlockDim) + (x * 2) + 1] = c00 + c01 - c10 - c11;
                _temp[(((y * 2) + 1) * BlockDim) + (x * 2)] = c00 - c01 + c10 - c11;
                _temp[(((y * 2) + 1) * BlockDim) + (x * 2) + 1] = c00 - c01 - c10 + c11;
            }
        }

        for (int y = 0; y < s; y++)
        {
            Array.Copy(_temp, y * BlockDim, block, y * BlockDim, s);
        }
    }

    // AFVTransformToPixels<kind>.
    private void AfvToPixels(int kind, float[] c, int o, float[] pixels, int pixelOffset, int stride)
    {
        int afvX = kind & 1;
        int afvY = kind / 2;
        float block00 = c[o];
        float block01 = c[o + 1];
        float block10 = c[o + 8];
        float dcs0 = (block00 + block10 + block01) * 4.0f;
        float dcs1 = block00 + block10 - block01;
        float dcs2 = block00 - block10;
        _coeff[0] = dcs0;
        for (int iy = 0; iy < 4; iy++)
        {
            for (int ix = 0; ix < 4; ix++)
            {
                if (ix == 0 && iy == 0)
                {
                    continue;
                }

                _coeff[(iy * 4) + ix] = c[o + (iy * 2 * 8) + (ix * 2)];
            }
        }

        // AFVIDCT4x4.
        for (int i = 0; i < 16; i++)
        {
            float pixel = 0;
            for (int j = 0; j < 16; j++)
            {
                pixel = MathF.FusedMultiplyAdd(_coeff[j], AfvBasis[(j * 16) + i], pixel);
            }

            _block[i] = pixel;
        }

        for (int iy = 0; iy < 4; iy++)
        {
            for (int ix = 0; ix < 4; ix++)
            {
                pixels[pixelOffset + ((iy + (afvY * 4)) * stride) + (afvX * 4) + ix] = _block[
                    ((afvY == 1 ? 3 - iy : iy) * 4) + (afvX == 1 ? 3 - ix : ix)
                ];
            }
        }

        _block[0] = dcs1;
        for (int iy = 0; iy < 4; iy++)
        {
            for (int ix = 0; ix < 4; ix++)
            {
                if (ix == 0 && iy == 0)
                {
                    continue;
                }

                _block[(iy * 4) + ix] = c[o + (iy * 2 * 8) + (ix * 2) + 1];
            }
        }

        JxlDct.ScaledIdct(4, 4, _block, 0, pixels, pixelOffset + (afvY * 4 * stride) + (afvX == 1 ? 0 : 4), stride, _scratch);
        _block[0] = dcs2;
        for (int iy = 0; iy < 4; iy++)
        {
            for (int ix = 0; ix < 8; ix++)
            {
                if (ix == 0 && iy == 0)
                {
                    continue;
                }

                _block[(iy * 8) + ix] = c[o + (((1 + (iy * 2)) * 8) + ix)];
            }
        }

        JxlDct.ScaledIdct(4, 8, _block, 0, pixels, pixelOffset + ((afvY == 1 ? 0 : 4) * stride), stride, _scratch);
    }
}
