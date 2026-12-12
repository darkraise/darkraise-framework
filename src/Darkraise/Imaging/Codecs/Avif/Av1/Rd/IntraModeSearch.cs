// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/nonrd_pickmode.c, av1/encoder/nonrd_opt.c, av1/encoder/nonrd_opt.h, av1/encoder/encodeframe.c, av1/encoder/rd.h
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

// The intra mode searches: av1_nonrd_pick_intra_mode (speed 9, luma only, chroma kept at UV_DC_PRED).
internal static class IntraModeSearch
{
    private const int ProbCostShift = 9;
    private const int RdDivBits = 7;
    private const int IntraModes = 13;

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
        if (TxSizes.Width(txSize) != TxSizes.Height(txSize))
            throw new NotSupportedException($"The non-RD intra search takes square transforms, not {txSize}.");
        var txBlockSize = (BlockSize)(3 * (int)txSize);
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

            if (!EstimateLuma(block, source, reconstruction, stride, inputs, mode, txSize, txBlockSize, ref state))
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
        int txUnits = TxSizes.Width(txSize) >> 2;
        for (int row = 0; row < maxHigh; row += txUnits)
        {
            for (int col = 0; col < maxWide; col += txUnits)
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

        var diff = new short[bw * bh];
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
                ReadOnlySpan<short> residual = diff.AsSpan((r * bw + c) << 2);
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
