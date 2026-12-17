// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/rd.c, av1/encoder/cost.c, av1/encoder/cost.h, aom_dsp/prob.h, av1/common/entropymode.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Rd;

// The ModeCosts fields a key frame reads, each flattened row by row in libaom's index order.
internal sealed class ModeCosts
{
    internal const int PartitionTypes = 10;
    internal const int IntraModes = 13;
    internal const int UvModes = 14;
    internal const int CflAlphabet = 16;
    internal const int TxTypes = 16;
    internal const int AngleDeltas = 7;

    // partition_cost[PARTITION_CONTEXTS][EXT_PARTITION_TYPES].
    internal int[] Partition { get; } = new int[20 * PartitionTypes];

    // skip_txfm_cost[SKIP_CONTEXTS][2].
    internal int[] SkipTxfm { get; } = new int[3 * 2];

    // y_mode_costs[KF_MODE_CONTEXTS][KF_MODE_CONTEXTS][INTRA_MODES].
    internal int[] YMode { get; } = new int[5 * 5 * IntraModes];

    // intra_uv_mode_cost[CFL_ALLOWED_TYPES][INTRA_MODES][UV_INTRA_MODES].
    internal int[] UvMode { get; } = new int[2 * IntraModes * UvModes];

    // filter_intra_mode_cost[FILTER_INTRA_MODES].
    internal int[] FilterIntraMode { get; } = new int[5];

    // filter_intra_cost[BLOCK_SIZES_ALL][2], zero for the sizes filter intra does not allow.
    internal int[] FilterIntra { get; } = new int[22 * 2];

    // cfl_cost[CFL_JOINT_SIGNS][CFL_PRED_PLANES][CFL_ALPHABET_SIZE].
    internal int[] Cfl { get; } = new int[8 * 2 * CflAlphabet];

    // tx_size_cost[MAX_TX_CATS][TX_SIZE_CONTEXTS][MAX_TX_DEPTH + 1].
    internal int[] TxSize { get; } = new int[4 * 3 * 3];

    // intra_tx_type_costs[EXT_TX_SETS_INTRA][EXT_TX_SIZES][INTRA_MODES][TX_TYPES], indexed by transform type.
    internal int[] IntraTxType { get; } = new int[3 * 4 * IntraModes * TxTypes];

    // angle_delta_cost[DIRECTIONAL_MODES][2 * MAX_ANGLE_DELTA + 1].
    internal int[] AngleDelta { get; } = new int[8 * AngleDeltas];

    internal int YModeCost(int aboveContext, int leftContext, PredictionMode mode) =>
        YMode[(aboveContext * 5 + leftContext) * IntraModes + (int)mode];

    internal int UvModeCost(bool cflAllowed, PredictionMode yMode, UvPredictionMode uvMode) =>
        UvMode[((cflAllowed ? 1 : 0) * IntraModes + (int)yMode) * UvModes + (int)uvMode];

    internal int SkipTxfmCost(int context, bool skip) => SkipTxfm[context * 2 + (skip ? 1 : 0)];

    internal int FilterIntraCost(BlockSize size, bool used) => FilterIntra[(int)size * 2 + (used ? 1 : 0)];

    internal int CflCost(int jointSign, int plane, int alphaIndex) => Cfl[(jointSign * 2 + plane) * CflAlphabet + alphaIndex];

    internal int TxSizeCost(int category, int context, int depth) => TxSize[(category * 3 + context) * 3 + depth];

    internal int IntraTxTypeCost(int set, int squareSize, PredictionMode direction, TxType txType) =>
        IntraTxType[((set * 4 + squareSize) * IntraModes + (int)direction) * TxTypes + (int)txType];

    internal int AngleDeltaCost(PredictionMode mode, int angleDelta) =>
        AngleDelta[((int)mode - (int)PredictionMode.V) * AngleDeltas + angleDelta + IntraPredictor.MaxAngleDelta];
}

// CoeffCosts: one LV_MAP_COEFF_COST per transform entropy context and plane type, and one LV_MAP_EOB_COST per eob
// group and plane type, each in TxbCosts' layout.
internal sealed class CoefficientCosts
{
    private readonly int[][] _txbSkip = new int[10][];
    private readonly int[][] _baseEob = new int[10][];
    private readonly int[][] _base = new int[10][];
    private readonly int[][] _eobExtra = new int[10][];
    private readonly int[][] _dcSign = new int[10][];
    private readonly int[][] _lps = new int[10][];
    private readonly int[][] _eob = new int[14][];
    private readonly TxbCosts?[] _bySize = new TxbCosts?[TxSizes.Count * 2];

