// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/intra_mode_search.c, av1/encoder/intra_mode_search_utils.h, av1/encoder/tx_search.c, av1/encoder/rd.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Rd;

// The passes of one block's chroma search: av1_txfm_uvrd over both planes, rd_pick_intra_angle_sbuv,
// cfl_rd_pick_alpha with its SATD estimate (intra_model_rd without the Hadamard), the smooth prune on the planes'
// source variance and intra_mode_info_cost_uv.
internal sealed class ChromaSearch
{
    private const int CflIndexZero = ChromaFromLuma.AlphabetSize;
    private const int CflMags = 2 * ChromaFromLuma.AlphabetSize + 1;
    private const int Signs = 3;
    private const int AngleSteps = 2 * (IntraPredictor.MaxAngleDelta + 2);

    private readonly ChromaRdContext _c;
    private readonly IntraSearchInputs _inputs;
    private readonly PredictionMode _yMode;
    private readonly BlockSize _size;
    private readonly TransformSearch _u;
    private readonly TransformSearch _v;
    private readonly TxEvalParams _p;
    private readonly int _origin;

    internal ChromaSearch(
        in ChromaRdContext c,
        in IntraSearchInputs inputs,
        CoefficientCosts coefficients,
        PredictionMode yMode,
        BlockSize size
    )
    {
        _c = c;
        _inputs = inputs;
        _yMode = yMode;
        _size = size;
        IntraBlock block = c.Block;
        TxSize = ModeInfoWriter.ChromaTxSize(size, block.SubX, block.SubY);
        _p = TxEvalParams.For(inputs.Features, winner: false, defaultEval: true);
        _u = new TransformSearch(block, c.SourceU, c.ReconstructionU, c.Stride, inputs, coefficients, 0, c.AboveU, c.LeftU, 1);
        _v = new TransformSearch(block, c.SourceV, c.ReconstructionV, c.Stride, inputs, coefficients, 0, c.AboveV, c.LeftV, 2);
        _origin = ((block.MiRow * 4) >> block.SubY) * c.Stride + ((block.MiCol * 4) >> block.SubX);
    }

    // av1_get_tx_size of the chroma planes.
    internal TxSize TxSize { get; }

    // intra_mode_info_cost_uv without palette: the uv mode's rate plus the angle delta's for a directional mode.
    internal int ModeInfoCost(UvPredictionMode uv, int modeRate, int angleDelta)
    {
        PredictionMode mode = ModeInfoWriter.UvIntraMode(uv);
        bool directional = mode is >= PredictionMode.V and <= PredictionMode.D67;
        return directional && ModeInfoWriter.UsesAngleDelta(_size)
            ? modeRate + _inputs.Costs.AngleDeltaCost(mode, angleDelta)
            : modeRate;
    }

    // should_prune_chroma_smooth_pred_based_on_source_variance: both planes' per-pixel source variance below 20.
    internal bool SmoothPruned()
    {
        IntraBlock b = _c.Block;
        foreach (ushort[] source in (ReadOnlySpan<ushort[]>)[_c.SourceU, _c.SourceV])
        {
            uint variance = IntraModeSearch.SourceVariance(
                source.AsSpan(_origin),
                _c.Stride,
                b.PlaneWidth,
                b.PlaneHeight,
                _inputs.BitDepth
            );
            if (variance >= 20)
                return false;
        }

        return true;
    }

    // av1_txfm_uvrd for an intra block: both planes at the uv mode's transform type, refused when either plane fails
    // or when min(RDCOST(rate, dist), RDCOST(0, sse)) so far exceeds refBestRd.
    internal bool TxfmUvrd(UvPredictionMode uv, int angleDelta, long refBestRd, out TxRdStats stats)
    {
        stats = default;
        if (refBestRd < 0)
            return false;
        TxType type = ModeInfoWriter.ChromaTxType(uv, TxSize, false);
        PredictionMode mode = ModeInfoWriter.UvIntraMode(uv);
        foreach (TransformSearch plane in (ReadOnlySpan<TransformSearch>)[_u, _v])
        {
            TxRdStats s = plane.ChromaPlane(mode, angleDelta, TxSize, type, refBestRd, _p);
            if (!s.Valid)
                return false;
            Merge(ref stats, s);
            long rd = IntraModeSearch.RdCost(_inputs.RdMult, stats.Rate, stats.Distortion);
            long skipRd = IntraModeSearch.RdCost(_inputs.RdMult, 0, stats.Sse);
            if (Math.Min(rd, skipRd) > refBestRd)
                return false;
        }

        return true;
    }

