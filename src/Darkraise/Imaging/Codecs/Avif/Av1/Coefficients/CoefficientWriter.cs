// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/encodetxb.c, av1/common/txb_common.h, av1/common/txb_common.c, av1/common/scan.c, av1/encoder/bitstream.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;

// TX_SIZE in libaom's order.
internal enum TxSize
{
    Tx4x4,
    Tx8x8,
    Tx16x16,
    Tx32x32,
    Tx64x64,
    Tx4x8,
    Tx8x4,
    Tx8x16,
    Tx16x8,
    Tx16x32,
    Tx32x16,
    Tx32x64,
    Tx64x32,
    Tx4x16,
    Tx16x4,
    Tx8x32,
    Tx32x8,
    Tx16x64,
    Tx64x16,
}

// TX_TYPE in libaom's order.
internal enum TxType
{
    DctDct,
    AdstDct,
    DctAdst,
    AdstAdst,
    FlipAdstDct,
    DctFlipAdst,
    FlipAdstFlipAdst,
    AdstFlipAdst,
    FlipAdstAdst,
    Idtx,
    VDct,
    HDct,
    VAdst,
    HAdst,
    VFlipAdst,
    HFlipAdst,
}

// What av1_write_coeffs_txb reads beside the coefficients (the block's mode, the frame's base_qindex and the
// TXB_CTX), and Context, which Write sets to av1_get_txb_entropy_context's byte for the above and left arrays.
internal struct EntropyContexts
{
    internal int Plane;

    internal int SkipContext;

    internal int DcSignContext;

    internal int IntraDirection;

    internal int BaseQIndex;

    internal byte Context;
}

internal static class CoefficientWriter
{
    private const int NumBaseLevels = 2;
    private const int BrCdfSize = 4;
    private const int CoeffBaseRange = 4 * (BrCdfSize - 1);
    private const int CoeffContextBits = 3;
    private const int CoeffContextMask = (1 << CoeffContextBits) - 1;
    private const int PadHorizontal = 4;
    private const int PadHorizontalLog2 = 2;
    private const int PadBottom = 4;
    private const int PadEnd = 16;
    private const int LevelsSize = (32 + PadHorizontal) * (32 + PadBottom) + PadEnd;

    private static readonly byte[] Wide = [4, 8, 16, 32, 64, 4, 8, 8, 16, 16, 32, 32, 64, 4, 16, 8, 32, 16, 64];
    private static readonly byte[] High = [4, 8, 16, 32, 64, 8, 4, 16, 8, 32, 16, 64, 32, 16, 4, 32, 8, 64, 16];

    private static readonly short[] DefaultScan4x4 = [0, 4, 1, 2, 5, 8, 12, 9, 6, 3, 7, 10, 13, 14, 11, 15];

    private static readonly short[] DefaultScan4x8 =
    [
        0,
        8,
        1,
        16,
        9,
        2,
        24,
        17,
        10,
        3,
        25,
        18,
        11,
        4,
        26,
        19,
        12,
        5,
        27,
        20,
        13,
        6,
        28,
        21,
        14,
        7,
        29,
        22,
        15,
        30,
        23,
        31,
    ];

    private static readonly short[] DefaultScan8x8 =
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

    private static readonly byte[] NzMapContextOffset4x4 = [0, 1, 6, 6, 1, 6, 6, 21, 6, 6, 21, 21, 6, 21, 21, 21];

    private static readonly byte[] NzMapContextOffset4x8 =
    [
        0,
        11,
        6,
        6,
        21,
        21,
        21,
        21,
        11,
        11,
        6,
        21,
        21,
        21,
        21,
        21,
        11,
        11,
        21,
        21,
        21,
        21,
        21,
        21,
        11,
        11,
        21,
        21,
        21,
        21,
        21,
        21,
    ];

    private static readonly byte[] NzMapContextOffset8x8 =
    [
        0,
        1,
        6,
        6,
        21,
        21,
        21,
        21,
        1,
        6,
        6,
        21,
        21,
        21,
        21,
        21,
        6,
        6,
        21,
        21,
        21,
        21,
        21,
        21,
        6,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
        21,
    ];

    private static readonly byte[] EobToPosSmall =
    [
        0,
        1,
        2,
        3,
        3,
        4,
        4,
        4,
        4,
        5,
        5,
        5,
        5,
        5,
        5,
        5,
        5,
        6,
        6,
        6,
        6,
        6,
        6,
        6,
        6,
        6,
        6,
        6,
        6,
        6,
        6,
        6,
        6,
    ];

    private static readonly byte[] EobToPosLarge = [6, 7, 8, 8, 9, 9, 9, 9, 10, 10, 10, 10, 10, 10, 10, 10, 11];

    private static readonly short[] EobGroupStart = [0, 1, 2, 3, 5, 9, 17, 33, 65, 129, 257, 513];

