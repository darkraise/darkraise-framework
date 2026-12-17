// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/nonrd_pickmode.c, av1/encoder/intra_mode_search.c, av1/encoder/intra_mode_search_utils.h, av1/encoder/ml.c, av1/encoder/nonrd_opt.c, av1/encoder/nonrd_opt.h, av1/encoder/encodeframe.c, av1/encoder/rd.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Rd;

// One intra search's winner: the luma mode with its coded angle delta and filter intra mode, the chroma mode with its
// angle delta and CfL alpha (index and joint signs), the luma transform size and type, and the winner's rate,
// distortion and RD cost as the search computed them.
internal readonly record struct IntraSearchResult(
    PredictionMode Mode,
    int AngleDelta,
    FilterIntraMode? Filter,
    UvPredictionMode UvMode,
    int UvAngleDelta,
    int CflAlphaIndex,
    int CflAlphaSigns,
    TxSize TxSize,
    TxType TxType,
    int Rate,
    long Distortion,
    long RdCost,
    TxType[]? TxTypes = null
);

// What the RD luma search reads beside IntraSearchInputs: the block's qindex, the coefficient costs of the frame's
// CDFs, the transform size context (get_tx_size_context) and the luma entropy bytes above and left of the block.
internal readonly record struct LumaRdContext(
    int QIndex,
    CoefficientCosts Coefficients,
    int TxSizeContext,
    byte[] AboveEntropy,
    byte[] LeftEntropy
);

// What the chroma RD search reads: the chroma block's geometry (plane 1's, which plane 2 shares), both planes' sources
// and reconstructions at one stride, their entropy bytes above and left of the block, whether CfL is allowed, and the
// CfL context the luma dry run stores into (null when CfL is not allowed).
internal readonly record struct ChromaRdContext(
    IntraBlock Block,
    ushort[] SourceU,
    ushort[] SourceV,
    ushort[] ReconstructionU,
    ushort[] ReconstructionV,
    int Stride,
    byte[] AboveU,
    byte[] LeftU,
    byte[] AboveV,
    byte[] LeftV,
    bool CflAllowed,
    ChromaFromLuma? Cfl
);

// The chroma search's winner: the uv mode, its coded angle delta, the CfL alpha index and joint signs, and its rate
// (mode info included), token-only rate, distortion and RD cost; Rate is int.MaxValue when no mode was valid.
internal readonly record struct ChromaSearchResult(
    UvPredictionMode Mode,
    int AngleDelta,
    int CflAlphaIndex,
    int CflAlphaSigns,
    int Rate,
    int TokenOnlyRate,
    long Distortion,
    long RdCost
);

// What a search reads beside the block's pixels: the bit depth, the frame's quantiser, rdmult, the mode costs of the
// frame's CDFs, the above and left blocks' luma modes (DC_PRED where there is none), the skip context, the block's
// per-pixel source variance (SourceVariance) and the speed features.
internal readonly record struct IntraSearchInputs(
    int BitDepth,
    Quantizer Quantizer,
    int RdMult,
    ModeCosts Costs,
    PredictionMode AboveMode,
    PredictionMode LeftMode,
    int SkipContext,
    uint SourceVariance,
    SpeedFeatures Features
);

// The intra mode searches: av1_nonrd_pick_intra_mode (speed 9, luma only, chroma kept at UV_DC_PRED) and
// av1_rd_pick_intra_sby_mode (speed 6 luma).
internal static class IntraModeSearch
{
    private const int ProbCostShift = 9;
    private const int RdDivBits = 7;
    private const int IntraModes = 13;

    // uv_rd_search_mode_order.
    private static readonly UvPredictionMode[] UvRdModeOrder =
    [
        UvPredictionMode.Dc,
        UvPredictionMode.Cfl,
        UvPredictionMode.H,
        UvPredictionMode.V,
        UvPredictionMode.Smooth,
        UvPredictionMode.Paeth,
        UvPredictionMode.SmoothV,
        UvPredictionMode.SmoothH,
        UvPredictionMode.D135,
        UvPredictionMode.D203,
        UvPredictionMode.D157,
        UvPredictionMode.D67,
        UvPredictionMode.D113,
        UvPredictionMode.D45,
    ];

    // av1_derived_chroma_intra_mode_used_flag, by luma mode: the uv modes the luma winner prune keeps.
    private static ReadOnlySpan<ushort> DerivedChromaModeUsed =>
        [0x2201, 0x2203, 0x2205, 0x2209, 0x2211, 0x2221, 0x2241, 0x2281, 0x2301, 0x2201, 0x2601, 0x2a01, 0x3201];

    // intra_mode_list.
    private static readonly PredictionMode[] NonRdModes =
    [
        PredictionMode.Dc,
        PredictionMode.V,
        PredictionMode.H,
        PredictionMode.Smooth,
    ];

    // RDCOST.
    internal static long RdCost(long rdmult, long rate, long distortion) =>
        ((rate * rdmult + (1L << (ProbCostShift - 1))) >> ProbCostShift) + distortion * (1 << RdDivBits);

    // av1_get_perpixel_variance of the block's luma source: its variance against the flat offset buffer, per pixel.
    internal static uint SourceVariance(ReadOnlySpan<ushort> source, int stride, int width, int height, int bitDepth)
    {
        Span<ushort> flat = stackalloc ushort[width];
        flat.Fill((ushort)(128 << (bitDepth - 8)));
        uint variance = Distortion.Variance(source, stride, flat, 0, width, height, bitDepth, out _);
        int log2 = System.Numerics.BitOperations.Log2((uint)(width * height));
        return (uint)(((ulong)variance + (1UL << (log2 - 1))) >> log2);
    }

