// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/txb_rdopt.c, av1/encoder/txb_rdopt_utils.h, av1/encoder/encodetxb.h, av1/common/txb_common.h, av1/encoder/rd.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Quant;

// The coefficient costs av1_optimize_txb reads for one transform size's entropy context and one plane type: the
// LV_MAP_COEFF_COST arrays and the LV_MAP_EOB_COST row of the size's eob group, each flattened row by row.
internal sealed class TxbCosts
{
    internal const int BaseWidth = 8;
    internal const int LpsWidth = 26;

    internal TxbCosts(int[] txbSkip, int[] baseEob, int[] @base, int[] eobExtra, int[] dcSign, int[] lps, int[] eob)
    {
        Check(txbSkip, 13 * 2, nameof(txbSkip));
        Check(baseEob, 4 * 3, nameof(baseEob));
        Check(@base, 42 * BaseWidth, nameof(@base));
        Check(eobExtra, 9 * 2, nameof(eobExtra));
        Check(dcSign, 3 * 2, nameof(dcSign));
        Check(lps, 21 * LpsWidth, nameof(lps));
        Check(eob, 2 * 11, nameof(eob));
        TxbSkip = txbSkip;
        BaseEob = baseEob;
        Base = @base;
        EobExtra = eobExtra;
        DcSign = dcSign;
        Lps = lps;
        Eob = eob;
    }

    // txb_skip_cost[TXB_SKIP_CONTEXTS][2].
    internal int[] TxbSkip { get; }

    // base_eob_cost[SIG_COEF_CONTEXTS_EOB][3].
    internal int[] BaseEob { get; }

    // base_cost[SIG_COEF_CONTEXTS][8]: the costs of levels 0 to 3, then the cost differences of one level lower.
    internal int[] Base { get; }

    // eob_extra_cost[EOB_COEF_CONTEXTS][2].
    internal int[] EobExtra { get; }

    // dc_sign_cost[DC_SIGN_CONTEXTS][2].
    internal int[] DcSign { get; }

    // lps_cost[LEVEL_CONTEXTS][COEFF_BASE_RANGE + 1 + COEFF_BASE_RANGE + 1].
    internal int[] Lps { get; }

    // eob_cost[2][11] of the size's eob group.
    internal int[] Eob { get; }

    private static void Check(int[] array, int length, string name)
    {
        ArgumentNullException.ThrowIfNull(array, name);
        if (array.Length != length)
            throw new ArgumentException($"The table holds {array.Length} costs, not {length}.", name);
    }
}

// av1_optimize_txb: the trellis that lowers quantised levels, or moves the end of block, where the rate it saves is
// worth more than the distortion it adds, at the tune=psnr rate multiplier of an intra block.
internal static class Trellis
{
    private const int ProbCostShift = 9;
    private const int RdDivBits = 7;
    private const int NumBaseLevels = 2;
    private const int CoeffBaseRange = 12;
    private const int MaxNonZero = 2;
    private const int RateShift = 5;

    // av1_cost_literal(1).
    private const int OneBitCost = 1 << ProbCostShift;

    // plane_rd_mult and plane_rd_mult_chroma of an intra block, by plane type.
    private static ReadOnlySpan<int> PlaneRdMult => [17, 20];

    private static ReadOnlySpan<int> PlaneRdMultChroma => [17, 13];

    // golomb_bits_cost and golomb_cost_diff.
    // csharpier-ignore-start
    private static ReadOnlySpan<int> GolombBitsCost =>
    [
        0, 512, 512 * 3, 512 * 3, 512 * 5, 512 * 5, 512 * 5, 512 * 5,
        512 * 7, 512 * 7, 512 * 7, 512 * 7, 512 * 7, 512 * 7, 512 * 7, 512 * 7,
        512 * 9, 512 * 9, 512 * 9, 512 * 9, 512 * 9, 512 * 9, 512 * 9, 512 * 9,
        512 * 9, 512 * 9, 512 * 9, 512 * 9, 512 * 9, 512 * 9, 512 * 9, 512 * 9,
    ];