    // rd_pick_intra_angle_sbuv: delta 0, then +-2, then the odd deltas whose even neighbours came near the best.
    internal bool PickAngle(UvPredictionMode uv, int modeRate, long bestRd, out TxRdStats stats, out int angleDelta)
    {
        stats = TxRdStats.Invalid;
        int bestAngle = 0;
        Span<long> rdCost = stackalloc long[AngleSteps];
        rdCost.Fill(long.MaxValue);
        for (int delta = 0; delta <= IntraPredictor.MaxAngleDelta; delta += 2)
        {
            for (int i = 0; i < 2; i++)
            {
                long bestRdIn = bestRd == long.MaxValue ? long.MaxValue : bestRd + (bestRd >> (delta == 0 ? 3 : 5));
                long rd = AngleRoutine(uv, (1 - 2 * i) * delta, modeRate, bestRdIn, ref stats, ref bestAngle, ref bestRd);
                rdCost[2 * delta + i] = rd;
                if (delta == 0)
                {
                    if (rd == long.MaxValue)
                    {
                        angleDelta = 0;
                        return false;
                    }

                    rdCost[1] = rd;
                    break;
                }
            }
        }

        for (int delta = 1; delta <= IntraPredictor.MaxAngleDelta; delta += 2)
        {
            for (int i = 0; i < 2; i++)
            {
                long threshold = bestRd + (bestRd >> 5);
                if (rdCost[2 * (delta + 1) + i] > threshold && rdCost[2 * (delta - 1) + i] > threshold)
                    continue;
                AngleRoutine(uv, (1 - 2 * i) * delta, modeRate, bestRd, ref stats, ref bestAngle, ref bestRd);
            }
        }

        angleDelta = bestAngle;
        return stats.Valid;
    }

    // cfl_rd_pick_alpha at cfl_search_range 1: each plane's alpha estimated by SATD from index zero outwards, both
    // zero refused, the signalling rate checked against refBestRd, then one RD pass per plane at its estimate.
    internal bool PickCflAlpha(long refBestRd, int searchRange, out TxRdStats stats, out int alphaIndex, out int jointSign)
    {
        if (searchRange != 1)
            throw new NotSupportedException($"cfl_search_range {searchRange} is not ported.");
        stats = TxRdStats.Invalid;
        alphaIndex = 0;
        jointSign = 0;
        int estimateU = PickCflParameter(_c.SourceU, _c.ReconstructionU);
        int estimateV = PickCflParameter(_c.SourceV, _c.ReconstructionV);
        if (estimateU == CflIndexZero && estimateV == CflIndexZero)
            return false;
        (int signU, int alphaU) = SignAndAlpha(estimateU);
        (int signV, int alphaV) = SignAndAlpha(estimateV);
        int joint = signU * Signs + signV - 1;
        int signalling =
            _inputs.Costs.CflCost(joint, 0, alphaU)
            + _inputs.Costs.CflCost(joint, 1, alphaV)
            + _inputs.Costs.UvModeCost(_c.CflAllowed, _yMode, UvPredictionMode.Cfl);
        if (IntraModeSearch.RdCost(_inputs.RdMult, signalling, 0) > refBestRd)
            return false;

        TxType type = ModeInfoWriter.ChromaTxType(UvPredictionMode.Cfl, TxSize, false);
        TxRdStats u = _u.ChromaPlane(PredictionMode.Dc, 0, TxSize, type, long.MaxValue, _p, _c.Cfl, estimateU - CflIndexZero);
        TxRdStats v = _v.ChromaPlane(PredictionMode.Dc, 0, TxSize, type, long.MaxValue, _p, _c.Cfl, estimateV - CflIndexZero);
        if (!u.Valid || !v.Valid)
            return false;
        TxRdStats merged = u;
        Merge(ref merged, v);
        if (merged.Valid)
            merged.Rate += _inputs.Costs.CflCost(joint, 0, alphaU) + _inputs.Costs.CflCost(joint, 1, alphaV);
        long rd = merged.Valid ? IntraModeSearch.RdCost(_inputs.RdMult, merged.Rate, merged.Distortion) : long.MaxValue;
        if (rd >= refBestRd)
            return false;
        stats = merged;
        alphaIndex = (alphaU << 4) + alphaV;
        jointSign = joint;
        return true;
    }