    // av1_nonrd_pick_intra_mode for the block `block` of the luma plane: source and reconstruction share the plane's
    // stride, the block sits at (MiRow * 4, MiCol * 4), and each candidate's prediction is written over the block in
    // the reconstruction. Palette is off (no screen content tools); the transform is the block's largest (TX_MODE_SELECT).
    internal static IntraSearchResult PickLumaNonRd(
        in IntraBlock block,
        ReadOnlySpan<ushort> source,
        Span<ushort> reconstruction,
        int stride,
        in IntraSearchInputs inputs
    )
    {
        SpeedFeatures sf = inputs.Features;
        TxSize txSize = ModeInfoWriter.MaxTxSize(block.Size);
        // av1_block_yrd takes AOMMIN(tx_size, TX_16X16) by enum value: a rectangular transform with a side below 16
        // becomes a 16x16 Hadamard wider or taller than its residual, which libaom reads from stale memory. There the
        // port estimates over the square transforms of the shorter side, and the block still codes txSize.
        TxSize estimateSize = txSize;
        int shorter = Math.Min(TxSizes.Width(txSize), TxSizes.Height(txSize));
        if (TxSizes.Width(txSize) != TxSizes.Height(txSize) && shorter < 16)
            estimateSize = shorter == 4 ? TxSize.Tx4x4 : TxSize.Tx8x8;
        BlockSize txBlockSize = BlockSizes.FromSides(TxSizes.Width(estimateSize), TxSizes.Height(estimateSize));
        var state = new NonRdState
        {
            PruneOnSad = sf.PruneIntraModeUsingBestSadSoFar && block.Size == txBlockSize,
            BestSad = uint.MaxValue,
        };

        int modeCosts = (ModeContext[(int)inputs.AboveMode] * 5 + ModeContext[(int)inputs.LeftMode]) * IntraModes;
        uint sourceVariance = inputs.SourceVariance;
        PredictionMode bestMode = PredictionMode.Dc;
        int bestRate = int.MaxValue;
        long bestDist = long.MaxValue;
        long bestRd = long.MaxValue;
        const bool AllowSkipNonDc = true;
        foreach (PredictionMode mode in NonRdModes)
        {
            if (sourceVariance == 0 && block.MiCol == 0 && block.MiRow == 0 && block.Size >= BlockSize.Block32x32 && mode > 0)
                continue;
            if (sf.PruneHPredUsingBestModeSoFar && mode == PredictionMode.H && bestMode == PredictionMode.V && AllowSkipNonDc)
                continue;
            if (PruneUsingNeighbours(block, sf.EnableIntraModePruningUsingNeighbors, mode, inputs.AboveMode, inputs.LeftMode))
            {
                if (mode is PredictionMode.V or PredictionMode.H && sourceVariance <= 50 && AllowSkipNonDc)
                    continue;
                if (bestMode == PredictionMode.Dc && mode == PredictionMode.Smooth && AllowSkipNonDc)
                    continue;
            }

            if (!EstimateLuma(block, source, reconstruction, stride, inputs, mode, estimateSize, txBlockSize, ref state))
                continue;
            int rate = state.Skippable
                ? inputs.Costs.SkipTxfm[inputs.SkipContext * 2 + 1]
                : state.Rate + inputs.Costs.SkipTxfm[inputs.SkipContext * 2];
            rate += inputs.Costs.YMode[modeCosts + (int)mode];
            long rd = RdCost(inputs.RdMult, rate, state.Dist);
            if (rd < bestRd)
            {
                (bestRate, bestDist, bestRd, bestMode) = (rate, state.Dist, rd, mode);
            }
        }

        return new IntraSearchResult(
            bestMode,
            0,
            null,
            UvPredictionMode.Dc,
            0,
            0,
            0,
            txSize,
            TxType.DctDct,
            bestRate,
            bestDist,
            bestRd
        );
    }