    private static ReadOnlySpan<int> GolombCostDiff =>
    [
        0, 512, 512 * 2, 0, 512 * 2, 0, 0, 0, 512 * 2, 0, 0, 0, 0, 0, 0, 0,
        512 * 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
    ];
    // csharpier-ignore-end

    // The trellis's rate multiplier from the block's x->rdmult (av1_optimize_txb at tune=psnr, intra).
    internal static long RdMult(int blockRdMult, int sharpness, int plane, int bitDepth, bool chromaTrellisRdMult)
    {
        int planeType = plane > 0 ? 1 : 0;
        int mult = (chromaTrellisRdMult ? PlaneRdMultChroma : PlaneRdMult)[planeType] << (2 * (bitDepth - 8));
        return RoundPowerOfTwo((long)blockRdMult * (8 - sharpness) * mult, RateShift);
    }

    // Optimises qcoeffs and dqcoeffs (the fp quantisation of tcoeffs, end of block eob > 0) in place and returns the
    // new end of block; rate is the block's coefficient rate with txTypeCost, the intra transform type's cost where
    // libaom adds one (luma, a set of more than one type, a lossy block), or 0.
    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static int Optimize(
        ReadOnlySpan<int> tcoeffs,
        Span<int> qcoeffs,
        Span<int> dqcoeffs,
        int eob,
        TxSize txSize,
        TxType txType,
        Quantizer quantizer,
        TxbCosts costs,
        int skipContext,
        int dcSignContext,
        long rdmult,
        int sharpness,
        int txTypeCost,
        out int rate
    )
    {
        ArgumentNullException.ThrowIfNull(quantizer);
        ArgumentNullException.ThrowIfNull(costs);
        ArgumentOutOfRangeException.ThrowIfLessThan(eob, 1);
        int width = TxSizes.CodedWidth(txSize);
        int height = TxSizes.CodedHeight(txSize);
        Span<ushort> levels = stackalloc ushort[CoefficientWriter.LevelsSize];
        levels = levels[..CoefficientWriter.LevelsLength(width, System.Numerics.BitOperations.Log2((uint)height))];
        CoefficientWriter.InitLevels(qcoeffs, width, height, levels);
        var block = new Block
        {
            TCoeffs = tcoeffs,
            QCoeffs = qcoeffs,
            DqCoeffs = dqcoeffs,
            Levels = levels,
            Scan = TxSizes.Scan(txSize, txType),
            Offsets = TxSizes.NzMapContextOffset(txSize),
            Class = TxSizes.Class(txType),
            Bhl = System.Numerics.BitOperations.Log2((uint)height),
            Width = width,
            RdMult = rdmult,
            Shift = TxSizes.Scale(txSize),
            DcDequant = quantizer.DcDequant,
            AcDequant = quantizer.AcDequant,
            Costs = costs,
            DcSignContext = dcSignContext,
            Sharpness = sharpness,
        };

        int nonSkipCost = costs.TxbSkip[skipContext * 2];
        int skipCost = costs.TxbSkip[skipContext * 2 + 1];
        int accuRate = EobCost(eob, ref block);
        long accuDist = 0;
        int si = eob - 1;
        int ci = block.Scan[si];
        int absQc = Math.Abs(qcoeffs[ci]);
        int nzNum = 1;
        Span<int> nzCi = [ci, 0, 0];
        if (absQc >= 2)
        {
            UpdateGeneral(ref accuRate, ref accuDist, si, eob, ref block);
            si--;
        }
        else
        {
            int context = CoefficientWriter.EobContext(si, width, block.Bhl);
            accuRate += CoeffCostEob(ci, absQc, qcoeffs[ci] < 0 ? 1 : 0, context, ref block);
            accuDist += Distortion(tcoeffs[ci], dqcoeffs[ci], block.Shift) - Distortion(tcoeffs[ci], 0, block.Shift);
            si--;
        }

        for (; si >= 0 && nzNum <= MaxNonZero; si--)
            UpdateEob(ref accuRate, ref accuDist, ref eob, ref nzNum, nzCi, si, ref block);

        if (si == -1 && nzNum <= MaxNonZero && sharpness == 0)
        {
            long rd = RdCost(rdmult, accuRate + nonSkipCost, accuDist);
            if (RdCost(rdmult, skipCost, 0) < rd)
            {
                for (int i = 0; i < nzNum; i++)
                {
                    qcoeffs[nzCi[i]] = 0;
                    dqcoeffs[nzCi[i]] = 0;
                }

                accuRate = 0;
                eob = 0;
            }
        }

        // Each call compiles for its class alone.
        if (si >= 1)
        {
            accuRate += block.Class switch
            {
                TxClass.TwoD => UpdateSimple(si, ref block, TxClass.TwoD),
                TxClass.Horizontal => UpdateSimple(si, ref block, TxClass.Horizontal),
                _ => UpdateSimple(si, ref block, TxClass.Vertical),
            };
            si = 0;
        }

        if (si == 0)
        {
            long ignored = 0;
            UpdateGeneral(ref accuRate, ref ignored, si, eob, ref block);
        }

        rate = accuRate + (eob == 0 ? skipCost : nonSkipCost + txTypeCost);
        return eob;
    }

