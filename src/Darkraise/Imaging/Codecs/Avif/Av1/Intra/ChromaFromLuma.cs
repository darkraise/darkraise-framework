// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/cfl.c, av1/common/cfl.h, av1/common/enums.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Intra;

// UV_PREDICTION_MODE, in libaom's order: the intra modes, then UV_CFL_PRED.
internal enum UvPredictionMode
{
    Dc,
    V,
    H,
    D45,
    D135,
    D113,
    D157,
    D203,
    D67,
    Smooth,
    SmoothV,
    SmoothH,
    Paeth,
    Cfl,
}

// CFL_CTX of one block: the reconstructed luma subsampled to the chroma grid in Q3 (cfl_store), padded to the chroma
// transform (cfl_pad), its average subtracted (subtract_average), and the chroma prediction DC_PRED plus alpha times
// that AC (cfl_predict). One port on ushort samples follows libaom's high-bit-depth path, which at 8 bits equals its
// low-bit-depth one. Store takes the offsets as given: a block with a side of 4 at a subsampled layout would need
// sub8x8_adjust_offset's, and the encoder codes no such block with chroma.
internal sealed class ChromaFromLuma(int subX, int subY)
{
    // CFL_BUF_LINE: the buffers' stride, the widest chroma transform CfL predicts.
    internal const int BufferLine = 32;

    // The largest |alpha_q3|: CFL_ALPHABET_SIZE magnitudes, 1 to 16.
    internal const int MaxAlpha = 16;

    // CFL_JOINT_SIGNS: the sign pairs but (zero, zero).
    internal const int JointSigns = 8;

    // CFL_ALPHABET_SIZE.
    internal const int AlphabetSize = 16;

    private const int Signs = 3;
    private const int SignZero = 0;
    private const int SignNegative = 1;
    private const int SignPositive = 2;

    private readonly ushort[] _luma = new ushort[BufferLine * BufferLine];
    private readonly short[] _ac = new short[BufferLine * BufferLine];
    private int _width;
    private int _height;
    private bool _computed;

    // recon_buf_q3, stride BufferLine.
    internal ReadOnlySpan<ushort> Luma => _luma;

    // ac_buf_q3, stride BufferLine.
    internal ReadOnlySpan<short> Ac => _ac;

    // cfl_store_tx: the luma transform block at (row, col) in 4x4 units of the block, whose reconstruction starts at
    // offset in luma.
    internal void Store(ReadOnlySpan<ushort> luma, int offset, int stride, int row, int col, TxSize txSize)
    {
        int width = TxSizes.Width(txSize);
        int height = TxSizes.Height(txSize);
        int storeRow = row << (2 - subY);
        int storeCol = col << (2 - subX);
        int storeHeight = height >> subY;
        int storeWidth = width >> subX;
        _computed = false;
        if (row == 0 && col == 0)
        {
            _width = storeWidth;
            _height = storeHeight;
        }
        else
        {
            _width = Math.Max(storeCol + storeWidth, _width);
            _height = Math.Max(storeRow + storeHeight, _height);
        }

        if (storeRow + storeHeight > BufferLine || storeCol + storeWidth > BufferLine)
            throw new ArgumentException("CfL stores the luma of blocks of at most 32x32.", nameof(txSize));

        Span<ushort> output = _luma.AsSpan(storeRow * BufferLine + storeCol);
        ReadOnlySpan<ushort> input = luma[offset..];
        if (subX == 1 && subY == 1)
        {
            for (int j = 0, o = 0; j < height; j += 2, o += BufferLine)
            {
                int top = j * stride;
                int bottom = top + stride;
                for (int i = 0; i < width; i += 2)
                    output[o + (i >> 1)] = (ushort)(
                        (input[top + i] + input[top + i + 1] + input[bottom + i] + input[bottom + i + 1]) << 1
                    );
            }
        }
        else if (subX == 1)
        {
            for (int j = 0; j < height; j++)
            {
                for (int i = 0; i < width; i += 2)
                    output[j * BufferLine + (i >> 1)] = (ushort)((input[j * stride + i] + input[j * stride + i + 1]) << 2);
            }
        }
        else
        {
            for (int j = 0; j < height; j++)
            {
                for (int i = 0; i < width; i++)
                    output[j * BufferLine + i] = (ushort)(input[j * stride + i] << 3);
            }
        }
    }