    // av1_rd_pick_intra_sby_mode as speeds 4 and above run it: no palette, no filter intra search
    // (prune_filter_intra_level 2), one winner (multi_winner_mode_type 0), the reordered angle deltas
    // (prune_luma_odd_delta_angles_in_intra). Each candidate is predicted, transformed and reconstructed in the
    // reconstruction. The result's Rate is the mode and token rate (int.MaxValue when no mode beat bestRdIn) and
    // tokenOnlyRate the token rate without the transform size; chroma is left at UV_DC_PRED.
    internal static IntraSearchResult PickLuma(
        in IntraBlock block,
        ushort[] source,
        ushort[] reconstruction,
        int stride,
        in IntraSearchInputs inputs,
        in LumaRdContext context,
        long bestRdIn,
        out int tokenOnlyRate
    )
    {
        SpeedFeatures sf = inputs.Features;
        if (sf.MultiWinnerModeType != 0)
            throw new NotSupportedException("Multiple winner modes are not ported.");
        if (sf.PruneWinnerModeEvalLevel > 1)
            throw new NotSupportedException($"prune_winner_mode_eval_level {sf.PruneWinnerModeEvalLevel} is not ported.");
        if (sf.PruneFilterIntraLevel != 2)
            throw new NotSupportedException("The filter intra search is not ported.");
        if (!sf.PruneLumaOddDeltaAnglesInIntra)
            throw new NotSupportedException("The unordered angle delta search is not ported.");

        BlockSize size = block.Size;
        Span<bool> skipMask = stackalloc bool[IntraModes];
        if (sf.IntraPruningWithHog != 0)
            PruneWithHog(block, source, stride, HogThresholds[sf.IntraPruningWithHog - 1], skipMask);
        var search = new TransformSearch(
            block,
            source,
            reconstruction,
            stride,
            inputs,
            context.Coefficients,
            context.TxSizeContext,
            context.AboveEntropy,
            context.LeftEntropy
        );
        TxEvalParams modeEval = TxEvalParams.For(sf, winner: false);
        int modeCosts = (ModeContext[(int)inputs.AboveMode] * 5 + ModeContext[(int)inputs.LeftMode]) * IntraModes;
        int maxSquare =
            System.Numerics.BitOperations.Log2((uint)Math.Min(64, Math.Min(BlockSizes.Width(size), BlockSizes.Height(size)))) - 2;
        var modelTx = (TxSize)Math.Min((int)TxSize.Tx32x32, maxSquare);
        long bestModelRd = long.MaxValue;
        Span<long> top = [long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue];
        Span<long> modeRd = stackalloc long[IntraModes * AngleDeltaRdCosts];
        modeRd.Fill(long.MaxValue);
        long bestRd = bestRdIn;
        bool beat = false;
        var best = (Mode: PredictionMode.Dc, Delta: 0, Stats: default(TxRdStats), Rate: int.MaxValue, TokenOnly: int.MaxValue);
        for (int index = 0; index < LumaModeCount; index++)
        {
            PredictionMode mode = index < IntraModes ? RdModeOrder[index] : (PredictionMode)((index - IntraModes) / 6 + 1);
            int delta = index < IntraModes ? 0 : DeltaOrder[(index - IntraModes) % 6];
            bool directional = mode is >= PredictionMode.V and <= PredictionMode.D67;
            if (sf.DisableSmoothIntra && mode is PredictionMode.SmoothH or PredictionMode.SmoothV)
                continue;
            if (sf.DisableSmoothIntra && sf.PruneFilterIntraLevel == 0 && mode == PredictionMode.Smooth)
                continue;
            if (directional && skipMask[(int)mode])
                continue;
            if (directional && !ModeInfoWriter.UsesAngleDelta(size) && delta != 0)
                continue;
            if ((sf.IntraYModeMask[maxSquare] & (1 << (int)mode)) == 0)
                continue;
            if (OddDeltaPruned(modeRd.Slice((int)mode * AngleDeltaRdCosts, AngleDeltaRdCosts), delta, bestRd))
                continue;
            long modelRd = ModelRd(block, source, reconstruction, stride, mode, delta, modelTx, inputs.BitDepth);
            int pruneIndex = ModelRdIndex(block, sf, mode, inputs.AboveMode, inputs.LeftMode, context.QIndex);
            if (PruneYMode(modelRd, ref bestModelRd, top[..sf.TopIntraModelCountAllowed], pruneIndex))
                continue;

            search.PickUniform(mode, delta, null, bestRd, modeEval, out TxRdStats stats);
            if (!stats.Valid)
                continue;
            int tokenOnly = stats.Rate - search.TxSizeCost(stats.TxSize, modeEval);
            int rate = stats.Rate + ModeInfoCostY(inputs.Costs, modeCosts, size, mode, delta);
            long rd = RdCost(inputs.RdMult, rate, stats.Distortion);
            modeRd[(int)mode * AngleDeltaRdCosts + delta + IntraPredictor.MaxAngleDelta + 1] = rd;
            if (rd < bestRd)
            {
                best = (mode, delta, stats, rate, tokenOnly);
                bestRd = rd;
                beat = true;
            }
        }

        if (beat && WinnerModeProcessing(sf, inputs.SourceVariance, context.QIndex))
        {
            TxEvalParams winnerEval = TxEvalParams.For(sf, winner: true);
            search.PickUniform(best.Mode, best.Delta, null, bestRd, winnerEval, out TxRdStats stats);
            if (stats.Valid)
            {
                int tokenOnly = stats.Rate - search.TxSizeCost(stats.TxSize, winnerEval);
                int rate = stats.Rate + ModeInfoCostY(inputs.Costs, modeCosts, size, best.Mode, best.Delta);
                long rd = RdCost(inputs.RdMult, rate, stats.Distortion);
                if (rd < bestRd)
                {
                    best = (best.Mode, best.Delta, stats, rate, tokenOnly);
                    bestRd = rd;
                }
            }
        }

        tokenOnlyRate = beat ? best.TokenOnly : int.MaxValue;
        return new IntraSearchResult(
            best.Mode,
            best.Delta,
            null,
            UvPredictionMode.Dc,
            0,
            0,
            0,
            best.Stats.TxSize,
            best.Stats.TxType,
            beat ? best.Rate : int.MaxValue,
            beat ? best.Stats.Distortion : long.MaxValue,
            beat ? bestRd : long.MaxValue,
            beat ? best.Stats.Types : null
        );
    }

    // av1_rd_pick_intra_mode_sb for a key frame block: the luma search, then where it beat bestRdIn the luma dry run
    // that stores CfL's luma and the chroma search; Rate, Distortion and RdCost are the block's totals with the
    // non-skip flag's rate (int.MaxValue, long.MaxValue when luma did not beat bestRdIn).
    internal static IntraSearchResult PickRd(
        in IntraBlock block,
        ushort[] source,
        ushort[] reconstruction,
        int stride,
        in IntraSearchInputs inputs,
        in LumaRdContext context,
        in ChromaRdContext? chroma,
        long bestRdIn
    )
    {
        IntraSearchResult luma = PickLuma(block, source, reconstruction, stride, inputs, context, bestRdIn, out _);
        if (luma.RdCost >= bestRdIn)
            return luma with { Rate = int.MaxValue, Distortion = long.MaxValue, RdCost = long.MaxValue };
        var uv = new ChromaSearchResult(UvPredictionMode.Dc, 0, 0, 0, 0, 0, 0, 0);
        if (chroma is ChromaRdContext c)
        {
            if (c.CflAllowed)
            {
                IntraEncode.Luma(
                    block,
                    source,
                    reconstruction,
                    stride,
                    luma.Mode,
                    luma.AngleDelta,
                    luma.Filter,
                    luma.TxSize,
                    luma.TxTypes!,
                    inputs,
                    context.Coefficients,
                    context.AboveEntropy,
                    context.LeftEntropy,
                    c.Cfl
                );
            }

            uv = PickChroma(c, inputs, context.Coefficients, luma.Mode, block.Size);
        }

        int rate = luma.Rate + uv.Rate + inputs.Costs.SkipTxfmCost(inputs.SkipContext, false);
        long distortion = luma.Distortion + uv.Distortion;
        return luma with
        {
            UvMode = uv.Mode,
            UvAngleDelta = uv.AngleDelta,
            CflAlphaIndex = uv.CflAlphaIndex,
            CflAlphaSigns = uv.CflAlphaSigns,
            Rate = rate,
            Distortion = distortion,
            RdCost = RdCost(inputs.RdMult, rate, distortion),
        };
    }

