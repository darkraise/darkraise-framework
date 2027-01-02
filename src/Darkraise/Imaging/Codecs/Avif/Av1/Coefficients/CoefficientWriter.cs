// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/encodetxb.c, av1/common/txb_common.h, av1/common/txb_common.c, av1/common/scan.c, av1/encoder/bitstream.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;

// What av1_write_coeffs_txb reads beside the coefficients (the block's mode, the frame's base_qindex and the
// TXB_CTX), and Context, which Write sets to av1_get_txb_entropy_context's byte for the above and left arrays.
internal struct EntropyContexts
{
    internal int Plane;

    internal int SkipContext;

    internal int DcSignContext;

    internal int IntraDirection;

    internal int BaseQIndex;

    internal bool IsInter;

    internal byte Context;
}

internal static class CoefficientWriter
{
    private const int NumBaseLevels = 2;

    // Counted's place of a level capped at 3, and the bits below it.
    internal const int CappedShift = 12;
    internal const int LevelMask = (1 << CappedShift) - 1;

    private const int BrCdfSize = 4;
    private const int CoeffBaseRange = 4 * (BrCdfSize - 1);
    private const int CoeffContextBits = 3;
    private const int CoeffContextMask = (1 << CoeffContextBits) - 1;
    private const int PadHorizontal = 4;
    private const int PadHorizontalLog2 = 2;
    private const int PadBottom = 4;
    private const int PadEnd = 16;
    private const int SigCoefContexts2D = 26;
    internal const int LevelsSize = (32 + PadHorizontal) * (32 + PadBottom) + PadEnd;

    // What a block's levels need of it.
    internal static int LevelsLength(int width, int bhl) => ((1 << bhl) + PadHorizontal) * (width + PadBottom) + PadEnd;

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

    internal static readonly short[] EobGroupStart = [0, 1, 2, 3, 5, 9, 17, 33, 65, 129, 257, 513];

    internal static readonly byte[] EobOffsetBits = [0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9];

    private static readonly sbyte[] DcSignContexts = BuildDcSignContexts();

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
        int wideUnits = TxSizes.Width(txSize) >> 2;
        int highUnits = TxSizes.Height(txSize) >> 2;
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
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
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
        ReadOnlySpan<short> scan = TxSizes.Scan(txSize, txType);
        TxClass txClass = TxSizes.Class(txType);
        int txsContext = EntropyContext(txSize);
        int planeType = contexts.Plane > 0 ? 1 : 0;
        w.WriteSymbol(eob == 0 ? 1 : 0, fc.TxbSkipCdf(txsContext, contexts.SkipContext), 2);
        contexts.Context = 0;
        if (eob == 0)
            return;

        if (contexts.Plane == 0 && contexts.IsInter)
            WriteInterTxType(w, fc, txSize, txType);
        else if (contexts.Plane == 0)
            ModeInfoWriter.WriteIntraTxType(w, fc, txSize, txType, contexts.IntraDirection, contexts.BaseQIndex);

        int eobPt = EobPosToken(eob, out int eobExtra);
        int eobMultiContext = txClass == TxClass.TwoD ? 0 : 1;
        switch (Log2(TxSizes.CodedArea(txSize)) - 4)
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