    // av1_cfl_predict_block: dst holds the DC_PRED prediction of the chroma transform block and receives the CfL
    // prediction for alphaQ3 (cfl_idx_to_alpha of the plane). The parameters are computed once per stored block.
    internal void Predict(Span<ushort> dst, int offset, int stride, TxSize txSize, int alphaQ3, int depth)
    {
        int width = TxSizes.Width(txSize);
        int height = TxSizes.Height(txSize);
        if (!_computed)
        {
            Pad(width, height);
            SubtractAverage(width, height);
            _computed = true;
        }

        int maximum = (1 << depth) - 1;
        for (int j = 0; j < height; j++)
        {
            Span<ushort> row = dst.Slice(offset + j * stride, width);
            ReadOnlySpan<short> ac = _ac.AsSpan(j * BufferLine, width);
            for (int i = 0; i < width; i++)
                row[i] = (ushort)Math.Clamp(ScaledLuma(alphaQ3, ac[i]) + row[i], 0, maximum);
        }
    }

    // cfl_idx_to_alpha: alpha_q3 of plane 1 (U) or 2 (V).
    internal static int Alpha(int alphaIndex, int jointSign, int plane)
    {
        int sign = plane == 1 ? SignU(jointSign) : SignV(jointSign);
        if (sign == SignZero)
            return 0;
        int magnitude = plane == 1 ? alphaIndex >> 4 : alphaIndex & (AlphabetSize - 1);
        return sign == SignPositive ? magnitude + 1 : -magnitude - 1;
    }

    // The cfl_alpha_idx and cfl_alpha_signs that code alphaU and alphaV, each -16 to 16 and not both 0.
    internal static (int AlphaIndex, int JointSign) Code(int alphaU, int alphaV)
    {
        if (alphaU is < -MaxAlpha or > MaxAlpha || alphaV is < -MaxAlpha or > MaxAlpha || (alphaU == 0 && alphaV == 0))
            throw new ArgumentException($"CfL codes alphas of -16 to 16, not both 0; not ({alphaU}, {alphaV}).", nameof(alphaU));
        static int Sign(int alpha) =>
            alpha == 0 ? SignZero
            : alpha < 0 ? SignNegative
            : SignPositive;
        static int Magnitude(int alpha) => alpha == 0 ? 0 : Math.Abs(alpha) - 1;
        return ((Magnitude(alphaU) << 4) | Magnitude(alphaV), Sign(alphaU) * Signs + Sign(alphaV) - 1);
    }

    // CFL_SIGN_U and CFL_SIGN_V.
    internal static int SignU(int jointSign) => ((jointSign + 1) * 11) >> 5;

    internal static int SignV(int jointSign) => jointSign + 1 - Signs * SignU(jointSign);

    // CFL_CONTEXT_U and CFL_CONTEXT_V: the cfl_alpha_cdf of each magnitude.
    internal static int ContextU(int jointSign) => jointSign + 1 - Signs;

    internal static int ContextV(int jointSign) => SignV(jointSign) * Signs + SignU(jointSign) - Signs;

    // get_scaled_luma_q0: ROUND_POWER_OF_TWO_SIGNED(alpha_q3 * ac_q3, 6).
    private static int ScaledLuma(int alphaQ3, int acQ3)
    {
        int scaled = alphaQ3 * acQ3;
        return scaled < 0 ? -((-scaled + 32) >> 6) : (scaled + 32) >> 6;
    }

    // cfl_pad: repeats the last stored column and row out to the chroma transform, where the stored luma (cut at the
    // frame edge) covers less.
    private void Pad(int width, int height)
    {
        int diffWidth = width - _width;
        int diffHeight = height - _height;
        if (diffWidth > 0)
        {
            int minHeight = height - diffHeight;
            for (int j = 0; j < minHeight; j++)
            {
                int start = j * BufferLine + width - diffWidth;
                _luma.AsSpan(start, diffWidth).Fill(_luma[start - 1]);
            }

            _width = width;
        }

        if (diffHeight > 0)
        {
            for (int j = height - diffHeight; j < height; j++)
                _luma.AsSpan((j - 1) * BufferLine, width).CopyTo(_luma.AsSpan(j * BufferLine, width));
            _height = height;
        }
    }

    // subtract_average_c with CFL_SUB_AVG_X's round offset and shift (half the pixels, log2 of them).
    private void SubtractAverage(int width, int height)
    {
        int pixelsLog2 = System.Numerics.BitOperations.Log2((uint)(width * height));
        int sum = (width * height) >> 1;
        for (int j = 0; j < height; j++)
        {
            foreach (ushort value in _luma.AsSpan(j * BufferLine, width))
                sum += value;
        }

        int average = sum >> pixelsLog2;
        for (int j = 0; j < height; j++)
        {
            for (int i = 0; i < width; i++)
                _ac[j * BufferLine + i] = (short)(_luma[j * BufferLine + i] - average);
        }
    }
}