    internal CoefficientCosts(FrameContext fc)
    {
        for (int eobMultiSize = 0; eobMultiSize < 7; eobMultiSize++)
        {
            for (int plane = 0; plane < 2; plane++)
            {
                int[] eob = _eob[eobMultiSize * 2 + plane] = new int[2 * 11];
                for (int ctx = 0; ctx < 2; ctx++)
                {
                    Span<ushort> cdf = eobMultiSize switch
                    {
                        0 => fc.EobFlagCdf16(plane, ctx),
                        1 => fc.EobFlagCdf32(plane, ctx),
                        2 => fc.EobFlagCdf64(plane, ctx),
                        3 => fc.EobFlagCdf128(plane, ctx),
                        4 => fc.EobFlagCdf256(plane, ctx),
                        5 => fc.EobFlagCdf512(plane, ctx),
                        _ => fc.EobFlagCdf1024(plane, ctx),
                    };
                    CostTables.FromCdf(eob.AsSpan(ctx * 11, 11), cdf);
                }
            }
        }

        for (int txSize = 0; txSize < 5; txSize++)
        {
            for (int plane = 0; plane < 2; plane++)
                Fill(fc, txSize, plane, txSize * 2 + plane);
        }
    }

    // The costs av1_optimize_txb and av1_cost_coeffs_txb read for one transform size and plane type.
    internal TxbCosts For(TxSize txSize, int planeType)
    {
        int key = (int)txSize * 2 + planeType;
        if (_bySize[key] is TxbCosts cached)
            return cached;
        int index = CoefficientWriter.EntropyContext(txSize) * 2 + planeType;
        int eobMultiSize = System.Numerics.BitOperations.Log2((uint)TxSizes.CodedArea(txSize)) - 4;
        var costs = new TxbCosts(
            _txbSkip[index],
            _baseEob[index],
            _base[index],
            _eobExtra[index],
            _dcSign[index],
            _lps[index],
            _eob[eobMultiSize * 2 + planeType]
        );
        _bySize[key] = costs;
        return costs;
    }

    // The eob costs of one eob group (txsize_log2_minus4) and plane type: eob_cost[2][11].
    internal int[] EobCosts(int eobMultiSize, int planeType) => _eob[eobMultiSize * 2 + planeType];

    // The coefficient costs of one transform entropy context and plane type.
    internal TxbCosts ForContext(int txsContext, int planeType, int eobMultiSize)
    {
        int index = txsContext * 2 + planeType;
        return new TxbCosts(
            _txbSkip[index],
            _baseEob[index],
            _base[index],
            _eobExtra[index],
            _dcSign[index],
            _lps[index],
            _eob[eobMultiSize * 2 + planeType]
        );
    }

    private void Fill(FrameContext fc, int txSize, int plane, int index)
    {
        const int sigCoefContexts = 42;
        const int levelContexts = 21;
        const int coeffBaseRange = 12;
        const int brCdfSize = 4;
        int[] txbSkip = _txbSkip[index] = new int[13 * 2];
        int[] baseEob = _baseEob[index] = new int[4 * 3];
        int[] @base = _base[index] = new int[sigCoefContexts * TxbCosts.BaseWidth];
        int[] eobExtra = _eobExtra[index] = new int[9 * 2];
        int[] dcSign = _dcSign[index] = new int[3 * 2];
        int[] lps = _lps[index] = new int[levelContexts * TxbCosts.LpsWidth];

        for (int ctx = 0; ctx < 13; ctx++)
            CostTables.FromCdf(txbSkip.AsSpan(ctx * 2, 2), fc.TxbSkipCdf(txSize, ctx));
        for (int ctx = 0; ctx < 4; ctx++)
            CostTables.FromCdf(baseEob.AsSpan(ctx * 3, 3), fc.CoeffBaseEobCdf(txSize, plane, ctx));
        for (int ctx = 0; ctx < sigCoefContexts; ctx++)
        {
            Span<int> row = @base.AsSpan(ctx * TxbCosts.BaseWidth, TxbCosts.BaseWidth);
            CostTables.FromCdf(row[..4], fc.CoeffBaseCdf(txSize, plane, ctx));
            row[4] = 0;
            row[5] = row[1] + CostTables.CostLiteral(1) - row[0];
            row[6] = row[2] - row[1];
            row[7] = row[3] - row[2];
        }

        for (int ctx = 0; ctx < 9; ctx++)
            CostTables.FromCdf(eobExtra.AsSpan(ctx * 2, 2), fc.EobExtraCdf(txSize, plane, ctx));
        for (int ctx = 0; ctx < 3; ctx++)
            CostTables.FromCdf(dcSign.AsSpan(ctx * 2, 2), fc.DcSignCdf(plane, ctx));

        Span<int> brRate = stackalloc int[brCdfSize];
        for (int ctx = 0; ctx < levelContexts; ctx++)
        {
            Span<int> row = lps.AsSpan(ctx * TxbCosts.LpsWidth, TxbCosts.LpsWidth);
            CostTables.FromCdf(brRate, fc.CoeffBrCdf(Math.Min(txSize, 3), plane, ctx));
            int prevCost = 0;
            int i;
            for (i = 0; i < coeffBaseRange; i += brCdfSize - 1)
            {
                int j;
                for (j = 0; j < brCdfSize - 1; j++)
                    row[i + j] = prevCost + brRate[j];
                prevCost += brRate[j];
            }

            row[i] = prevCost;
            row[coeffBaseRange + 1] = row[0];
            for (int k = 1; k <= coeffBaseRange; k++)
                row[k + coeffBaseRange + 1] = row[k] - row[k - 1];
        }
    }
}

