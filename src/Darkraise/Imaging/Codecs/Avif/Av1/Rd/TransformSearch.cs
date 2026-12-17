// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/tx_search.c, av1/encoder/rdopt_utils.h, av1/encoder/encodetxb.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Rd;

// TX_SIZE_SEARCH_METHOD.
internal enum TxSizeSearchMethod
{
    Full,
    Fast,
    LargestAll,
}

// The TxfmSearchParams set_mode_eval_params writes for an intra search stage.
internal readonly record struct TxEvalParams(
    bool UseDefaultIntraTxType,
    int PredictDcLevel,
    int TxDomainDistortion,
    uint TxDomainThreshold,
    uint CoeffOptThreshold,
    uint CoeffOptSatdThreshold,
    TxSizeSearchMethod Method
)
{
    internal bool TxModeSelect => Method != TxSizeSearchMethod.LargestAll;

    // set_mode_eval_params for MODE_EVAL (winner false), WINNER_MODE_EVAL (winner true) or DEFAULT_EVAL
    // (defaultEval true: index 0 of every table, as the chroma search runs).
    internal static TxEvalParams For(SpeedFeatures sf, bool winner, bool defaultEval = false)
    {
        int Index(bool flag) =>
            winner ? 2
            : defaultEval ? 0
            : flag ? 1
            : 0;
        uint[] coeffOpt = sf.PerformCoeffOpt switch
        {
            0 => [uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue],
            6 => [432, 97, 86, 16, uint.MaxValue, uint.MaxValue],
            _ => throw new NotSupportedException($"perform_coeff_opt {sf.PerformCoeffOpt} is not ported."),
        };
        int coeff = Index(sf.EnableWinnerModeForCoeffOpt);
        int domain = Index(sf.EnableWinnerModeForUseTxDomainDist);
        return new TxEvalParams(
            !winner && !defaultEval && sf.FastIntraTxTypeSearch == 2,
            PredictDcLevels[
                sf.DcBlkPredLevel * 3
                    + (
                        winner ? 2
                        : defaultEval ? 0
                        : 1
                    )
            ],
            TxDomainDistTypes[sf.TxDomainDistLevel * 3 + domain],
            TxDomainDistThresholds[sf.TxDomainDistThresLevel],
            coeffOpt[coeff * 2],
            coeffOpt[coeff * 2 + 1],
            TxSizeSearchMethods[sf.TxSizeSearchLevel * 3 + Index(sf.EnableWinnerModeForTxSizeSrch)]
        );
    }

    // tx_domain_dist_types, predict_dc_levels, tx_domain_dist_thresholds and tx_size_search_methods.
    private static ReadOnlySpan<byte> TxDomainDistTypes => [0, 2, 0, 1, 2, 0, 2, 2, 0, 2, 2, 2];

    private static ReadOnlySpan<byte> PredictDcLevels => [0, 0, 0, 1, 1, 0, 2, 2, 0, 2, 2, 2];

    private static ReadOnlySpan<uint> TxDomainDistThresholds => [uint.MaxValue, 22026, 1377, 0];

    private static readonly TxSizeSearchMethod[] TxSizeSearchMethods =
    [
        TxSizeSearchMethod.Full,
        TxSizeSearchMethod.LargestAll,
        TxSizeSearchMethod.Full,
        TxSizeSearchMethod.Fast,
        TxSizeSearchMethod.LargestAll,
        TxSizeSearchMethod.Full,
        TxSizeSearchMethod.LargestAll,
        TxSizeSearchMethod.LargestAll,
        TxSizeSearchMethod.Full,
        TxSizeSearchMethod.LargestAll,
        TxSizeSearchMethod.LargestAll,
        TxSizeSearchMethod.LargestAll,
    ];
}

// A luma transform search's result (RD_STATS with the chosen size, the first transform block's type and, for luma,
// tx_type_map: each transform block's type at its 4x4 units, stride PlaneWidth / 4); Rate is int.MaxValue when the
// search found nothing under its reference cost.
internal struct TxRdStats
{
    internal int Rate;
    internal long Distortion;
    internal TxSize TxSize;
    internal TxType TxType;
    internal long Sse;
    internal TxType[]? Types;

    internal readonly bool Valid => Rate != int.MaxValue;

    internal static TxRdStats Invalid => new() { Rate = int.MaxValue, Distortion = long.MaxValue };
}