    private static readonly byte[] EobOffsetBits = [0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9];

    // av1_ext_tx_ind for the intra sets this encoder codes (EXT_TX_SET_DTT4_IDTX and EXT_TX_SET_DTT4_IDTX_1DDCT).
    private static readonly byte[] ExtTxIndexDtt4Idtx = [1, 3, 4, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] ExtTxIndexDtt4Idtx1DDct = [1, 5, 6, 4, 0, 0, 0, 0, 0, 0, 2, 3, 0, 0, 0, 0];

    private static readonly sbyte[] DcSignContexts = BuildDcSignContexts();

    internal static int Width(TxSize txSize) => Wide[(int)txSize];

    internal static int Height(TxSize txSize) => High[(int)txSize];

    // The scan (av1_scan_orders[tx_size][tx_type].scan) into coefficients laid out column by column, as libaom
    // stores them: index = column * height + row.
    internal static ReadOnlySpan<short> Scan(TxSize txSize, TxType txType) =>
        (txSize, txType) switch
        {
            (TxSize.Tx4x4, TxType.DctDct) => DefaultScan4x4,
            (TxSize.Tx8x8, TxType.DctDct) => DefaultScan8x8,
            (TxSize.Tx4x8, TxType.DctDct) => DefaultScan4x8,
            _ => throw new NotSupportedException($"The AV1 encoder does not code {txSize} {txType} yet."),
        };

    // get_txb_ctx: the TXB_CTX of a transform block from the above and left entropy bytes it covers.
    // blockLargerThanTx is the plane block holding more pixels than the transform (num_pels_log2_lookup, or for luma
    // the plane block differing from txsize_to_bsize).
    internal static (int Skip, int DcSign) Contexts(
        int plane,
        TxSize txSize,
        bool blockLargerThanTx,
        ReadOnlySpan<byte> above,
        ReadOnlySpan<byte> left
    )
    {
        int wideUnits = Width(txSize) >> 2;
        int highUnits = Height(txSize) >> 2;
        int dcSign = 0;
        for (int k = 0; k < wideUnits; k++)
            dcSign += SignOf(above[k] >> CoeffContextBits);
        for (int k = 0; k < highUnits; k++)
            dcSign += SignOf(left[k] >> CoeffContextBits);
        int dcSignContext = DcSignContexts[dcSign + 32];

        if (plane == 0)
        {
            if (!blockLargerThanTx)
                return (0, dcSignContext);
            int top = 0;
            int leftLevel = 0;
            for (int k = 0; k < wideUnits; k++)
                top |= above[k];
            for (int k = 0; k < highUnits; k++)
                leftLevel |= left[k];
            top = Math.Min(top & CoeffContextMask, 4);
            leftLevel = Math.Min(leftLevel & CoeffContextMask, 4);
            return (SkipContexts[top * 5 + leftLevel], dcSignContext);
        }

        int aboveNonZero = 0;
        int leftNonZero = 0;
        for (int k = 0; k < wideUnits; k++)
            aboveNonZero |= above[k];
        for (int k = 0; k < highUnits; k++)
            leftNonZero |= left[k];
        int baseContext = (aboveNonZero != 0 ? 1 : 0) + (leftNonZero != 0 ? 1 : 0);
        return (baseContext + (blockLargerThanTx ? 10 : 7), dcSignContext);
    }

    // av1_write_coeffs_txb, with the luma transform type av1_write_tx_type writes for an intra block.
    internal static void Write(
        RangeEncoder w,
        FrameContext fc,
        TxSize txSize,
        TxType txType,
        ReadOnlySpan<int> qcoeffs,
        int eob,
        ref EntropyContexts contexts
    )
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(fc);
        ReadOnlySpan<short> scan = Scan(txSize, txType);
        int txsContext = EntropyContext(txSize);
        int planeType = contexts.Plane > 0 ? 1 : 0;
        w.WriteSymbol(eob == 0 ? 1 : 0, fc.TxbSkipCdf(txsContext, contexts.SkipContext), 2);
        contexts.Context = 0;
        if (eob == 0)
            return;

        if (contexts.Plane == 0)
            WriteIntraTxType(w, fc, txSize, txType, contexts.IntraDirection, contexts.BaseQIndex);