    // av1_cost_coeffs_txb (warehouse_efficients_txb): the rate of coding qcoeffs as they are, with txTypeCost as in
    // Optimize; an empty block costs its skip flag alone.
    [SkipLocalsInit]
    internal static int CostCoefficients(
        ReadOnlySpan<int> qcoeffs,
        int eob,
        TxSize txSize,
        TxType txType,
        TxbCosts costs,
        int skipContext,
        int dcSignContext,
        int txTypeCost
    )
    {
        ArgumentNullException.ThrowIfNull(costs);
        if (eob == 0)
            return costs.TxbSkip[skipContext * 2 + 1];
        int width = TxSizes.CodedWidth(txSize);
        int height = TxSizes.CodedHeight(txSize);
        Span<ushort> levels = stackalloc ushort[CoefficientWriter.LevelsSize];
        levels = levels[..CoefficientWriter.LevelsLength(width, System.Numerics.BitOperations.Log2((uint)height))];
        CoefficientWriter.InitLevels(qcoeffs, width, height, levels);
        var block = new Block
        {
            Levels = levels,
            Offsets = TxSizes.NzMapContextOffset(txSize),
            Class = TxSizes.Class(txType),
            Bhl = System.Numerics.BitOperations.Log2((uint)height),
            Width = width,
            Costs = costs,
            DcSignContext = dcSignContext,
        };
        ReadOnlySpan<short> scan = TxSizes.Scan(txSize, txType);
        int cost = costs.TxbSkip[skipContext * 2] + txTypeCost + EobCost(eob, ref block);

        int c = eob - 1;
        int pos = scan[c];
        int last = qcoeffs[pos];
        if (last != 0)
        {
            int level = Math.Abs(last);
            cost += costs.BaseEob[CoefficientWriter.EobContext(c, width, block.Bhl) * 3 + Math.Min(level, 3) - 1];
            if (level > NumBaseLevels)
                cost += BrCost(level, BrContextEob(pos, block.Bhl, block.Class), ref block);
            if (c == 0)
                return cost + costs.DcSign[dcSignContext * 2 + (last < 0 ? 1 : 0)];
            cost += OneBitCost;
        }

        for (c = eob - 2; c >= 1; c--)
        {
            pos = scan[c];
            int context = CoefficientWriter.NzMapContext(levels, pos, block.Bhl, block.Offsets, block.Class);
            int level = Math.Abs(qcoeffs[pos]);
            cost += costs.Base[context * TxbCosts.BaseWidth + Math.Min(level, 3)];
            if (level == 0)
                continue;
            cost += OneBitCost;
            if (level > NumBaseLevels)
                cost += BrCost(level, CoefficientWriter.BrContext(levels, pos, block.Bhl, block.Class), ref block);
        }

        pos = scan[0];
        int dc = qcoeffs[pos];
        int dcLevel = Math.Abs(dc);
        cost += costs.Base[
            CoefficientWriter.NzMapContext(levels, pos, block.Bhl, block.Offsets, block.Class) * TxbCosts.BaseWidth
                + Math.Min(dcLevel, 3)
        ];
        if (dcLevel != 0)
        {
            cost += costs.DcSign[dcSignContext * 2 + (dc < 0 ? 1 : 0)];
            if (dcLevel > NumBaseLevels)
                cost += BrCost(dcLevel, CoefficientWriter.BrContext(levels, pos, block.Bhl, block.Class), ref block);
        }

        return cost;
    }