    // av1_merge_rd_stats.
    private static void Merge(ref TxRdStats dst, in TxRdStats src)
    {
        if (!dst.Valid || !src.Valid)
        {
            dst = TxRdStats.Invalid;
            return;
        }

        dst.Rate = (int)Math.Min((long)dst.Rate + src.Rate, int.MaxValue);
        dst.Distortion += src.Distortion;
        if (dst.Sse < long.MaxValue && src.Sse < long.MaxValue)
            dst.Sse += src.Sse;
    }

    // cfl_idx_to_sign_and_alpha: CFL_SIGN_ZERO (0), NEG (1) or POS (2) and the alphabet index.
    private static (int Sign, int Alpha) SignAndAlpha(int cflIndex)
    {
        int linear = cflIndex - CflIndexZero;
        return linear == 0 ? (0, 0) : (linear > 0 ? 2 : 1, Math.Abs(linear) - 1);
    }

    // pick_intra_angle_routine_sbuv.
    private long AngleRoutine(
        UvPredictionMode uv,
        int angleDelta,
        int modeRate,
        long bestRdIn,
        ref TxRdStats stats,
        ref int bestAngle,
        ref long bestRd
    )
    {
        if (!TxfmUvrd(uv, angleDelta, bestRdIn, out TxRdStats tokenOnly))
            return long.MaxValue;
        int rate = tokenOnly.Rate + ModeInfoCost(uv, modeRate, angleDelta);
        long rd = IntraModeSearch.RdCost(_inputs.RdMult, rate, tokenOnly.Distortion);
        if (rd < bestRd)
        {
            bestRd = rd;
            bestAngle = angleDelta;
            stats = tokenOnly;
        }

        return rd;
    }

    // cfl_pick_plane_parameter: from index zero, each direction walks outwards while the estimate improves.
    private int PickCflParameter(ushort[] source, ushort[] reconstruction)
    {
        int best = CflIndexZero;
        long bestCost = CflModelRd(source, reconstruction, 0);
        foreach (int direction in (ReadOnlySpan<int>)[1, -1])
        {
            for (int i = 1; i < CflMags; i++)
            {
                int index = CflIndexZero + direction * i;
                if (index < 0 || index >= CflMags)
                    break;
                long cost = CflModelRd(source, reconstruction, index - CflIndexZero);
                if (cost >= bestCost)
                    break;
                bestCost = cost;
                best = index;
            }
        }

        return best;
    }

    // intra_model_rd (use_hadamard 0) of a CfL prediction at alphaQ3: the SATD of each transform block's DCT_DCT
    // residual.
    private long CflModelRd(ushort[] source, ushort[] reconstruction, int alphaQ3)
    {
        IntraBlock b = _c.Block;
        int stride = _c.Stride;
        int w = TxSizes.Width(TxSize);
        int h = TxSizes.Height(TxSize);
        int rightEdge = Math.Min(0, (b.MiCols - b.MiCol - BlockSizes.MiWidth(b.Size)) * 4) >> b.SubX;
        int bottomEdge = Math.Min(0, (b.MiRows - b.MiRow - BlockSizes.MiHeight(b.Size)) * 4) >> b.SubY;
        int maxWide = (b.PlaneWidth + rightEdge) >> 2;
        int maxHigh = (b.PlaneHeight + bottomEdge) >> 2;
        Span<short> residual = stackalloc short[w * h];
        Span<int> coeffs = stackalloc int[TxSizes.CodedArea(TxSize)];
        long satd = 0;
        for (int row = 0; row < maxHigh; row += h >> 2)
        {
            for (int col = 0; col < maxWide; col += w >> 2)
            {
                int offset = _origin + 4 * (row * stride + col);
                IntraEdges edges = IntraEdge.Availability(b, TxSize, row, col, PredictionMode.Dc, 0, false);
                IntraPredictor.Predict(
                    PredictionMode.Dc,
                    0,
                    null,
                    TxSize,
                    edges,
                    reconstruction,
                    offset,
                    stride,
                    _inputs.BitDepth
                );
                _c.Cfl!.Predict(reconstruction, offset, stride, TxSize, alphaQ3, _inputs.BitDepth);
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                        residual[y * w + x] = (short)(source[offset + y * stride + x] - reconstruction[offset + y * stride + x]);
                }

                ForwardTransform.Apply(residual, w, coeffs, TxSize, TxType.DctDct, _inputs.BitDepth);
                satd += Distortion.Satd(coeffs);
            }
        }

        return satd;
    }
}