    // av1_rd_pick_intra_sbuv_mode without palette (screen content tools off) and without the chroma HOG prune:
    // UV modes in uv_rd_search_mode_order under the uv mode mask and the luma winner prune, CfL through
    // cfl_rd_pick_alpha, directional modes through rd_pick_intra_angle_sbuv, the others through av1_txfm_uvrd, all
    // at DEFAULT_EVAL's transform parameters.
    internal static ChromaSearchResult PickChroma(
        in ChromaRdContext c,
        in IntraSearchInputs inputs,
        CoefficientCosts coefficients,
        PredictionMode yMode,
        BlockSize size
    )
    {
        SpeedFeatures sf = inputs.Features;
        if (sf.ChromaIntraPruningWithHog != 0)
            throw new NotSupportedException("The chroma HOG prune is not ported.");
        var search = new ChromaSearch(c, inputs, coefficients, yMode, size);
        long bestRd = long.MaxValue;
        var best = new ChromaSearchResult(UvPredictionMode.Dc, 0, 0, 0, int.MaxValue, int.MaxValue, long.MaxValue, long.MaxValue);
        int maskIndex =
            System.Numerics.BitOperations.Log2((uint)Math.Max(TxSizes.Width(search.TxSize), TxSizes.Height(search.TxSize))) - 2;
        foreach (UvPredictionMode uv in UvRdModeOrder)
        {
            int modeRate = inputs.Costs.UvModeCost(c.CflAllowed, yMode, uv);
            if (RdCost(inputs.RdMult, modeRate, 0) > bestRd)
                continue;
            PredictionMode mode = ModeInfoWriter.UvIntraMode(uv);
            bool directional = mode is >= PredictionMode.V and <= PredictionMode.D67;
            if ((sf.IntraUvModeMask[maskIndex] & (1 << (int)uv)) == 0)
                continue;
            if (sf.PruneChromaModesUsingLumaWinner && (DerivedChromaModeUsed[(int)yMode] >> (int)uv & 1) == 0)
                continue;

            int angle = 0;
            int alphaIndex = 0;
            int alphaSigns = 0;
            TxRdStats stats;
            if (uv == UvPredictionMode.Cfl)
            {
                if (!c.CflAllowed || !search.PickCflAlpha(bestRd, sf.CflSearchRange, out stats, out alphaIndex, out alphaSigns))
                    continue;
            }
            else if (directional && ModeInfoWriter.UsesAngleDelta(size))
            {
                if (!search.PickAngle(uv, modeRate, bestRd, out stats, out angle))
                    continue;
            }
            else
            {
                if (uv == UvPredictionMode.Smooth && sf.PruneSmoothIntraModeForChroma && search.SmoothPruned())
                    continue;
                if (!search.TxfmUvrd(uv, 0, bestRd, out stats))
                    continue;
            }

            int rate = stats.Rate + search.ModeInfoCost(uv, modeRate, angle);
            long rd = RdCost(inputs.RdMult, rate, stats.Distortion);
            if (rd < bestRd)
            {
                bestRd = rd;
                best = new ChromaSearchResult(uv, angle, alphaIndex, alphaSigns, rate, stats.Rate, stats.Distortion, rd);
            }
        }

        return best;
    }

    // is_winner_mode_processing_enabled for an intra luma winner, with bypass_winner_mode_processing's level 1.
    private static bool WinnerModeProcessing(SpeedFeatures sf, uint sourceVariance, int qindex)
    {
        if (sf.PruneWinnerModeEvalLevel == 1 && sourceVariance < (uint)(64 - 48 * qindex / 256))
            return false;
        return sf.FastIntraTxTypeSearch != 0
            || sf.EnableWinnerModeForCoeffOpt
            || sf.EnableWinnerModeForTxSizeSrch
            || sf.EnableWinnerModeForUseTxDomainDist;
    }

    // intra_mode_info_cost_y without palette and intra block copy, filter intra unused.
    private static int ModeInfoCostY(ModeCosts costs, int modeCosts, BlockSize size, PredictionMode mode, int delta)
    {
        int total = costs.YMode[modeCosts + (int)mode];
        if (ModeInfoWriter.FilterIntraAllowed(mode, size))
            total += costs.FilterIntraCost(size, false);
        if (mode is >= PredictionMode.V and <= PredictionMode.D67 && ModeInfoWriter.UsesAngleDelta(size))
            total += costs.AngleDeltaCost(mode, delta);
        return total;
    }

    // prune_luma_odd_delta_angles_using_rd_cost: costs holds the mode's RD costs at delta + MAX_ANGLE_DELTA + 1.
    private static bool OddDeltaPruned(ReadOnlySpan<long> costs, int delta, long bestRd)
    {
        if ((delta & 1) == 0 || bestRd == long.MaxValue)
            return false;
        long threshold = bestRd + (bestRd >> 3);
        int index = delta + IntraPredictor.MaxAngleDelta + 1;
        return costs[index - 1] > threshold && costs[index + 1] > threshold;
    }

    // intra_model_rd with Hadamard transforms: the SATD of the prediction residual per transform block of txSize.
    private static long ModelRd(
        in IntraBlock block,
        ReadOnlySpan<ushort> source,
        Span<ushort> reconstruction,
        int stride,
        PredictionMode mode,
        int delta,
        TxSize txSize,
        int bitDepth
    )
    {
        int origin = block.MiRow * 4 * stride + block.MiCol * 4;
        int miWidth = BlockSizes.MiWidth(block.Size);
        int miHeight = BlockSizes.MiHeight(block.Size);
        int maxWide = miWidth + Math.Min(0, block.MiCols - block.MiCol - miWidth);
        int maxHigh = miHeight + Math.Min(0, block.MiRows - block.MiRow - miHeight);
        int w = TxSizes.Width(txSize);
        int h = TxSizes.Height(txSize);
        // A transform is at most 64x64 samples, so both fit the stack.
        Span<short> residual = stackalloc short[w * h];
        Span<int> coeff = stackalloc int[w * h];
        long satd = 0;
        for (int row = 0; row < maxHigh; row += h >> 2)
        {
            for (int col = 0; col < maxWide; col += w >> 2)
            {
                int offset = origin + 4 * (row * stride + col);
                IntraEdges edges = IntraEdge.Availability(block, txSize, row, col, mode, delta, false);
                IntraPredictor.Predict(mode, delta, null, txSize, edges, reconstruction, offset, stride, bitDepth);
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                        residual[y * w + x] = (short)(source[offset + y * stride + x] - reconstruction[offset + y * stride + x]);
                }

                Distortion.Hadamard(txSize, residual, w, coeff, bitDepth);
                satd += Distortion.Satd(coeff);
            }
        }