        int width = TxSizes.CodedWidth(txSize);
        int height = TxSizes.CodedHeight(txSize);
        int bhl = Log2(height);
        ReadOnlySpan<byte> offsets = TxSizes.NzMapContextOffset(txSize);
        Span<ushort> levels = stackalloc ushort[LevelsSize];
        levels = levels[..LevelsLength(width, bhl)];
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
                int context = NzMapContext(levels, pos, bhl, offsets, txClass);
                w.WriteSymbol(Math.Min(level, 3), fc.CoeffBaseCdf(txsContext, planeType, context), 4);
            }

            if (level > NumBaseLevels)
            {
                int baseRange = level - 1 - NumBaseLevels;
                Span<ushort> cdf = fc.CoeffBrCdf(Math.Min(txsContext, 3), planeType, BrContext(levels, pos, bhl, txClass));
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

    // av1_write_tx_type of an inter luma transform of a lossy block with reduced_tx_set_used 0.
    private static void WriteInterTxType(RangeEncoder w, FrameContext fc, TxSize txSize, TxType txType)
    {
        ReadOnlySpan<byte> types = CoefficientReader.InterTypes(txSize, out int set);
        if (types.Length > 1)
            w.WriteSymbol(types.IndexOf((byte)txType), fc.InterExtTxCdf(set, SquareIndex(txSize)), types.Length);
    }

    // txsize_sqr_map as an index of EXT_TX_SIZES.
    internal static int SquareIndex(TxSize txSize) => Log2(Math.Min(TxSizes.Width(txSize), TxSizes.Height(txSize))) - 2;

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
        int square = Log2(Math.Min(TxSizes.Width(txSize), TxSizes.Height(txSize))) - 2;
        int squareUp = Log2(Math.Max(TxSizes.Width(txSize), TxSizes.Height(txSize))) - 2;
        return (square + squareUp + 1) >> 1;
    }

    internal static int EobPosToken(int eob, out int extra)
    {
        int t = eob < 33 ? EobToPosSmall[eob] : EobToPosLarge[Math.Min((eob - 1) >> 5, 16)];
        extra = eob - EobGroupStart[t];
        return t;
    }

    // A coefficient's level as the contexts count it: capped at 127, and above 12 bits capped at 3, so that one sum of a
    // few neighbours holds both contexts' magnitudes.
    internal static ushort Counted(int level) => (ushort)(Math.Min(level, sbyte.MaxValue) | (Math.Min(level, 3) << CappedShift));

    // av1_txb_init_levels: each coefficient's level, each column padded by TX_PAD_HOR zeros, then zero rows below.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void InitLevels(ReadOnlySpan<int> coeffs, int width, int height, Span<ushort> levels)
    {
        levels.Clear();
        int stride = height + PadHorizontal;
        bool vectors = Av1Simd.Width != SimdWidth.Scalar;
        for (int i = 0; i < width; i++)
        {
            ReadOnlySpan<int> column = coeffs.Slice(i * height, height);
            Span<ushort> target = levels.Slice(i * stride, height);
            int j = vectors ? InitLevelsV128(column, target) : 0;
            for (; j < height; j++)
                target[j] = Counted(Math.Abs(column[j]));
        }
    }

    private static int InitLevelsV128(ReadOnlySpan<int> column, Span<ushort> target)
    {
        int j = 0;
        for (; j + 8 <= target.Length; j += 8)
        {
            Vector128<short> level = Vector128.NarrowWithSaturation(
                Vector128.Abs(Vector128.Create(column.Slice(j, 4))),
                Vector128.Abs(Vector128.Create(column.Slice(j + 4, 4)))
            );
            Vector128<short> capped = Vector128.Min(level, Vector128.Create((short)3)) << CappedShift;
            (Vector128.Min(level, Vector128.Create((short)sbyte.MaxValue)) | capped).AsUInt16().CopyTo(target.Slice(j, 8));
        }

        return j;
    }

    internal static int PaddedIndex(int index, int bhl) => index + ((index >> bhl) << PadHorizontalLog2);

    // get_lower_levels_ctx_eob.
    internal static int EobContext(int scanIndex, int width, int bhl)
    {
        if (scanIndex == 0)
            return 0;
        if (scanIndex <= (width << bhl) / 8)
            return 1;
        if (scanIndex <= (width << bhl) / 4)
            return 2;
        return 3;
    }

    // get_nz_mag and get_nz_map_ctx_from_stats; offsets is TxSizes.NzMapContextOffset of the size.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int NzMapContext(ReadOnlySpan<ushort> levels, int index, int bhl, ReadOnlySpan<byte> offsets, TxClass txClass)
    {
        if (txClass == TxClass.TwoD && index == 0)
            return 0;
        ReadOnlySpan<ushort> l = levels[PaddedIndex(index, bhl)..];
        int mag = l[(1 << bhl) + PadHorizontal];
        mag += l[1];
        switch (txClass)
        {
            case TxClass.TwoD:
                mag += l[(1 << bhl) + PadHorizontal + 1];
                mag += l[(2 << bhl) + (2 << PadHorizontalLog2)];
                mag += l[2];
                break;
            case TxClass.Vertical:
                mag += l[2];
                mag += l[3];
                mag += l[4];
                break;
            default:
                mag += l[(2 << bhl) + (2 << PadHorizontalLog2)];
                mag += l[(3 << bhl) + (3 << PadHorizontalLog2)];
                mag += l[(4 << bhl) + (4 << PadHorizontalLog2)];
                break;
        }

        int context = Math.Min(((mag >> CappedShift) + 1) >> 1, 4);
        int column = index >> bhl;
        return context
            + txClass switch
            {
                TxClass.TwoD => offsets[index],
                TxClass.Horizontal => NzMapContextOffset1D(column),
                _ => NzMapContextOffset1D(index - (column << bhl)),
            };
    }

    // nz_map_ctx_offset_1d: NZ_MAP_CTX_0, _5 and _10 above SIG_COEF_CONTEXTS_2D.
    internal static int NzMapContextOffset1D(int position) =>
        SigCoefContexts2D
        + position switch
        {
            0 => 0,
            1 => 5,
            _ => 10,
        };

    // get_br_ctx.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int BrContext(ReadOnlySpan<ushort> levels, int index, int bhl, TxClass txClass)
    {
        int col = index >> bhl;
        int row = index - (col << bhl);
        int stride = (1 << bhl) + PadHorizontal;
        int pos = col * stride + row;
        int mag = levels[pos + 1] + levels[pos + stride];
        mag += txClass switch
        {
            TxClass.TwoD => levels[pos + stride + 1],
            TxClass.Horizontal => levels[pos + (stride << 1)],
            _ => levels[pos + 2],
        };
        mag = Math.Min(((mag & LevelMask) + 1) >> 1, 6);
        if (index == 0)
            return mag;
        bool near = txClass switch
        {
            TxClass.TwoD => row < 2 && col < 2,
            TxClass.Horizontal => col == 0,
            _ => row == 0,
        };
        return near ? mag + 7 : mag + 14;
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
