// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/encodemb.c, av1/encoder/encodemb.h, av1/encoder/tx_search.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Rd;

// The intra encode of a chosen block outside the RD searches: av1_encode_intra_block_plane's per transform block
// quantisation (quantize_fp with av1_optimize_b where the trellis is used, quantize_b otherwise), its reconstruction and
// the CfL store of the luma it rebuilds.
internal static class IntraEncode
{
    // is_trellis_used: optimize_coefficients is NO_TRELLIS_OPT (0), FULL (1), FINAL_PASS (2, output runs only) or
    // NO_ESTIMATE_YRD (3).
    internal static bool TrellisUsed(int optimizeCoefficients, bool output) =>
        optimizeCoefficients != 0 && (optimizeCoefficients != 2 || output);

    // get_tx_type_cost for an intra transform block: the luma type's rate in its reduced intra set, 0 for chroma and
    // for sizes whose set holds DCT_DCT only.
    internal static int TxTypeCost(ModeCosts costs, int plane, TxSize txSize, PredictionMode direction, TxType type)
    {
        if (plane > 0)
            return 0;
        int setIndex = TxSizes.IntraSet(txSize) switch
        {
            ExtTxSet.Dtt4Idtx1DDct => 1,
            ExtTxSet.Dtt4Idtx => 2,
            _ => 0,
        };
        if (setIndex == 0)
            return 0;
        int squareSize = System.Numerics.BitOperations.Log2((uint)Math.Min(TxSizes.Width(txSize), TxSizes.Height(txSize))) - 2;
        return costs.IntraTxTypeCost(setIndex, squareSize, direction, type);
    }

    // av1_xform_quant's quantisation then av1_optimize_b: the coefficients' eob after the trellis (quantize_fp) or
    // after quantize_b without it.
    internal static int Quantize(
        ReadOnlySpan<int> coeffs,
        Span<int> qcoeffs,
        Span<int> dqcoeffs,
        TxSize txSize,
        TxType type,
        Quantizer quantizer,
        bool trellis,
        TxbCosts costs,
        int skipContext,
        int dcSignContext,
        long trellisRdMult,
        int txTypeCost
    )
    {
        int eob = quantizer.Quantize(coeffs, qcoeffs, dqcoeffs, txSize, type, trellis ? QuantizerKind.Fp : QuantizerKind.B);
        if (trellis && eob > 0)
        {
            eob = Trellis.Optimize(
                coeffs,
                qcoeffs,
                dqcoeffs,
                eob,
                txSize,
                type,
                quantizer,
                costs,
                skipContext,
                dcSignContext,
                trellisRdMult,
                0,
                txTypeCost,
                out _
            );
        }

        return eob;
    }

    // av1_encode_intra_block_plane at DRY_RUN_NORMAL for the luma plane of an intra block (skip_txfm 0): each transform
    // block at txSize in raster order is predicted, transformed with its type in types (tx_type_map, stride
    // PlaneWidth / 4), quantised and reconstructed, and stored for CfL. The entropy bytes start from the plane's above
    // and left contexts.
    internal static void Luma(
        in IntraBlock block,
        ushort[] source,
        ushort[] reconstruction,
        int stride,
        PredictionMode mode,
        int angleDelta,
        FilterIntraMode? filter,
        TxSize txSize,
        TxType[] types,
        in IntraSearchInputs inputs,
        CoefficientCosts coefficients,
        ReadOnlySpan<byte> aboveEntropy,
        ReadOnlySpan<byte> leftEntropy,
        ChromaFromLuma? store
    )
    {
        int bd = inputs.BitDepth;
        int miWidth = block.PlaneWidth >> 2;
        int miHeight = block.PlaneHeight >> 2;
        Span<byte> above = stackalloc byte[miWidth];
        Span<byte> left = stackalloc byte[miHeight];
        aboveEntropy[..miWidth].CopyTo(above);
        leftEntropy[..miHeight].CopyTo(left);
        int rightEdge = Math.Min(0, (block.MiCols - block.MiCol - BlockSizes.MiWidth(block.Size)) * 4);
        int bottomEdge = Math.Min(0, (block.MiRows - block.MiRow - BlockSizes.MiHeight(block.Size)) * 4);
        int maxWide = (block.PlaneWidth + rightEdge) >> 2;
        int maxHigh = (block.PlaneHeight + bottomEdge) >> 2;
        int w = TxSizes.Width(txSize);
        int h = TxSizes.Height(txSize);
        int stepC = w >> 2;
        int stepR = h >> 2;
        int area = TxSizes.CodedArea(txSize);
        bool largerThanTx = w != block.PlaneWidth || h != block.PlaneHeight;
        bool trellis = TrellisUsed(inputs.Features.OptimizeCoefficients, output: false);
        TxbCosts costs = coefficients.For(txSize, 0);
        long trellisRdMult = Trellis.RdMult(inputs.RdMult, 0, 0, bd, inputs.Features.UseChromaTrellisRdMult);
        PredictionMode direction = filter is FilterIntraMode f ? FilterIntra.Direction(f) : mode;
        int origin = block.MiRow * 4 * stride + block.MiCol * 4;
        Span<short> residual = stackalloc short[w * h];
        Span<int> coeffs = stackalloc int[area];
        Span<int> qcoeffs = stackalloc int[area];
        Span<int> dqcoeffs = stackalloc int[area];
        for (int row = 0; row < maxHigh; row += stepR)
        {
            for (int col = 0; col < maxWide; col += stepC)
            {
                int offset = origin + 4 * (row * stride + col);
                IntraEdges edges = IntraEdge.Availability(block, txSize, row, col, mode, angleDelta, filter is not null);
                IntraPredictor.Predict(mode, angleDelta, filter, txSize, edges, reconstruction, offset, stride, bd);
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                        residual[y * w + x] = (short)(source[offset + y * stride + x] - reconstruction[offset + y * stride + x]);
                }

                TxType type =
                    TxSizes.Width(txSize) > 32 || TxSizes.Height(txSize) > 32 ? TxType.DctDct : types[row * miWidth + col];
                ForwardTransform.Apply(residual, w, coeffs, txSize, type, bd);
                (int skipContext, int dcSignContext) = CoefficientWriter.Contexts(
                    0,
                    txSize,
                    largerThanTx,
                    above[col..(col + stepC)],
                    left[row..(row + stepR)]
                );
                int eob = Quantize(
                    coeffs,
                    qcoeffs,
                    dqcoeffs,
                    txSize,
                    type,
                    inputs.Quantizer,
                    trellis,
                    costs,
                    skipContext,
                    dcSignContext,
                    trellisRdMult,
                    TxTypeCost(inputs.Costs, 0, txSize, direction, type)
                );
                if (eob > 0)
                    InverseTransform.AddTo(dqcoeffs, reconstruction.AsSpan(offset), stride, txSize, type, bd, eob);
                byte context = CoefficientWriter.EntropyContextByte(qcoeffs, TxSizes.Scan(txSize, type), eob);
                above.Slice(col, stepC).Fill(context);
                left.Slice(row, stepR).Fill(context);
                store?.Store(reconstruction, offset, stride, row, col, txSize);
            }
        }
    }
}