    // update_coeff_general: a coefficient whose context needs the general form (the last one or DC).
    private static void UpdateGeneral(ref int accuRate, ref long accuDist, int si, int eob, ref Block b)
    {
        int ci = b.Scan[si];
        int qc = b.QCoeffs[ci];
        bool isLast = si == eob - 1;
        int context = isLast
            ? CoefficientWriter.EobContext(si, b.Width, b.Bhl)
            : CoefficientWriter.NzMapContext(b.Levels, ci, b.Bhl, b.Offsets, b.Class);
        if (qc == 0)
        {
            accuRate += b.Costs.Base[context * TxbCosts.BaseWidth];
            return;
        }

        int sign = qc < 0 ? 1 : 0;
        int absQc = Math.Abs(qc);
        int tqc = b.TCoeffs[ci];
        long dist = Distortion(tqc, b.DqCoeffs[ci], b.Shift);
        long dist0 = Distortion(tqc, 0, b.Shift);
        int rateHere = CoeffCostGeneral(isLast, ci, absQc, sign, context, ref b);
        long rd = RdCost(b.RdMult, rateHere, dist);

        int qcLow;
        int dqcLow;
        int absQcLow;
        long distLow;
        int rateLow;
        if (absQc == 1)
        {
            absQcLow = qcLow = dqcLow = 0;
            distLow = dist0;
            rateLow = b.Costs.Base[context * TxbCosts.BaseWidth];
        }
        else
        {
            (qcLow, dqcLow) = Lower(absQc, sign, Dequant(ci, ref b), b.Shift);
            absQcLow = absQc - 1;
            distLow = Distortion(tqc, dqcLow, b.Shift);
            rateLow = CoeffCostGeneral(isLast, ci, absQcLow, sign, context, ref b);
        }

        if (RdCost(b.RdMult, rateLow, distLow) < rd)
        {
            b.QCoeffs[ci] = qcLow;
            b.DqCoeffs[ci] = dqcLow;
            b.Levels[CoefficientWriter.PaddedIndex(ci, b.Bhl)] = CoefficientWriter.Counted(absQcLow);
            accuRate += rateLow;
            accuDist += distLow - dist0;
        }
        else
        {
            accuRate += rateHere;
            accuDist += dist - dist0;
        }
    }

    // update_coeff_simple of the coefficients from si down to 1, neither DC nor the last one; returns their rate.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int UpdateSimple(int si, ref Block b, TxClass txClass)
    {
        ReadOnlySpan<short> scan = b.Scan[..(si + 1)];
        ReadOnlySpan<int> baseCosts = b.Costs.Base;
        Span<ushort> levels = b.Levels;
        ReadOnlySpan<byte> offsets = b.Offsets;
        Span<int> qcoeffs = b.QCoeffs;
        int bhl = b.Bhl;
        int rate = 0;
        for (int i = scan.Length - 1; i >= 1; i--)
        {
            int ci = scan[i];
            int qc = qcoeffs[ci];
            int context = CoefficientWriter.NzMapContext(levels, ci, bhl, offsets, txClass);
            rate += qc == 0 ? baseCosts[context * TxbCosts.BaseWidth] : UpdateSimpleLevel(ci, qc, context, ref b);
        }

        return rate;
    }