        int eobPt = EobPosToken(eob, out int eobExtra);
        const int eobMultiContext = 0; // TX_CLASS_2D: the only class of the types coded here.
        switch (Log2(Width(txSize) * Height(txSize)) - 4)
        {
            case 0:
                w.WriteSymbol(eobPt - 1, fc.EobFlagCdf16(planeType, eobMultiContext), 5);
                break;
            case 1:
                w.WriteSymbol(eobPt - 1, fc.EobFlagCdf32(planeType, eobMultiContext), 6);
                break;
            case 2:
                w.WriteSymbol(eobPt - 1, fc.EobFlagCdf64(planeType, eobMultiContext), 7);
                break;
            case 3:
                w.WriteSymbol(eobPt - 1, fc.EobFlagCdf128(planeType, eobMultiContext), 8);
                break;
            case 4:
                w.WriteSymbol(eobPt - 1, fc.EobFlagCdf256(planeType, eobMultiContext), 9);
                break;
            case 5:
                w.WriteSymbol(eobPt - 1, fc.EobFlagCdf512(planeType, eobMultiContext), 10);
                break;
            default:
                w.WriteSymbol(eobPt - 1, fc.EobFlagCdf1024(planeType, eobMultiContext), 11);
                break;
        }

        int offsetBits = EobOffsetBits[eobPt];
        if (offsetBits > 0)
        {
            int shift = offsetBits - 1;
            w.WriteSymbol((eobExtra >> shift) & 1, fc.EobExtraCdf(txsContext, planeType, eobPt - 3), 2);
            for (int i = 1; i < offsetBits; i++)
                w.WriteLiteral((uint)((eobExtra >> (offsetBits - 1 - i)) & 1), 1);
        }

        int width = Width(txSize);
        int height = Height(txSize);
        int bhl = Log2(height);
        Span<byte> levels = stackalloc byte[LevelsSize];
        InitLevels(qcoeffs, width, height, levels);

        for (int c = eob - 1; c >= 0; c--)
        {
            int pos = scan[c];
            int level = Math.Abs(qcoeffs[pos]);
            if (c == eob - 1)
            {
                int context = EobContext(c, width, bhl);
                w.WriteSymbol(Math.Min(level, 3) - 1, fc.CoeffBaseEobCdf(txsContext, planeType, context), 3);
            }
            else
            {
                int context = NzMapContext(levels, pos, bhl, txSize);
                w.WriteSymbol(Math.Min(level, 3), fc.CoeffBaseCdf(txsContext, planeType, context), 4);
            }

            if (level > NumBaseLevels)
            {
                int baseRange = level - 1 - NumBaseLevels;
                Span<ushort> cdf = fc.CoeffBrCdf(Math.Min(txsContext, 3), planeType, BrContext(levels, pos, bhl));
                for (int idx = 0; idx < CoeffBaseRange; idx += BrCdfSize - 1)
                {
                    int k = Math.Min(baseRange - idx, BrCdfSize - 1);
                    w.WriteSymbol(k, cdf, BrCdfSize);
                    if (k < BrCdfSize - 1)
                        break;
                }
            }
        }

        for (int c = 0; c < eob; c++)
        {
            int value = qcoeffs[scan[c]];
            int level = Math.Abs(value);
            if (level == 0)
                continue;
            int sign = value < 0 ? 1 : 0;
            if (c == 0)
                w.WriteSymbol(sign, fc.DcSignCdf(planeType, contexts.DcSignContext), 2);
            else
                w.WriteLiteral((uint)sign, 1);
            if (level > CoeffBaseRange + NumBaseLevels)
                WriteGolomb(w, level - CoeffBaseRange - 1 - NumBaseLevels);
        }