// The uniform transform size and type RD search of one intra luma block (av1_pick_uniform_tx_size_type_yrd and what it
// calls), and the RD pass of a chroma plane at its fixed transform size and type: each candidate predicts, transforms,
// quantises (with the trellis where the search uses it) and reconstructs its transform blocks in the reconstruction,
// in raster order. Source and reconstruction are the plane's and share the stride; the block sits at
// ((MiRow * 4) >> SubY, (MiCol * 4) >> SubX), and the entropy bytes are the plane's from that position.
internal sealed class TransformSearch(
    IntraBlock block,
    ushort[] source,
    ushort[] reconstruction,
    int stride,
    in IntraSearchInputs inputs,
    CoefficientCosts coefficients,
    int txSizeContext,
    byte[] aboveEntropy,
    byte[] leftEntropy,
    int plane = 0
)
{
    private const int MaxTxDepth = 2;
    private readonly IntraSearchInputs _inputs = inputs;
    private readonly int _origin = (block.MiRow >> block.SubY) * 4 * stride + (block.MiCol >> block.SubX) * 4;
    private readonly int _planeType = plane > 0 ? 1 : 0;

    // nn_prune_depths_for_intra_tx, and whether the transform size being searched evaluates it
    // (enable_nn_prune_intra_tx_depths).
    private TxDepthPrune _depthPrune;
    private bool _evaluateDepthPrune;

    // av1_pick_uniform_tx_size_type_yrd for the mode under evaluation.
    internal long PickUniform(
        PredictionMode mode,
        int angleDelta,
        FilterIntraMode? filter,
        long refBestRd,
        in TxEvalParams p,
        out TxRdStats stats
    )
    {
        if (p.Method == TxSizeSearchMethod.Fast)
            throw new NotSupportedException("The fast transform size search is not ported.");
        TxSize largest = ModeInfoWriter.MaxTxSize(block.Size);
        if (p.Method == TxSizeSearchMethod.LargestAll)
        {
            long noSkipRd = IntraModeSearch.RdCost(_inputs.RdMult, _inputs.Costs.SkipTxfmCost(_inputs.SkipContext, false), 0);
            stats = InPlane(mode, angleDelta, filter, largest, refBestRd, noSkipRd, p);
            return 0;
        }

        // choose_tx_size_type_from_rd.
        stats = TxRdStats.Invalid;
        bool rect = TxSizes.Width(largest) != TxSizes.Height(largest);
        int initDepth = rect ? _inputs.Features.IntraTxSizeSearchInitDepthRect : _inputs.Features.IntraTxSizeSearchInitDepthSqr;
        _depthPrune = TxDepthPrune.None;
        long bestRd = long.MaxValue;
        Span<long> rd = [long.MaxValue, long.MaxValue, long.MaxValue];
        TxSize txSize = largest;
        for (int depth = initDepth; depth <= MaxTxDepth; depth++, txSize = TxSizes.Sub(txSize))
        {
            if (_depthPrune == TxDepthPrune.Split)
                break;
            _evaluateDepthPrune = _inputs.Features.PruneIntraTxDepthsUsingNn && txSize == largest;
            long threshold = _inputs.Features.UseRdBasedBreakoutForIntraTxSearch ? Math.Min(refBestRd, bestRd) : refBestRd;
            rd[depth] = UniformYrd(mode, angleDelta, filter, txSize, threshold, p, out TxRdStats candidate);
            _evaluateDepthPrune = false;
            if (rd[depth] < bestRd)
            {
                bestRd = rd[depth];
                stats = candidate;
            }

            if (txSize == TxSize.Tx4x4)
                break;
            if (depth > initDepth && depth != MaxTxDepth && _inputs.SourceVariance < 256)
            {
                if (rd[depth - 1] != long.MaxValue && rd[depth] > rd[depth - 1])
                    break;
            }
        }

        return bestRd;
    }

    // av1_txfm_rd_in_plane for a chroma plane (current_rd 0): every transform block at txSize with the type the uv
    // mode derives; with cfl, each DC prediction becomes CfL's at alphaQ3 over the stored luma.
    internal TxRdStats ChromaPlane(
        PredictionMode mode,
        int angleDelta,
        TxSize txSize,
        TxType type,
        long refBestRd,
        in TxEvalParams p,
        ChromaFromLuma? cfl = null,
        int alphaQ3 = 0
    ) => InPlane(mode, angleDelta, null, txSize, refBestRd, 0, p, type, cfl, alphaQ3);

    // tx_size_cost: the luma transform size's rate under TX_MODE_SELECT, 0 otherwise.
    internal int TxSizeCost(TxSize txSize, in TxEvalParams p) =>
        p.TxModeSelect && block.Size > BlockSize.Block4x4
            ? _inputs.Costs.TxSizeCost(
                ModeInfoWriter.TxSizeCategory(block.Size),
                txSizeContext,
                ModeInfoWriter.TxDepth(txSize, block.Size)
            )
            : 0;

    // uniform_txfm_yrd for an intra block.
    private long UniformYrd(
        PredictionMode mode,
        int angleDelta,
        FilterIntraMode? filter,
        TxSize txSize,
        long refBestRd,
        in TxEvalParams p,
        out TxRdStats stats
    )
    {
        int txSizeRate = TxSizeCost(txSize, p);
        int noSkip = _inputs.Costs.SkipTxfmCost(_inputs.SkipContext, false);
        long noThisRd = IntraModeSearch.RdCost(_inputs.RdMult, noSkip + txSizeRate, 0);
        stats = InPlane(mode, angleDelta, filter, txSize, refBestRd, noThisRd, p);
        if (!stats.Valid)
            return long.MaxValue;
        long rd = IntraModeSearch.RdCost(_inputs.RdMult, (long)stats.Rate + noSkip + txSizeRate, stats.Distortion);
        stats.Rate += txSizeRate;
        return rd;
    }

    // av1_txfm_rd_in_plane with block_rd_txfm for the luma plane of an intra block.
    private TxRdStats InPlane(
        PredictionMode mode,
        int angleDelta,
        FilterIntraMode? filter,
        TxSize txSize,
        long refBestRd,
        long currentRd,
        in TxEvalParams p,
        TxType? fixedType = null,
        ChromaFromLuma? cfl = null,
        int alphaQ3 = 0
    )
    {
        if (currentRd > refBestRd)
            return TxRdStats.Invalid;
        int miWidth = block.PlaneWidth >> 2;
        int miHeight = block.PlaneHeight >> 2;
        Span<byte> above = stackalloc byte[miWidth];
        Span<byte> left = stackalloc byte[miHeight];
        aboveEntropy.AsSpan(0, miWidth).CopyTo(above);
        leftEntropy.AsSpan(0, miHeight).CopyTo(left);
        // max_block_wide/high: mb_to_right/bottom_edge >> (3 + ss) where negative.
        int rightEdge = Math.Min(0, (block.MiCols - block.MiCol - BlockSizes.MiWidth(block.Size)) * 4) >> block.SubX;
        int bottomEdge = Math.Min(0, (block.MiRows - block.MiRow - BlockSizes.MiHeight(block.Size)) * 4) >> block.SubY;
        int maxWide = (block.PlaneWidth + rightEdge) >> 2;
        int maxHigh = (block.PlaneHeight + bottomEdge) >> 2;
        int stepC = TxSizes.Width(txSize) >> 2;
        int stepR = TxSizes.Height(txSize) >> 2;
        bool largerThanTx = TxSizes.Width(txSize) != block.PlaneWidth || TxSizes.Height(txSize) != block.PlaneHeight;
        var total = new TxRdStats { TxSize = txSize, Types = plane == 0 ? new TxType[miWidth * miHeight] : null };
        bool first = true;
        bool exitEarly = false;
        Span<short> difference = stackalloc short[64];
        for (int row = 0; row < maxHigh && !exitEarly; row += stepR)
        {
            for (int col = 0; col < maxWide; col += stepC)
            {
                int offset = _origin + 4 * (row * stride + col);
                IntraEdges edges = IntraEdge.Availability(block, txSize, row, col, mode, angleDelta, filter is not null);
                IntraPredictor.Predict(mode, angleDelta, filter, txSize, edges, reconstruction, offset, stride, _inputs.BitDepth);
                cfl?.Predict(reconstruction, offset, stride, txSize, alphaQ3, _inputs.BitDepth);
                if (
                    _evaluateDepthPrune
                    && plane == 0
                    && txSize == TxSize.Tx8x8
                    && block.Size == BlockSize.Block8x8
                    && _inputs.BitDepth == 8
                )
                {
                    for (int y = 0; y < 8; y++)
                    {
                        for (int x = 0; x < 8; x++)
                            difference[y * 8 + x] = (short)(
                                source[offset + y * stride + x] - reconstruction[offset + y * stride + x]
                            );
                    }

                    _depthPrune = IntraTxDepthPrune.Predict(difference, _inputs.SourceVariance, _inputs.Quantizer.DcDequant);
                    if (_depthPrune == TxDepthPrune.Largest)
                        return TxRdStats.Invalid;
                }

                (int skipContext, int dcSignContext) = CoefficientWriter.Contexts(
                    plane,
                    txSize,
                    largerThanTx,
                    above[col..(col + stepC)],
                    left[row..(row + stepR)]
                );
                bool last = row + stepR >= miHeight && col + stepC >= miWidth;
                (int rate, long dist, long sse, TxType type, byte context) = SearchTxType(
                    mode,
                    filter,
                    txSize,
                    row,
                    col,
                    largerThanTx,
                    skipContext,
                    dcSignContext,
                    refBestRd - currentRd,
                    last,
                    p,
                    fixedType
                );
                above.Slice(col, stepC).Fill(context);
                left.Slice(row, stepR).Fill(context);
                if (first)
                    total.TxType = type;
                if (total.Types is { } types)
                {
                    for (int r = row; r < Math.Min(row + stepR, miHeight); r++)
                        types.AsSpan(r * miWidth + col, Math.Min(stepC, miWidth - col)).Fill(type);
                }

                first = false;
                total.Rate = (int)Math.Min((long)total.Rate + rate, int.MaxValue);
                total.Distortion += dist;
                total.Sse += sse;
                currentRd += IntraModeSearch.RdCost(_inputs.RdMult, rate, dist);
                if (currentRd > refBestRd)
                {
                    exitEarly = true;
                    break;
                }
            }
        }

        return exitEarly ? TxRdStats.Invalid : total;
    }

    // search_tx_type for a transform block, with recon_intra (do_quant 0) at its end; fixedType is a chroma block's
    // derived type, the only one get_tx_mask allows there.
    private (int Rate, long Dist, long Sse, TxType Type, byte Context) SearchTxType(
        PredictionMode mode,
        FilterIntraMode? filter,
        TxSize txSize,
        int row,
        int col,
        bool largerThanTx,
        int skipContext,
        int dcSignContext,
        long refBestRd,
        bool lastInBlock,
        in TxEvalParams p,
        TxType? fixedType
    )
    {
        int w = TxSizes.Width(txSize);
        int h = TxSizes.Height(txSize);
        if (w == 64 || h == 64)
            throw new NotSupportedException("The pixel-domain distortion of 64-point transforms is not ported.");
        int bd = _inputs.BitDepth;
        Quantizer q = _inputs.Quantizer;
        int qstep = q.AcDequant >> (bd == 8 ? 3 : bd - 5);
        int offset = _origin + 4 * (row * stride + col);
        Span<short> residual = stackalloc short[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
                residual[y * w + x] = (short)(source[offset + y * stride + x] - reconstruction[offset + y * stride + x]);
        }

        int visibleCols = Math.Clamp(
            (((block.MiCols - ((block.MiCol >> block.SubX) << block.SubX)) * 4) >> block.SubX) - col * 4,
            0,
            w
        );
        int visibleRows = Math.Clamp(
            (((block.MiRows - ((block.MiRow >> block.SubY) << block.SubY)) * 4) >> block.SubY) - row * 4,
            0,
            h
        );
        long sse = 0;
        int sum = 0;
        for (int y = 0; y < visibleRows; y++)
        {
            for (int x = 0; x < visibleCols; x++)
            {
                int v = residual[y * w + x];
                sum += v;
                sse += v * v;
            }
        }

        uint mseQ8;
        int visible = visibleCols * visibleRows;
        long blockSse = sse;
        if (p.PredictDcLevel >= 1)
        {
            // predict_dc_only_block with pixel_diff_stats.
            ulong variance = ulong.MaxValue;
            long mean = long.MaxValue;
            mseQ8 = uint.MaxValue;
            if (visible > 0)
            {
                double norm = 1.0 / visible;
                mean = (long)(norm * Math.Abs(sum)) << 7;
                mean = (sum > 0 ? 1 : -1) * mean;
                mseQ8 = (uint)(norm * (256UL * (ulong)sse));
                variance = (ulong)sse - (ulong)(norm * sum * sum);
            }

            ulong varThreshold = (ulong)(1.8 * qstep * qstep);
            if (bd > 8)
                variance = RoundPowerOfTwo(variance, (bd - 8) * 2);
            if (variance < varThreshold && Math.Abs(mean) * DcCoeffScale[(int)txSize] < (long)(q.DcDequant >> 3) << 12)
            {
                long skipSse = bd > 8 ? (long)RoundPowerOfTwo((ulong)sse, (bd - 8) * 2) : sse;
                (int zeroSkip, _) = CoefficientWriter.Contexts(plane, txSize, largerThanTx, aboveEntropy, leftEntropy);
                int zeroRate = coefficients.For(txSize, _planeType).TxbSkip[zeroSkip * 2 + 1];
                return (zeroRate, skipSse << 4, skipSse << 4, TxType.DctDct, 0);
            }
        }
        else
        {
            mseQ8 = visible > 0 ? (uint)(256UL * (ulong)sse / (ulong)visible) : uint.MaxValue;
        }

        ushort mask = fixedType is TxType derived ? (ushort)(1 << (int)derived) : TxMask(mode, filter, txSize, p);
        if (bd > 8)
        {
            blockSse = (long)RoundPowerOfTwo((ulong)blockSse, (bd - 8) * 2);
            mseQ8 = (uint)RoundPowerOfTwo(mseQ8, (bd - 8) * 2);
        }

        blockSse *= 16;
        bool trellisUsed = _inputs.Features.OptimizeCoefficients != 0;
        bool skipTrellis = !trellisUsed || !((ulong)mseQ8 <= (ulong)p.CoeffOptThreshold * (ulong)qstep * (ulong)qstep);
        if (!(p.TxDomainDistortion > 0 && mseQ8 >= p.TxDomainThreshold))
            throw new NotSupportedException("Pixel-domain transform distortion is not ported.");

        int area = TxSizes.CodedArea(txSize);
        int scale = TxSizes.Scale(txSize);
        Span<int> coeffs = stackalloc int[area];
        Span<int> qcoeffs = stackalloc int[area];
        Span<int> dqcoeffs = stackalloc int[area];
        Span<int> bestDq = stackalloc int[area];
        TxbCosts costs = coefficients.For(txSize, _planeType);
        long trellisRdMult = Trellis.RdMult(_inputs.RdMult, 0, plane, bd, _inputs.Features.UseChromaTrellisRdMult);
        PredictionMode direction = filter is FilterIntraMode f ? FilterIntra.Direction(f) : mode;

        long bestRd = long.MaxValue;
        (int Rate, long Dist, long Sse, TxType Type, byte Context, int Eob) best = (
            int.MaxValue,
            long.MaxValue,
            long.MaxValue,
            TxType.DctDct,
            0,
            0
        );
        for (int t = 0; t < 16; t++)
        {
            var type = (TxType)t;
            if ((mask >> t & 1) == 0)
                continue;
            ForwardTransform.Apply(residual, w, coeffs, txSize, type, bd);
            bool skipThis = skipTrellis;
            if (!skipThis && p.CoeffOptSatdThreshold != uint.MaxValue)
            {
                int satd = Distortion.Satd(coeffs) >> (1 - scale);
                satd >>= bd - 8;
                skipThis = (ulong)satd > (ulong)p.CoeffOptSatdThreshold * (ulong)qstep * SqrtTxPixels[(int)txSize];
            }

            int eob = q.Quantize(coeffs, qcoeffs, dqcoeffs, txSize, type, skipThis ? QuantizerKind.B : QuantizerKind.Fp);
            int txTypeCost = IntraEncode.TxTypeCost(_inputs.Costs, plane, txSize, direction, type);
            int rate;
            if (!skipThis)
            {
                if (eob > 0)
                {
                    eob = Trellis.Optimize(
                        coeffs,
                        qcoeffs,
                        dqcoeffs,
                        eob,
                        txSize,
                        type,
                        q,
                        costs,
                        skipContext,
                        dcSignContext,
                        trellisRdMult,
                        0,
                        txTypeCost,
                        out rate
                    );
                }
                else
                {
                    rate = costs.TxbSkip[skipContext * 2 + 1];
                }
            }
            else
            {
                rate = Trellis.CostCoefficients(qcoeffs, eob, txSize, type, costs, skipContext, dcSignContext, txTypeCost);
            }

            if (IntraModeSearch.RdCost(_inputs.RdMult, rate, 0) > bestRd)
                continue;
            long dist;
            long typeSse;
            if (eob == 0)
            {
                dist = typeSse = blockSse;
            }
            else
            {
                dist = Distortion.BlockError(coeffs, dqcoeffs, bd, out long errorSse) >> (2 * (1 - scale));
                typeSse = errorSse >> (2 * (1 - scale));
            }

            long rd = IntraModeSearch.RdCost(_inputs.RdMult, rate, dist);
            if (rd < bestRd)
            {
                bestRd = rd;
                byte context = CoefficientWriter.EntropyContextByte(qcoeffs, TxSizes.Scan(txSize, type), eob);
                best = (rate, dist, typeSse, type, context, eob);
                dqcoeffs.CopyTo(bestDq);
            }

            int level = _inputs.Features.AdaptiveTxbSearchLevel;
            if (level != 0 && bestRd - (bestRd >> level) > refBestRd)
                break;
            if (_inputs.Features.SkipTxSearch && best.Eob == 0)
                break;
        }

        if (best.Eob > 0 && !lastInBlock)
            InverseTransform.AddTo(bestDq, reconstruction.AsSpan(offset), stride, txSize, best.Type, bd, best.Eob);
        return (best.Rate, best.Dist, best.Sse, best.Type, best.Context);
    }

    // get_tx_mask for an intra luma transform block (reduced_tx_set_used 0, no derived set, no fast search).
    private ushort TxMask(PredictionMode mode, FilterIntraMode? filter, TxSize txSize, in TxEvalParams p)
    {
        SpeedFeatures sf = _inputs.Features;
        if (sf.UseReducedIntraTxset == 2)
            throw new NotSupportedException("use_reduced_intra_txset 2 is not ported.");
        PredictionMode direction = filter is FilterIntraMode f ? FilterIntra.Direction(f) : mode;
        ExtTxSet set = TxSizes.IntraSet(txSize);
        int allowed = 16;
        if (p.UseDefaultIntraTxType)
            allowed = txSize >= TxSize.Tx32x32 ? (int)TxType.DctDct : (int)IntraModeToTxType[(int)direction];
        ushort flag;
        if (sf.UseReducedIntraTxset != 0 && set == ExtTxSet.Dtt4Idtx1DDct)
        {
            flag = ReducedIntraTxUsedFlag[(int)direction];
        }
        else
        {
            flag = 0;
            for (int t = 0; t < 16; t++)
                flag |= (ushort)(TxSizes.Allows(set, (TxType)t) ? 1 << t : 0);
        }

        if (Math.Max(TxSizes.Width(txSize), TxSizes.Height(txSize)) > 32 || flag == 0x0001)
            allowed = (int)TxType.DctDct;
        ushort mask = allowed < 16 ? (ushort)((1 << allowed) & flag) : flag;
        return mask == 0 ? (ushort)1 : mask;
    }

    private static ulong RoundPowerOfTwo(ulong value, int n) => n == 0 ? value : (value + (1UL << (n - 1))) >> n;

    // intra_mode_to_tx_type's table, by PREDICTION_MODE.
    private static readonly TxType[] IntraModeToTxType =
    [
        TxType.DctDct,
        TxType.AdstDct,
        TxType.DctAdst,
        TxType.DctDct,
        TxType.AdstAdst,
        TxType.AdstDct,
        TxType.DctAdst,
        TxType.DctAdst,
        TxType.AdstDct,
        TxType.AdstAdst,
        TxType.AdstDct,
        TxType.DctAdst,
        TxType.AdstAdst,
    ];

    // av1_reduced_intra_tx_used_flag.
    private static ReadOnlySpan<ushort> ReducedIntraTxUsedFlag =>
        [0x080F, 0x040F, 0x080F, 0x020F, 0x080F, 0x040F, 0x080F, 0x080F, 0x040F, 0x080F, 0x040F, 0x080F, 0x0C0E];

    // dc_coeff_scale, by TX_SIZE.
    private static ReadOnlySpan<int> DcCoeffScale =>
        [1024, 2048, 4096, 4096, 0, 1448, 1448, 2896, 2896, 2896, 2896, 0, 0, 2048, 2048, 4096, 4096, 0, 0];

    // sqrt_tx_pixels_2d, by TX_SIZE.
    private static ReadOnlySpan<byte> SqrtTxPixels => [4, 8, 16, 32, 32, 6, 6, 12, 12, 23, 23, 32, 32, 8, 8, 16, 16, 23, 23];
}