    private static int UpdateSimpleLevel(int ci, int qc, int context, ref Block b)
    {
        int absQc = Math.Abs(qc);
        int absTqc = Math.Abs(b.TCoeffs[ci]);
        int absDqc = Math.Abs(b.DqCoeffs[ci]);
        int rateHere = TwoCoeffCostSimple(ci, absQc, context, ref b, out int rateLow);
        if (absDqc < absTqc)
            return rateHere;

        int dqv = Dequant(ci, ref b);
        long rd = RdCost(b.RdMult, rateHere, Distortion(absTqc, absDqc, b.Shift));
        int absQcLow = absQc - 1;
        int absDqcLow = (absQcLow * dqv) >> b.Shift;
        long rdLow = RdCost(b.RdMult, rateLow, Distortion(absTqc, absDqcLow, b.Shift));
        bool allowLower = b.Sharpness == 0 || absQc > 1;
        if (rdLow >= rd || !allowLower)
            return rateHere;

        bool negative = qc < 0;
        b.QCoeffs[ci] = negative ? -absQcLow : absQcLow;
        b.DqCoeffs[ci] = negative ? -absDqcLow : absDqcLow;
        b.Levels[CoefficientWriter.PaddedIndex(ci, b.Bhl)] = CoefficientWriter.Counted(absQcLow);
        return rateLow;
    }

    // update_coeff_eob: a coefficient near the end of block, which may also become the new last one.
    private static void UpdateEob(
        ref int accuRate,
        ref long accuDist,
        ref int eob,
        ref int nzNum,
        Span<int> nzCi,
        int si,
        ref Block b
    )
    {
        int ci = b.Scan[si];
        int qc = b.QCoeffs[ci];
        int context = CoefficientWriter.NzMapContext(b.Levels, ci, b.Bhl, b.Offsets, b.Class);
        if (qc == 0)
        {
            accuRate += b.Costs.Base[context * TxbCosts.BaseWidth];
            return;
        }

        int dqv = Dequant(ci, ref b);
        bool lowerLevel = false;
        int absQc = Math.Abs(qc);
        int tqc = b.TCoeffs[ci];
        int sign = qc < 0 ? 1 : 0;
        long dist0 = Distortion(tqc, 0, b.Shift);
        long dist = Distortion(tqc, b.DqCoeffs[ci], b.Shift) - dist0;
        int rateHere = CoeffCostGeneral(false, ci, absQc, sign, context, ref b);
        long rd = RdCost(b.RdMult, accuRate + rateHere, accuDist + dist);

        int qcLow;
        int dqcLow;
        int absQcLow;
        long distLow;
        int rateLow;
        long rdLow;
        if (absQc == 1)
        {
            absQcLow = qcLow = dqcLow = 0;
            distLow = 0;
            rateLow = b.Costs.Base[context * TxbCosts.BaseWidth];
            rdLow = RdCost(b.RdMult, accuRate + rateLow, accuDist);
        }
        else
        {
            (qcLow, dqcLow) = Lower(absQc, sign, dqv, b.Shift);
            absQcLow = absQc - 1;
            distLow = Distortion(tqc, dqcLow, b.Shift) - dist0;
            rateLow = CoeffCostGeneral(false, ci, absQcLow, sign, context, ref b);
            rdLow = RdCost(b.RdMult, accuRate + rateLow, accuDist + distLow);
        }

        bool lowerLevelNewEob = false;
        int newEob = si + 1;
        int contextNewEob = CoefficientWriter.EobContext(si, b.Width, b.Bhl);
        int newEobCost = EobCost(newEob, ref b);
        int rateCoeffEob = newEobCost + CoeffCostEob(ci, absQc, sign, contextNewEob, ref b);
        long distNewEob = dist;
        long rdNewEob = RdCost(b.RdMult, rateCoeffEob, distNewEob);
        if (absQcLow > 0)
        {
            int rateCoeffEobLow = newEobCost + CoeffCostEob(ci, absQcLow, sign, contextNewEob, ref b);
            long rdNewEobLow = RdCost(b.RdMult, rateCoeffEobLow, distLow);
            if (rdNewEobLow < rdNewEob)
            {
                lowerLevelNewEob = true;
                rdNewEob = rdNewEobLow;
                rateCoeffEob = rateCoeffEobLow;
                distNewEob = distLow;
            }
        }

        int threshold = si <= 5 ? 2 : 1;
        bool allowLower = b.Sharpness == 0 || absQc > threshold;
        if (allowLower && rdLow < rd)
        {
            lowerLevel = true;
            rd = rdLow;
            rateHere = rateLow;
            dist = distLow;
        }

        if ((b.Sharpness == 0 || newEob >= 5) && rdNewEob < rd)
        {
            for (int ni = 0; ni < nzNum; ni++)
            {
                int lastCi = nzCi[ni];
                b.Levels[CoefficientWriter.PaddedIndex(lastCi, b.Bhl)] = 0;
                b.QCoeffs[lastCi] = 0;
                b.DqCoeffs[lastCi] = 0;
            }

            eob = newEob;
            nzNum = 0;
            accuRate = rateCoeffEob;
            accuDist = distNewEob;
            lowerLevel = lowerLevelNewEob;
        }
        else
        {
            accuRate += rateHere;
            accuDist += dist;
        }

        if (lowerLevel)
        {
            b.QCoeffs[ci] = qcLow;
            b.DqCoeffs[ci] = dqcLow;
            b.Levels[CoefficientWriter.PaddedIndex(ci, b.Bhl)] = CoefficientWriter.Counted(absQcLow);
        }

        if (b.QCoeffs[ci] != 0)
            nzCi[nzNum++] = ci;
    }