        return satd;
    }

    // get_model_rd_index_for_pruning.
    private static int ModelRdIndex(
        in IntraBlock block,
        SpeedFeatures sf,
        PredictionMode mode,
        PredictionMode above,
        PredictionMode left,
        int qindex
    )
    {
        int index = sf.TopIntraModelCountAllowed - 1;
        if (!sf.AdaptTopModelRdCountUsingNeighbors)
            return index;
        bool leftDiffers = block.HaveLeft && left != mode;
        bool aboveDiffers = block.HaveTop && above != mode;
        if (qindex <= 127 ? leftDiffers || aboveDiffers : leftDiffers && aboveDiffers)
            index = Math.Max(index - 1, 0);
        return index;
    }

    // prune_intra_y_mode: thresholds 1.0 against the top model costs and 1.5 against the best, compared as doubles.
    private static bool PruneYMode(long modelRd, ref long bestModelRd, Span<long> top, int index)
    {
        for (int i = 0; i < top.Length; i++)
        {
            if (modelRd < top[i])
            {
                for (int j = top.Length - 1; j > i; j--)
                    top[j] = top[j - 1];
                top[i] = modelRd;
                break;
            }
        }

        if (top[index] != long.MaxValue && modelRd > 1.0 * top[index])
            return true;
        if (modelRd != long.MaxValue && modelRd > 1.5 * bestModelRd)
            return true;
        if (modelRd < bestModelRd)
            bestModelRd = modelRd;
        return false;
    }

    // prune_intra_mode_with_hog for luma: the histogram of Sobel gradient directions over the block's inner pixels,
    // scored by av1_intra_hog_model with its output precision reduced; directional modes scoring at most threshold
    // are masked.
    private static void PruneWithHog(
        in IntraBlock block,
        ReadOnlySpan<ushort> s,
        int stride,
        float threshold,
        Span<bool> skipMask
    )
    {
        int rows = Math.Min(BlockSizes.Height(block.Size), (block.MiRows - block.MiRow) * 4);
        int cols = Math.Min(BlockSizes.Width(block.Size), (block.MiCols - block.MiCol) * 4);
        int origin = block.MiRow * 4 * stride + block.MiCol * 4;
        Span<float> hist = stackalloc float[HogBins];
        hist.Clear();
        float total = 0.1f;
        for (int r = 1; r < rows - 1; r++)
        {
            for (int c = 1; c < cols - 1; c++)
            {
                int i = origin + r * stride + c;
                int dx =
                    (s[i - stride + 1] + 2 * s[i + 1] + s[i + stride + 1])
                    - (s[i - stride - 1] + 2 * s[i - 1] + s[i + stride - 1]);
                int dy =
                    (s[i + stride - 1] + 2 * s[i + stride] + s[i + stride + 1])
                    - (s[i - stride - 1] + 2 * s[i - stride] + s[i - stride + 1]);
                if (dx == 0 && dy == 0)
                    continue;
                int temp = Math.Abs(dx) + Math.Abs(dy);
                total += temp;
                if (dx == 0)
                {
                    hist[0] += temp / 2;
                    hist[HogBins - 1] += temp / 2;
                }
                else
                {
                    hist[HogBin(dx, dy)] += temp;
                }
            }
        }

        for (int i = 0; i < HogBins; i++)
            hist[i] /= total;
        const float InversePrecision = (float)(1.0 / 512);
        for (int o = 0; o < HogModes; o++)
        {
            float value = HogBias[o];
            for (int i = 0; i < HogBins; i++)
                value += HogWeights[o * HogBins + i] * hist[i];
            float score = (int)((double)(value * 512) + 0.5) * InversePrecision;
            if (score <= threshold)
                skipMask[o + 1] = true;
        }
    }

    // get_hist_bin_idx.
    private static int HogBin(int dx, int dy)
    {
        int ratio = dy * (1 << 16) / dx;
        for (int i = 0; i < HogBins; i++)
        {
            if (ratio <= HogBinThresholds[i])
                return i;
        }

        return HogBins - 1;
    }

    private const int LumaModeCount = 61;
    private const int AngleDeltaRdCosts = 9;
    private const int HogBins = 32;
    private const int HogModes = 8;

    // The thresholds of prune_intra_mode_with_hog's caller, by intra_pruning_with_hog - 1.
    private static ReadOnlySpan<float> HogThresholds => [-1.2f, -1.2f, -0.6f, 0.4f];

    // intra_rd_search_mode_order.
    private static readonly PredictionMode[] RdModeOrder =
    [
        PredictionMode.Dc,
        PredictionMode.H,
        PredictionMode.V,
        PredictionMode.Smooth,
        PredictionMode.Paeth,
        PredictionMode.SmoothV,
        PredictionMode.SmoothH,
        PredictionMode.D135,
        PredictionMode.D203,
        PredictionMode.D157,
        PredictionMode.D67,
        PredictionMode.D113,
        PredictionMode.D45,
    ];

    // luma_delta_angles_order.
    private static ReadOnlySpan<sbyte> DeltaOrder => [-2, 2, -3, -1, 1, 3];

    // get_hist_bin_idx's thresholds.
    private static ReadOnlySpan<int> HogBinThresholds =>
        [
            -1334015,
            -441798,
            -261605,
            -183158,
            -138560,
            -109331,
            -88359,
            -72303,
            -59392,
            -48579,
            -39272,
            -30982,
            -23445,
            -16400,
            -9715,
            -3194,
            3227,
            9748,
            16433,
            23478,
            31015,
            39305,
            48611,
            59425,
            72336,
            88392,
            109364,
            138593,
            183191,
            261638,
            441831,
            int.MaxValue,
        ];

    // av1_intra_hog_model_bias.
    private static ReadOnlySpan<float> HogBias =>
        [0.450578f, 0.695518f, -0.717944f, -0.639894f, -0.602019f, -0.453454f, 0.055857f, -0.465480f];

    // av1_intra_hog_model_weights.
    // csharpier-ignore
    private static ReadOnlySpan<float> HogWeights =>
    [
        -3.076402f, -3.757063f, -3.275266f, -3.180665f, -3.452105f, -3.216593f,
        -2.871212f, -3.134296f, -1.822324f, -2.401411f, -1.541016f, -1.195322f,
        -0.434156f, 0.322868f, 2.260546f, 3.368715f, 3.989290f, 3.308487f,
        2.277893f, 0.923793f, 0.026412f, -0.385174f, -0.718622f, -1.408867f,
        -1.050558f, -2.323941f, -2.225827f, -2.585453f, -3.054283f, -2.875087f,
        -2.985709f, -3.447155f, 3.758139f, 3.204353f, 2.170998f, 0.826587f,
        -0.269665f, -0.702068f, -1.085776f, -2.175249f, -1.623180f, -2.975142f,
        -2.779629f, -3.190799f, -3.521900f, -3.375480f, -3.319355f, -3.897389f,
        -3.172334f, -3.594528f, -2.879132f, -2.547777f, -2.921023f, -2.281844f,
        -1.818988f, -2.041771f, -0.618268f, -1.396458f, -0.567153f, -0.285868f,
        -0.088058f, 0.753494f, 2.092413f, 3.215266f, -3.300277f, -2.748658f,
        -2.315784f, -2.423671f, -2.257283f, -2.269583f, -2.196660f, -2.301076f,
        -2.646516f, -2.271319f, -2.254366f, -2.300102f, -2.217960f, -2.473300f,
        -2.116866f, -2.528246f, -3.314712f, -1.701010f, -0.589040f, -0.088077f,
        0.813112f, 1.702213f, 2.653045f, 3.351749f, 3.243554f, 3.199409f,
        2.437856f, 1.468854f, 0.533039f, -0.099065f, -0.622643f, -2.200732f,
        -4.228861f, -2.875263f, -1.273956f, -0.433280f, 0.803771f, 1.975043f,
        3.179528f, 3.939064f, 3.454379f, 3.689386f, 3.116411f, 1.970991f,
        0.798406f, -0.628514f, -1.252546f, -2.825176f, -4.090178f, -3.777448f,
        -3.227314f, -3.479403f, -3.320569f, -3.159372f, -2.729202f, -2.722341f,
        -3.054913f, -2.742923f, -2.612703f, -2.662632f, -2.907314f, -3.117794f,
        -3.102660f, -3.970972f, -4.891357f, -3.935582f, -3.347758f, -2.721924f,
        -2.219011f, -1.702391f, -0.866529f, -0.153743f, 0.107733f, 1.416882f,
        2.572884f, 3.607755f, 3.974820f, 3.997783f, 2.970459f, 0.791687f,
        -1.478921f, -1.228154f, -1.216955f, -1.765932f, -1.951003f, -1.985301f,
        -1.975881f, -1.985593f, -2.422371f, -2.419978f, -2.531288f, -2.951853f,
        -3.071380f, -3.277027f, -3.373539f, -4.462010f, -0.967888f, 0.805524f,
        2.794130f, 3.685984f, 3.745195f, 3.252444f, 2.316108f, 1.399146f,
        -0.136519f, -0.162811f, -1.004357f, -1.667911f, -1.964662f, -2.937579f,
        -3.019533f, -3.942766f, -5.102767f, -3.882073f, -3.532027f, -3.451956f,
        -2.944015f, -2.643064f, -2.529872f, -2.077290f, -2.809965f, -1.803734f,
        -1.783593f, -1.662585f, -1.415484f, -1.392673f, -0.788794f, -1.204819f,
        -1.998864f, -1.182102f, -0.892110f, -1.317415f, -1.359112f, -1.522867f,
        -1.468552f, -1.779072f, -2.332959f, -2.160346f, -2.329387f, -2.631259f,
        -2.744936f, -3.052494f, -2.787363f, -3.442548f, -4.245075f, -3.032172f,
        -2.061609f, -1.768116f, -1.286072f, -0.706587f, -0.192413f, 0.386938f,
        0.716997f, 1.481393f, 2.216702f, 2.737986f, 3.109809f, 3.226084f,
        2.490098f, -0.095827f, -3.864816f, -3.507248f, -3.128925f, -2.908251f,
        -2.883836f, -2.881411f, -2.524377f, -2.624478f, -2.399573f, -2.367718f,
        -1.918255f, -1.926277f, -1.694584f, -1.723790f, -0.966491f, -1.183115f,
        -1.430687f, 0.872896f, 2.766550f, 3.610080f, 3.578041f, 3.334928f,
        2.586680f, 1.895721f, 1.122195f, 0.488519f, -0.140689f, -0.799076f,
        -1.222860f, -1.502437f, -1.900969f, -3.206816f,
    ];

    // should_prune_intra_modes_using_neighbors.
    private static bool PruneUsingNeighbours(
        in IntraBlock block,
        bool enabled,
        PredictionMode mode,
        PredictionMode above,
        PredictionMode left
    ) => enabled && mode != PredictionMode.Dc && block.HaveTop && mode != above && block.HaveLeft && mode != left;

    // av1_foreach_transformed_block_in_plane with av1_estimate_block_intra over the luma plane: false when the SAD
    // pruning drops the mode.
    private static bool EstimateLuma(
        in IntraBlock block,
        ReadOnlySpan<ushort> source,
        Span<ushort> reconstruction,
        int stride,
        in IntraSearchInputs inputs,
        PredictionMode mode,
        TxSize txSize,
        BlockSize txBlockSize,
        ref NonRdState state
    )
    {
        state.Rate = 0;
        state.Dist = 0;
        state.Skippable = true;
        int origin = block.MiRow * 4 * stride + block.MiCol * 4;
        int width = BlockSizes.MiWidth(block.Size);
        int height = BlockSizes.MiHeight(block.Size);
        int maxWide = width + Math.Min(0, block.MiCols - block.MiCol - width);
        int maxHigh = height + Math.Min(0, block.MiRows - block.MiRow - height);
        int txWide = TxSizes.Width(txSize) >> 2;
        int txHigh = TxSizes.Height(txSize) >> 2;
        for (int row = 0; row < maxHigh; row += txHigh)
        {
            for (int col = 0; col < maxWide; col += txWide)
            {
                int offset = origin + 4 * (row * stride + col);
                IntraEdges edges = IntraEdge.Availability(block, txSize, row, col, mode, 0, false);
                IntraPredictor.Predict(mode, 0, null, txSize, edges, reconstruction, offset, stride, inputs.BitDepth);
                if (state.PruneOnSad)
                {
                    uint sad = Distortion.Sad(
                        source[origin..],
                        stride,
                        reconstruction[origin..],
                        stride,
                        BlockSizes.Width(block.Size),
                        BlockSizes.Height(block.Size)
                    );
                    uint threshold = state.BestSad != uint.MaxValue ? state.BestSad + (state.BestSad >> 4) : uint.MaxValue;
                    if (sad > threshold)
                        return false;
                    if (sad < state.BestSad)
                        state.BestSad = sad;
                }

                TxSize yrdSize = (TxSize)Math.Min((int)txSize, (int)TxSize.Tx16x16);
                (int rate, long dist, bool skippable) = BlockYrd(
                    block,
                    source,
                    reconstruction,
                    offset,
                    stride,
                    txBlockSize,
                    yrdSize,
                    inputs
                );
                state.Skippable = skippable;
                state.Rate += rate;
                state.Dist += dist;
            }
        }

        return true;
    }

    // av1_block_yrd: the Hadamard (or 4x4 DCT) rate and distortion estimate of the residual of `size` at `offset`, in
    // transform units of `txSize` (TX_4X4, TX_8X8 or TX_16X16), clipped to the block's part inside the frame; its
    // rate is clobbered by the caller when every unit is skippable.
    private static (int Rate, long Dist, bool Skippable) BlockYrd(
        in IntraBlock block,
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<ushort> prediction,
        int offset,
        int stride,
        BlockSize size,
        TxSize txSize,
        in IntraSearchInputs inputs
    )
    {
        int units4Wide = BlockSizes.MiWidth(size);
        int units4High = BlockSizes.MiHeight(size);
        int step = 1 << ((int)txSize << 1);
        int blockStep = 1 << (int)txSize;
        int blockWidth = BlockSizes.MiWidth(block.Size);
        int blockHeight = BlockSizes.MiHeight(block.Size);
        int maxWide = units4Wide + Math.Min(0, block.MiCols - block.MiCol - blockWidth);
        int maxHigh = units4High + Math.Min(0, block.MiRows - block.MiRow - blockHeight);
        int bw = 4 * units4Wide;
        int bh = 4 * units4High;
        bool lowbd = inputs.BitDepth == 8;

        // A block is at most 64x64 samples.
        Span<short> diff = stackalloc short[bw * bh];
        for (int y = 0; y < bh; y++)
        {
            for (int x = 0; x < bw; x++)
                diff[y * bw + x] = (short)(source[offset + y * stride + x] - prediction[offset + y * stride + x]);
        }

        int count = step << 4;
        Span<short> lowCoeff = stackalloc short[256];
        Span<short> lowQcoeff = stackalloc short[256];
        Span<short> lowDqcoeff = stackalloc short[256];
        Span<int> coeff = stackalloc int[256];
        Span<int> qcoeff = stackalloc int[256];
        Span<int> dqcoeff = stackalloc int[256];
        ReadOnlySpan<short> scan = txSize switch
        {
            TxSize.Tx16x16 => lowbd ? ScanLp16x16Transpose : ScanFp16x16Transpose,
            TxSize.Tx8x8 => Scan8x8Transpose,
            _ => TxSizes.Scan(TxSize.Tx4x4, TxType.DctDct)[..16],
        };
        Quantizer q = inputs.Quantizer;
        bool skippable = true;
        int eobCost = 0;
        int rate = 0;
        long dist = 0;
        for (int r = 0; r < maxHigh; r += blockStep)
        {
            for (int c = 0; c < maxWide; c += blockStep)
            {
                ReadOnlySpan<short> residual = diff[((r * bw + c) << 2)..];
                int eob;
                if (lowbd)
                {
                    if (txSize == TxSize.Tx4x4)
                    {
                        Distortion.Fdct4x4(residual, bw, coeff, lowPrecision: true);
                        for (int i = 0; i < 16; i++)
                            lowCoeff[i] = (short)coeff[i];
                    }
                    else
                    {
                        Distortion.HadamardLp(txSize, residual, bw, lowCoeff);
                    }

                    eob = q.QuantizeLp(lowCoeff, lowQcoeff, lowDqcoeff, scan);
                    if (eob == 1)
                        rate += Math.Abs((int)lowQcoeff[0]);
                    else if (eob > 1)
                        rate += Distortion.Satd(lowQcoeff[..count]);
                    dist += Distortion.BlockErrorLp(lowCoeff[..count], lowDqcoeff[..count]) >> 2;
                }
                else
                {
                    if (txSize == TxSize.Tx4x4)
                        Distortion.Fdct4x4(residual, bw, coeff, lowPrecision: false);
                    else
                        Distortion.Hadamard(txSize, residual, bw, coeff, 8);
                    eob = q.QuantizeFpClamped(coeff, qcoeff, dqcoeff, scan);
                    if (eob == 1)
                        rate += Math.Abs(qcoeff[0]);
                    else if (eob > 1)
                        rate += Distortion.Satd(qcoeff[..count]);
                    dist += Distortion.BlockError(coeff[..count], dqcoeff[..count], inputs.BitDepth, out _) >> 2;
                }

                skippable &= eob == 0;
                eobCost += System.Numerics.BitOperations.Log2((uint)(eob + 1));
            }
        }

        rate <<= 2 + ProbCostShift;
        rate += eobCost << ProbCostShift;
        return (rate, dist, skippable);
    }

    private struct NonRdState
    {
        internal bool PruneOnSad;
        internal uint BestSad;
        internal int Rate;
        internal long Dist;
        internal bool Skippable;
    }

    // intra_mode_context, by PREDICTION_MODE.
    private static ReadOnlySpan<byte> ModeContext => [0, 1, 2, 3, 4, 4, 4, 4, 3, 0, 1, 2, 0];

    // default_scan_8x8_transpose.
    private static ReadOnlySpan<short> Scan8x8Transpose =>
        [
            0,
            8,
            1,
            2,
            9,
            16,
            24,
            17,
            10,
            3,
            4,
            11,
            18,
            25,
            32,
            40,
            33,
            26,
            19,
            12,
            5,
            6,
            13,
            20,
            27,
            34,
            41,
            48,
            56,
            49,
            42,
            35,
            28,
            21,
            14,
            7,
            15,
            22,
            29,
            36,
            43,
            50,
            57,
            58,
            51,
            44,
            37,
            30,
            23,
            31,
            38,
            45,
            52,
            59,
            60,
            53,
            46,
            39,
            47,
            54,
            61,
            62,
            55,
            63,
        ];

    // default_scan_lp_16x16_transpose.
    private static ReadOnlySpan<short> ScanLp16x16Transpose =>
        [
            0,
            8,
            2,
            4,
            10,
            16,
            24,
            18,
            12,
            6,
            64,
            14,
            20,
            26,
            32,
            40,
            34,
            28,
            22,
            72,
            66,
            68,
            74,
            80,
            30,
            36,
            42,
            48,
            56,
            50,
            44,
            38,
            88,
            82,
            76,
            70,
            128,
            78,
            84,
            90,
            96,
            46,
            52,
            58,
            1,
            9,
            3,
            60,
            54,
            104,
            98,
            92,
            86,
            136,
            130,
            132,
            138,
            144,
            94,
            100,
            106,
            112,
            62,
            5,
            11,
            17,
            25,
            19,
            13,
            7,
            120,
            114,
            108,
            102,
            152,
            146,
            140,
            134,
            192,
            142,
            148,
            154,
            160,
            110,
            116,
            122,
            65,
            15,
            21,
            27,
            33,
            41,
            35,
            29,
            23,
            73,
            67,
            124,
            118,
            168,
            162,
            156,
            150,
            200,
            194,
            196,
            202,
            208,
            158,
            164,
            170,
            176,
            126,
            69,
            75,
            81,
            31,
            37,
            43,
            49,
            57,
            51,
            45,
            39,
            89,
            83,
            77,
            71,
            184,
            178,
            172,
            166,
            216,
            210,
            204,
            198,
            206,
            212,
            218,
            224,
            174,
            180,
            186,
            129,
            79,
            85,
            91,
            97,
            47,
            53,
            59,
            61,
            55,
            105,
            99,
            93,
            87,
            137,
            131,
            188,
            182,
            232,
            226,
            220,
            214,
            222,
            228,
            234,
            240,
            190,
            133,
            139,
            145,
            95,
            101,
            107,
            113,
            63,
            121,
            115,
            109,
            103,
            153,
            147,
            141,
            135,
            248,
            242,
            236,
            230,
            238,
            244,
            250,
            193,
            143,
            149,
            155,
            161,
            111,
            117,
            123,
            125,
            119,
            169,
            163,
            157,
            151,
            201,
            195,
            252,
            246,
            254,
            197,
            203,
            209,
            159,
            165,
            171,
            177,
            127,
            185,
            179,
            173,
            167,
            217,
            211,
            205,
            199,
            207,
            213,
            219,
            225,
            175,
            181,
            187,
            189,
            183,
            233,
            227,
            221,
            215,
            223,
            229,
            235,
            241,
            191,
            249,
            243,
            237,
            231,
            239,
            245,
            251,
            253,
            247,
            255,
        ];

    // default_scan_fp_16x16_transpose.
    private static ReadOnlySpan<short> ScanFp16x16Transpose =>
        [
            0,
            4,
            2,
            8,
            6,
            16,
            20,
            18,
            12,
            10,
            64,
            14,
            24,
            22,
            32,
            36,
            34,
            28,
            26,
            68,
            66,
            72,
            70,
            80,
            30,
            40,
            38,
            48,
            52,
            50,
            44,
            42,
            84,
            82,
            76,
            74,
            128,
            78,
            88,
            86,
            96,
            46,
            56,
            54,
            1,
            5,
            3,
            60,
            58,
            100,
            98,
            92,
            90,
            132,
            130,
            136,
            134,
            144,
            94,
            104,
            102,
            112,
            62,
            9,
            7,
            17,
            21,
            19,
            13,
            11,
            116,
            114,
            108,
            106,
            148,
            146,
            140,
            138,
            192,
            142,
            152,
            150,
            160,
            110,
            120,
            118,
            65,
            15,
            25,
            23,
            33,
            37,
            35,
            29,
            27,
            69,
            67,
            124,
            122,
            164,
            162,
            156,
            154,
            196,
            194,
            200,
            198,
            208,
            158,
            168,
            166,
            176,
            126,
            73,
            71,
            81,
            31,
            41,
            39,
            49,
            53,
            51,
            45,
            43,
            85,
            83,
            77,
            75,
            180,
            178,
            172,
            170,
            212,
            210,
            204,
            202,
            206,
            216,
            214,
            224,
            174,
            184,
            182,
            129,
            79,
            89,
            87,
            97,
            47,
            57,
            55,
            61,
            59,
            101,
            99,
            93,
            91,
            133,
            131,
            188,
            186,
            228,
            226,
            220,
            218,
            222,
            232,
            230,
            240,
            190,
            137,
            135,
            145,
            95,
            105,
            103,
            113,
            63,
            117,
            115,
            109,
            107,
            149,
            147,
            141,
            139,
            244,
            242,
            236,
            234,
            238,
            248,
            246,
            193,
            143,
            153,
            151,
            161,
            111,
            121,
            119,
            125,
            123,
            165,
            163,
            157,
            155,
            197,
            195,
            252,
            250,
            254,
            201,
            199,
            209,
            159,
            169,
            167,
            177,
            127,
            181,
            179,
            173,
            171,
            213,
            211,
            205,
            203,
            207,
            217,
            215,
            225,
            175,
            185,
            183,
            189,
            187,
            229,
            227,
            221,
            219,
            223,
            233,
            231,
            241,
            191,
            245,
            243,
            237,
            235,
            239,
            249,
            247,
            253,
            251,
            255,
        ];
}