        contexts.Context = EntropyContextByte(qcoeffs, scan, eob);
    }

    // av1_get_txb_entropy_context: the cumulative level, capped at COEFF_CONTEXT_MASK, and the DC sign above it.
    internal static byte EntropyContextByte(ReadOnlySpan<int> qcoeffs, ReadOnlySpan<short> scan, int eob)
    {
        if (eob == 0)
            return 0;
        int culLevel = 0;
        for (int c = 0; c < eob; c++)
        {
            culLevel += Math.Abs(qcoeffs[scan[c]]);
            if (culLevel > CoeffContextMask)
                break;
        }

        culLevel = Math.Min(CoeffContextMask, culLevel);
        if (qcoeffs[0] < 0)
            culLevel |= 1 << CoeffContextBits;
        else if (qcoeffs[0] > 0)
            culLevel += 2 << CoeffContextBits;
        return (byte)culLevel;
    }

    // get_txsize_entropy_ctx.
    internal static int EntropyContext(TxSize txSize)
    {
        int square = Log2(Math.Min(Width(txSize), Height(txSize))) - 2;
        int squareUp = Log2(Math.Max(Width(txSize), Height(txSize))) - 2;
        return (square + squareUp + 1) >> 1;
    }

    // av1_write_tx_type for an intra block of a frame without segmentation and with reduced_tx_set_used 0.
    private static void WriteIntraTxType(
        RangeEncoder w,
        FrameContext fc,
        TxSize txSize,
        TxType txType,
        int intraDirection,
        int baseQIndex
    )
    {
        int squareUp = Math.Max(Width(txSize), Height(txSize));
        if (squareUp >= 32 || baseQIndex == 0)
            return;
        int square = Math.Min(Width(txSize), Height(txSize));
        int squareIndex = Log2(square) - 2;
        if (square == 16)
            w.WriteSymbol(ExtTxIndexDtt4Idtx[(int)txType], fc.IntraExtTxCdf(2, squareIndex, intraDirection), 5);
        else
            w.WriteSymbol(ExtTxIndexDtt4Idtx1DDct[(int)txType], fc.IntraExtTxCdf(1, squareIndex, intraDirection), 7);
    }

    private static int EobPosToken(int eob, out int extra)
    {
        int t = eob < 33 ? EobToPosSmall[eob] : EobToPosLarge[Math.Min((eob - 1) >> 5, 16)];
        extra = eob - EobGroupStart[t];
        return t;
    }

    // av1_txb_init_levels: |coefficient| capped at 127, each column padded by TX_PAD_HOR zeros, then zero rows below.
    private static void InitLevels(ReadOnlySpan<int> coeffs, int width, int height, Span<byte> levels)
    {
        levels.Clear();
        int stride = height + PadHorizontal;
        for (int i = 0; i < width; i++)
        {
            for (int j = 0; j < height; j++)
                levels[i * stride + j] = (byte)Math.Min(Math.Abs(coeffs[i * height + j]), sbyte.MaxValue);
        }
    }

    private static int PaddedIndex(int index, int bhl) => index + ((index >> bhl) << PadHorizontalLog2);

    // get_lower_levels_ctx_eob.
    private static int EobContext(int scanIndex, int width, int bhl)
    {
        if (scanIndex == 0)
            return 0;
        if (scanIndex <= (width << bhl) / 8)
            return 1;
        if (scanIndex <= (width << bhl) / 4)
            return 2;
        return 3;
    }

    // get_nz_mag and get_nz_map_ctx_from_stats for TX_CLASS_2D.
    private static int NzMapContext(ReadOnlySpan<byte> levels, int index, int bhl, TxSize txSize)
    {
        if (index == 0)
            return 0;
        ReadOnlySpan<byte> l = levels[PaddedIndex(index, bhl)..];
        int mag = ClipMax3(l[(1 << bhl) + PadHorizontal]);
        mag += ClipMax3(l[1]);
        mag += ClipMax3(l[(1 << bhl) + PadHorizontal + 1]);
        mag += ClipMax3(l[(2 << bhl) + (2 << PadHorizontalLog2)]);
        mag += ClipMax3(l[2]);
        int context = Math.Min((mag + 1) >> 1, 4);
        return context
            + txSize switch
            {
                TxSize.Tx4x4 => NzMapContextOffset4x4[index],
                TxSize.Tx8x8 => NzMapContextOffset8x8[index],
                TxSize.Tx4x8 => NzMapContextOffset4x8[index],
                _ => throw new NotSupportedException($"The AV1 encoder does not code {txSize} yet."),
            };
    }

    // get_br_ctx for TX_CLASS_2D.
    private static int BrContext(ReadOnlySpan<byte> levels, int index, int bhl)
    {
        int col = index >> bhl;
        int row = index - (col << bhl);
        int stride = (1 << bhl) + PadHorizontal;
        int pos = col * stride + row;
        int mag = levels[pos + 1] + levels[pos + stride] + levels[pos + stride + 1];
        mag = Math.Min((mag + 1) >> 1, 6);
        if (index == 0)
            return mag;
        if (row < 2 && col < 2)
            return mag + 7;
        return mag + 14;
    }

    private static void WriteGolomb(RangeEncoder w, int level)
    {
        int x = level + 1;
        int length = 0;
        for (int i = x; i != 0; i >>= 1)
            length++;
        for (int i = 0; i < length - 1; i++)
            w.WriteLiteral(0, 1);
        for (int i = length - 1; i >= 0; i--)
            w.WriteLiteral((uint)((x >> i) & 1), 1);
    }

    private static int ClipMax3(byte level) => Math.Min((int)level, 3);

    private static int SignOf(int signBits) =>
        signBits switch
        {
            1 => -1,
            2 => 1,
            _ => 0,
        };

    private static ReadOnlySpan<byte> SkipContexts => [1, 2, 2, 2, 3, 2, 4, 4, 4, 5, 2, 4, 4, 4, 5, 2, 4, 4, 4, 5, 3, 5, 5, 5, 6];

    private static int Log2(int value) => System.Numerics.BitOperations.Log2((uint)value);

    private static sbyte[] BuildDcSignContexts()
    {
        var contexts = new sbyte[65];
        for (int i = 0; i < 65; i++)
            contexts[i] = (sbyte)(
                i < 32 ? 1
                : i == 32 ? 0
                : 2
            );
        return contexts;
    }
}