// av1_fill_mode_rates (the fields a key frame reads) and av1_fill_coeff_costs, from av1_cost_tokens_from_cdf.
internal static class CostTables
{
    private const int ProbCostShift = 9;
    private const int CdfProbBits = 15;
    private const int CdfProbTop = 1 << CdfProbBits;
    private const int EcMinProb = 4;

    // av1_prob_cost: round(-log2(i / 256.) * (1 << AV1_PROB_COST_SHIFT)) for i = 128..255.
    // csharpier-ignore-start
    private static ReadOnlySpan<ushort> ProbCost =>
    [
        512, 506, 501, 495, 489, 484, 478, 473, 467, 462, 456, 451, 446, 441, 435,
        430, 425, 420, 415, 410, 405, 400, 395, 390, 385, 380, 375, 371, 366, 361,
        356, 352, 347, 343, 338, 333, 329, 324, 320, 316, 311, 307, 302, 298, 294,
        289, 285, 281, 277, 273, 268, 264, 260, 256, 252, 248, 244, 240, 236, 232,
        228, 224, 220, 216, 212, 209, 205, 201, 197, 194, 190, 186, 182, 179, 175,
        171, 168, 164, 161, 157, 153, 150, 146, 143, 139, 136, 132, 129, 125, 122,
        119, 115, 112, 109, 105, 102, 99,  95,  92,  89,  86,  82,  79,  76,  73,
        70,  66,  63,  60,  57,  54,  51,  48,  45,  42,  38,  35,  32,  29,  26,
        23,  20,  18,  15,  12,  9,   6,   3,
    ];
    // csharpier-ignore-end

    // av1_ext_tx_inv of EXT_TX_SET_DTT4_IDTX_1DDCT (intra set 1) and EXT_TX_SET_DTT4_IDTX (intra set 2).
    private static ReadOnlySpan<int> ExtTxInvSet1 => [9, 0, 10, 11, 3, 1, 2];

    private static ReadOnlySpan<int> ExtTxInvSet2 => [9, 0, 3, 1, 2];

    // av1_cost_literal.
    internal static int CostLiteral(int bits) => bits << ProbCostShift;

    // av1_cost_symbol.
    internal static int CostSymbol(int p15)
    {
        p15 = Math.Clamp(p15, 1, CdfProbTop - 1);
        int shift = CdfProbBits - 1 - System.Numerics.BitOperations.Log2((uint)p15);
        uint num = (uint)p15 << shift;
        int p = (int)(((ulong)num * 256 + (CdfProbTop >> 1)) / CdfProbTop);
        int prob = (byte)(p | ((255 - p) >> 23) | (p == 0 ? 1 : 0));
        return ProbCost[prob - 128] + CostLiteral(shift);
    }

    // av1_cost_tokens_from_cdf over libaom's stored CDF (32768 minus the cumulative probability, ending at 0).
    internal static void FromCdf(Span<int> costs, ReadOnlySpan<ushort> cdf, ReadOnlySpan<int> inverseMap = default)
    {
        int previous = 0;
        for (int i = 0; ; i++)
        {
            int cumulative = CdfProbTop - cdf[i];
            int p15 = Math.Max(cumulative - previous, EcMinProb);
            previous = cumulative;
            costs[inverseMap.IsEmpty ? i : inverseMap[i]] = CostSymbol(p15);
            if (cdf[i] == 0)
                break;
        }
    }