    // get_eob_cost.
    private static int EobCost(int eob, ref Block b)
    {
        int eobPt = CoefficientWriter.EobPosToken(eob, out int eobExtra);
        int eobMultiContext = b.Class == TxClass.TwoD ? 0 : 1;
        int cost = b.Costs.Eob[eobMultiContext * 11 + eobPt - 1];
        int offsetBits = CoefficientWriter.EobOffsetBits[eobPt];
        if (offsetBits > 0)
        {
            int bit = (eobExtra >> (offsetBits - 1)) & 1;
            cost += b.Costs.EobExtra[(eobPt - 3) * 2 + bit];
            if (offsetBits > 1)
                cost += (offsetBits - 1) * OneBitCost;
        }

        return cost;
    }

    // get_coeff_cost_eob: a coefficient coded as the last one, at least 1.
    private static int CoeffCostEob(int ci, int absQc, int sign, int context, ref Block b)
    {
        int cost = b.Costs.BaseEob[context * 3 + Math.Min(absQc, 3) - 1];
        cost += ci == 0 ? b.Costs.DcSign[b.DcSignContext * 2 + sign] : OneBitCost;
        if (absQc > NumBaseLevels)
            cost += BrCost(absQc, BrContextEob(ci, b.Bhl, b.Class), ref b);
        return cost;
    }

    // get_coeff_cost_general.
    private static int CoeffCostGeneral(bool isLast, int ci, int absQc, int sign, int context, ref Block b)
    {
        int cost = isLast
            ? b.Costs.BaseEob[context * 3 + Math.Min(absQc, 3) - 1]
            : b.Costs.Base[context * TxbCosts.BaseWidth + Math.Min(absQc, 3)];
        if (absQc == 0)
            return cost;
        cost += ci == 0 ? b.Costs.DcSign[b.DcSignContext * 2 + sign] : OneBitCost;
        if (absQc > NumBaseLevels)
        {
            int brContext = isLast ? BrContextEob(ci, b.Bhl, b.Class) : CoefficientWriter.BrContext(b.Levels, ci, b.Bhl, b.Class);
            cost += BrCost(absQc, brContext, ref b);
        }

        return cost;
    }

    // get_two_coeff_cost_simple: the cost of the level and, through costLow, of one level lower.
    private static int TwoCoeffCostSimple(int ci, int absQc, int context, ref Block b, out int costLow)
    {
        int row = context * TxbCosts.BaseWidth;
        int cost = b.Costs.Base[row + Math.Min(absQc, 3)];
        int diff = absQc <= 3 ? b.Costs.Base[row + absQc + 4] : 0;
        if (absQc != 0)
        {
            cost += OneBitCost;
            if (absQc > NumBaseLevels)
            {
                int brContext = CoefficientWriter.BrContext(b.Levels, ci, b.Bhl, b.Class);
                cost += BrCostWithDiff(absQc, brContext, ref b, ref diff);
            }
        }

        costLow = cost - diff;
        return cost;
    }