    // av1_fill_mode_rates for a key frame with filter intra enabled and no skip mode: the intra tables only.
    internal static ModeCosts FillModeRates(FrameContext fc)
    {
        ArgumentNullException.ThrowIfNull(fc);
        var costs = new ModeCosts();
        for (int i = 0; i < 20; i++)
            FromCdf(costs.Partition.AsSpan(i * ModeCosts.PartitionTypes, ModeCosts.PartitionTypes), fc.PartitionCdf(i));
        for (int i = 0; i < 3; i++)
            FromCdf(costs.SkipTxfm.AsSpan(i * 2, 2), fc.SkipTxfmCdfs(i));
        for (int i = 0; i < 5; i++)
        {
            for (int j = 0; j < 5; j++)
                FromCdf(costs.YMode.AsSpan((i * 5 + j) * ModeCosts.IntraModes, ModeCosts.IntraModes), fc.KfYCdf(i, j));
        }

        for (int i = 0; i < 2; i++)
        {
            for (int j = 0; j < ModeCosts.IntraModes; j++)
            {
                FromCdf(
                    costs.UvMode.AsSpan((i * ModeCosts.IntraModes + j) * ModeCosts.UvModes, ModeCosts.UvModes),
                    fc.UvModeCdf(i, j)
                );
            }
        }

        FromCdf(costs.FilterIntraMode, fc.FilterIntraModeCdf());
        for (int i = 0; i < 22; i++)
        {
            var size = (BlockSize)i;
            if (BlockSizes.Width(size) <= 32 && BlockSizes.Height(size) <= 32)
                FromCdf(costs.FilterIntra.AsSpan(i * 2, 2), fc.FilterIntraCdfs(i));
        }

        Span<int> signCost = stackalloc int[8];
        FromCdf(signCost, fc.CflSignCdf());
        for (int jointSign = 0; jointSign < 8; jointSign++)
        {
            Span<int> costU = costs.Cfl.AsSpan(jointSign * 2 * ModeCosts.CflAlphabet, ModeCosts.CflAlphabet);
            Span<int> costV = costs.Cfl.AsSpan((jointSign * 2 + 1) * ModeCosts.CflAlphabet, ModeCosts.CflAlphabet);
            if (ChromaFromLuma.SignU(jointSign) == 0)
                costU.Clear();
            else
                FromCdf(costU, fc.CflAlphaCdf(ChromaFromLuma.ContextU(jointSign)));
            if (ChromaFromLuma.SignV(jointSign) == 0)
                costV.Clear();
            else
                FromCdf(costV, fc.CflAlphaCdf(ChromaFromLuma.ContextV(jointSign)));
            for (int u = 0; u < ModeCosts.CflAlphabet; u++)
                costU[u] += signCost[jointSign];
        }

        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 3; j++)
                FromCdf(costs.TxSize.AsSpan((i * 3 + j) * 3, 3), fc.TxSizeCdf(i, j));
        }

        // use_intra_ext_tx_for_txsize: set 1 at TX_4X4 and TX_8X8, set 2 at TX_16X16.
        for (int size = 0; size < 4; size++)
        {
            for (int set = 1; set < 3; set++)
            {
                if (!(set == 1 ? size <= 1 : size == 2))
                    continue;
                for (int mode = 0; mode < ModeCosts.IntraModes; mode++)
                {
                    FromCdf(
                        costs.IntraTxType.AsSpan(
                            ((set * 4 + size) * ModeCosts.IntraModes + mode) * ModeCosts.TxTypes,
                            ModeCosts.TxTypes
                        ),
                        fc.IntraExtTxCdf(set, size, mode),
                        set == 1 ? ExtTxInvSet1 : ExtTxInvSet2
                    );
                }
            }
        }

        for (int i = 0; i < 8; i++)
            FromCdf(costs.AngleDelta.AsSpan(i * ModeCosts.AngleDeltas, ModeCosts.AngleDeltas), fc.AngleDeltaCdf(i));
        return costs;
    }

    // av1_fill_coeff_costs for three planes.
    internal static CoefficientCosts FillCoeffCosts(FrameContext fc)
    {
        ArgumentNullException.ThrowIfNull(fc);
        return new CoefficientCosts(fc);
    }
}