    // get_br_cost.
    private static int BrCost(int level, int brContext, ref Block b)
    {
        int baseRange = Math.Min(level - 1 - NumBaseLevels, CoeffBaseRange);
        return b.Costs.Lps[brContext * TxbCosts.LpsWidth + baseRange] + GolombCost(level);
    }

    // get_br_cost_with_diff.
    private static int BrCostWithDiff(int level, int brContext, ref Block b, ref int diff)
    {
        int row = brContext * TxbCosts.LpsWidth;
        int baseRange = Math.Min(level - 1 - NumBaseLevels, CoeffBaseRange);
        int golombBits = 0;
        if (level <= CoeffBaseRange + 1 + NumBaseLevels)
            diff += b.Costs.Lps[row + baseRange + CoeffBaseRange + 1];
        if (level >= CoeffBaseRange + 1 + NumBaseLevels)
        {
            int r = level - CoeffBaseRange - NumBaseLevels;
            if (r < 32)
            {
                golombBits = GolombBitsCost[r];
                diff += GolombCostDiff[r];
            }
            else
            {
                golombBits = GolombCost(level);
                diff += (r & (r - 1)) == 0 ? 1024 : 0;
            }
        }

        return b.Costs.Lps[row + baseRange] + golombBits;
    }

    // get_golomb_cost.
    private static int GolombCost(int absQc)
    {
        if (absQc < 1 + NumBaseLevels + CoeffBaseRange)
            return 0;
        int r = absQc - CoeffBaseRange - NumBaseLevels;
        int length = System.Numerics.BitOperations.Log2((uint)r) + 1;
        return (2 * length - 1) * OneBitCost;
    }

    // get_br_ctx_eob: the base-range context of the last coefficient, whose neighbours are all zero.
    private static int BrContextEob(int ci, int bhl, TxClass txClass)
    {
        if (ci == 0)
            return 0;
        int col = ci >> bhl;
        int row = ci - (col << bhl);
        bool near = txClass switch
        {
            TxClass.TwoD => row < 2 && col < 2,
            TxClass.Horizontal => col == 0,
            _ => row == 0,
        };
        return near ? 7 : 14;
    }

    // get_qc_dqc_low.
    private static (int Qc, int Dqc) Lower(int absQc, int sign, int dqv, int shift)
    {
        int absQcLow = absQc - 1;
        int absDqcLow = (absQcLow * dqv) >> shift;
        return sign != 0 ? (-absQcLow, -absDqcLow) : (absQcLow, absDqcLow);
    }

    // get_dqv without a quantisation matrix.
    private static int Dequant(int ci, ref Block b) => ci != 0 ? b.AcDequant : b.DcDequant;

    // get_coeff_dist without a quantisation matrix.
    private static long Distortion(int tcoeff, int dqcoeff, int shift)
    {
        long diff = (tcoeff - dqcoeff) * (1 << shift);
        return diff * diff;
    }

    // RDCOST.
    private static long RdCost(long rdmult, long rate, long distortion) =>
        RoundPowerOfTwo(rate * rdmult, ProbCostShift) + distortion * (1 << RdDivBits);

    private static long RoundPowerOfTwo(long value, int n) => (value + ((1L << n) >> 1)) >> n;

    // What every step of av1_optimize_txb reads beside its own arguments.
    private ref struct Block
    {
        public ReadOnlySpan<int> TCoeffs;
        public Span<int> QCoeffs;
        public Span<int> DqCoeffs;
        public Span<ushort> Levels;
        public ReadOnlySpan<short> Scan;
        public ReadOnlySpan<byte> Offsets;
        public TxClass Class;
        public int Bhl;
        public int Width;
        public long RdMult;
        public int Shift;
        public int DcDequant;
        public int AcDequant;
        public TxbCosts Costs;
        public int DcSignContext;
        public int Sharpness;
    }
}
