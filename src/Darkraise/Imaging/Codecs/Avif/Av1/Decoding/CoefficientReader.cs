// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/decodetxb.c, av1/decoder/decodemv.c, av1/common/blockd.h, av1/common/entropymode.h, av1/common/txb_common.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// What read_coeffs_txb reads beside the symbols: the TXB_CTX, and for a luma transform the block's intra direction,
// its segment's qindex (xd->qindex, which delta q leaves alone), reduced_tx_set_used and whether the block is an inter
// (intra block copy) block, which av1_read_tx_type reads.
internal struct CoefficientContexts
{
    internal int Plane;

    internal int SkipContext;

    internal int DcSignContext;

    internal PredictionMode IntraDirection;

    internal int SegmentQIndex;

    internal bool ReducedTxSet;

    internal bool IsInter;
}

internal static class CoefficientReader
{
    private const int NumBaseLevels = 2;
    private const int BrCdfSize = 4;
    private const int CoeffBaseRange = 4 * (BrCdfSize - 1);

    // MAX_BASE_BR_RANGE: a level of at least this many continues in an Exp-Golomb code.
    private const int MaxBaseBrRange = CoeffBaseRange + NumBaseLevels + 1;
    private const int CoeffContextBits = 3;
    private const int CoeffContextMask = (1 << CoeffContextBits) - 1;
    private const int MaxGolombLength = 20;

    // A found level is at most MaxBaseBrRange.
    private const int PositionShift = 8;

    // av1_num_ext_tx_set.
    private static ReadOnlySpan<byte> SetSizes => [1, 2, 5, 7, 12, 16];

    // av1_ext_tx_inv[EXT_TX_SET_DTT4_IDTX] and [EXT_TX_SET_DTT4_IDTX_1DDCT]: the TX_TYPE of each coded symbol.
    private static ReadOnlySpan<byte> InverseDtt4Idtx => [9, 0, 3, 1, 2];

    private static ReadOnlySpan<byte> InverseDtt4Idtx1DDct => [9, 0, 10, 11, 3, 1, 2];

    // av1_ext_tx_inv[EXT_TX_SET_DCT_IDTX], [EXT_TX_SET_DTT9_IDTX_1DDCT] and [EXT_TX_SET_ALL16].
    private static ReadOnlySpan<byte> InverseDctIdtx => [9, 0];

    private static ReadOnlySpan<byte> InverseDtt9Idtx1DDct => [9, 10, 11, 0, 1, 2, 4, 5, 3, 6, 7, 8];

    private static ReadOnlySpan<byte> InverseAll16 => [9, 10, 11, 12, 13, 14, 15, 0, 1, 2, 4, 5, 3, 6, 7, 8];

    // av1_read_coeffs_txb's read_coeffs_txb: the transform block's quantized coefficients into coefficients (the coded
    // area, column by column as TxSizes.Scan addresses it), the luma transform type av1_read_tx_type reads, and the
    // av1_get_txb_entropy_context byte for the above and left contexts. chromaTxType is av1_get_tx_type's type for a
    // chroma block. Returns the eob.
    [SkipLocalsInit]
    internal static int Read(
        RangeDecoder reader,
        FrameContext fc,
        TxSize txSize,
        TxType chromaTxType,
        in CoefficientContexts contexts,
        Span<int> coefficients,
        out TxType txType,
        out byte entropyContext
    )
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(fc);
        int area = TxSizes.CodedArea(txSize);
        int txsContext = CoefficientWriter.EntropyContext(txSize);
        int planeType = contexts.Plane > 0 ? 1 : 0;
        txType = contexts.Plane == 0 ? TxType.DctDct : chromaTxType;
        entropyContext = 0;
        if (reader.ReadSymbol(fc.TxbSkipCdf(txsContext, contexts.SkipContext), 2) != 0)
            return 0;

        coefficients[..area].Clear();
        if (contexts.Plane == 0)
            txType = ReadTxType(reader, fc, txSize, contexts);
        TxClass txClass = TxSizes.Class(txType);
        ReadOnlySpan<short> scan = TxSizes.Scan(txSize, txType);

        int eobMultiContext = txClass == TxClass.TwoD ? 0 : 1;
        int eobPt =
            1
            + (System.Numerics.BitOperations.Log2((uint)area) - 4) switch
            {
                0 => reader.ReadSymbol(fc.EobFlagCdf16(planeType, eobMultiContext), 5),
                1 => reader.ReadSymbol(fc.EobFlagCdf32(planeType, eobMultiContext), 6),
                2 => reader.ReadSymbol(fc.EobFlagCdf64(planeType, eobMultiContext), 7),
                3 => reader.ReadSymbol(fc.EobFlagCdf128(planeType, eobMultiContext), 8),
                4 => reader.ReadSymbol(fc.EobFlagCdf256(planeType, eobMultiContext), 9),
                5 => reader.ReadSymbol(fc.EobFlagCdf512(planeType, eobMultiContext), 10),
                _ => reader.ReadSymbol(fc.EobFlagCdf1024(planeType, eobMultiContext), 11),
            };
        int eobExtra = 0;
        int offsetBits = CoefficientWriter.EobOffsetBits[eobPt];
        if (offsetBits > 0)
        {
            if (reader.ReadSymbol(fc.EobExtraCdf(txsContext, planeType, eobPt - 3), 2) != 0)
                eobExtra += 1 << (offsetBits - 1);
            for (int i = 1; i < offsetBits; i++)
            {
                if (reader.ReadBit() != 0)
                    eobExtra += 1 << (offsetBits - 1 - i);
            }
        }

        // rec_eob_pos.
        int eob = CoefficientWriter.EobGroupStart[eobPt];
        if (eob > 2)
            eob += eobExtra;

        int width = TxSizes.CodedWidth(txSize);
        int bhl = System.Numerics.BitOperations.Log2((uint)TxSizes.CodedHeight(txSize));
        Span<ushort> levels = stackalloc ushort[CoefficientWriter.LevelsSize];
        levels = levels[..CoefficientWriter.LevelsLength(width, bhl)];
        levels.Clear();
        // The levels that are not 0 and their positions, in the order they are read.
        Span<int> found = stackalloc int[1024];
        int brContextSize = Math.Min(txsContext, 3);

        int last = scan[eob - 1];
        int lastLevel =
            reader.ReadSymbol(fc.CoeffBaseEobCdf(txsContext, planeType, CoefficientWriter.EobContext(eob - 1, width, bhl)), 3)
            + 1;
        if (lastLevel > NumBaseLevels)
            lastLevel += ReadBaseRange(reader, fc.CoeffBrCdf(brContextSize, planeType, LastRangeContext(last, bhl, txClass)));
        levels[CoefficientWriter.PaddedIndex(last, bhl)] = Counted(lastLevel);
        found[0] = (last << PositionShift) | lastLevel;

        Span<ushort> baseCdfs = fc.CoeffBaseCdfs(txsContext, planeType);
        Span<ushort> rangeCdfs = fc.CoeffBrCdfs(brContextSize, planeType);
        ReadOnlySpan<short> rest = scan[..(eob - 1)];
        // Each call compiles for its class alone.
        int count = txClass switch
        {
            TxClass.TwoD => ReadLevels(reader, baseCdfs, rangeCdfs, rest, levels, bhl, txSize, TxClass.TwoD, found),
            TxClass.Horizontal => ReadLevels(reader, baseCdfs, rangeCdfs, rest, levels, bhl, txSize, TxClass.Horizontal, found),
            _ => ReadLevels(reader, baseCdfs, rangeCdfs, rest, levels, bhl, txSize, TxClass.Vertical, found),
        };

        int culLevel = 0;
        int dcValue = 0;
        for (int i = count - 1; i >= 0; i--)
        {
            int pos = found[i] >> PositionShift;
            int level = found[i] & ((1 << PositionShift) - 1);
            // Every scan starts at position 0.
            int sign = pos == 0 ? reader.ReadSymbol(fc.DcSignCdf(planeType, contexts.DcSignContext), 2) : reader.ReadBit();
            if (level >= MaxBaseBrRange)
                level += ReadGolomb(reader);
            int value = (level ^ -sign) + sign;
            if (pos == 0)
                dcValue = value;
            coefficients[pos] = value;
            // libaom masks the level to 20 bits before it counts toward the context.
            culLevel += level & 0xFFFFF;
        }

        culLevel = Math.Min(CoeffContextMask, culLevel);
        if (dcValue < 0)
            culLevel |= 1 << CoeffContextBits;
        else if (dcValue > 0)
            culLevel += 2 << CoeffContextBits;
        entropyContext = (byte)culLevel;
        return eob;
    }

    // A level, and above its byte the level capped at 3: a sum of them holds both contexts' sums.
    private static ushort Counted(int level) => (ushort)(level | (Math.Min(level, 3) << 8));

    // get_br_ctx_eob: the base range context of the last level, behind which all are 0.
    private static int LastRangeContext(int position, int bhl, TxClass txClass)
    {
        int column = position >> bhl;
        int row = position - (column << bhl);
        return position == 0 ? 0
            : Near(row, column, txClass) ? 7
            : 14;
    }

    private static bool Near(int row, int column, TxClass txClass) =>
        txClass switch
        {
            TxClass.TwoD => (row | column) < 2,
            TxClass.Horizontal => column == 0,
            _ => row == 0,
        };

    // The levels before the last one, from its position back to the first: CoefficientWriter's NzMapContext and BrContext
    // over the levels read so far. Adds the ones that are not 0 to found, which holds the last level, and returns how many
    // it holds then.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ReadLevels(
        RangeDecoder reader,
        Span<ushort> baseCdfs,
        Span<ushort> rangeCdfs,
        ReadOnlySpan<short> scan,
        Span<ushort> levels,
        int bhl,
        TxSize txSize,
        TxClass txClass,
        Span<int> found
    )
    {
        int count = 1;
        int stride = CoefficientWriter.PaddedIndex(1 << bhl, bhl);
        ReadOnlySpan<byte> offsets = txClass == TxClass.TwoD ? TxSizes.NzMapContextOffset(txSize) : [];
        for (int c = scan.Length - 1; c >= 0; c--)
        {
            int pos = scan[c];
            int column = pos >> bhl;
            int row = pos - (column << bhl);
            int at = CoefficientWriter.PaddedIndex(pos, bhl);
            int near = levels[at + 1] + levels[at + stride];
            int all;
            int offset;
            if (txClass == TxClass.TwoD)
            {
                near += levels[at + stride + 1];
                all = near + levels[at + (2 * stride)] + levels[at + 2];
                offset = offsets[pos];
            }
            else if (txClass == TxClass.Horizontal)
            {
                near += levels[at + (2 * stride)];
                all = near + levels[at + (3 * stride)] + levels[at + (4 * stride)];
                offset = CoefficientWriter.NzMapContextOffset1D(column);
            }
            else
            {
                near += levels[at + 2];
                all = near + levels[at + 3] + levels[at + 4];
                offset = CoefficientWriter.NzMapContextOffset1D(row);
            }

            int context = txClass == TxClass.TwoD && pos == 0 ? 0 : Math.Min(((all >> 8) + 1) >> 1, 4) + offset;
            int level = reader.ReadSymbol4(baseCdfs.Slice(context * 5, 5));
            if (level > NumBaseLevels)
            {
                int rangeContext = Math.Min(((near & 0xFF) + 1) >> 1, 6);
                if (pos != 0)
                    rangeContext += Near(row, column, txClass) ? 7 : 14;
                level += ReadBaseRange(reader, rangeCdfs.Slice(rangeContext * 5, 5));
            }

            levels[at] = Counted(level);
            found[count] = (pos << PositionShift) | level;
            count += (int)((uint)-level >> 31);
        }

        return count;
    }

    // av1_get_ext_tx_set_type of an intra transform.
    internal static ExtTxSet IntraSetType(TxSize txSize, bool reducedTxSet)
    {
        int squareUp = Math.Max(TxSizes.Width(txSize), TxSizes.Height(txSize));
        if (squareUp >= 32)
            return ExtTxSet.DctOnly;
        if (reducedTxSet)
            return ExtTxSet.Dtt4Idtx;
        return Math.Min(TxSizes.Width(txSize), TxSizes.Height(txSize)) == 16 ? ExtTxSet.Dtt4Idtx : ExtTxSet.Dtt4Idtx1DDct;
    }

    // av1_get_ext_tx_set_type of an inter transform.
    internal static ExtTxSet InterSetType(TxSize txSize, bool reducedTxSet)
    {
        int squareUp = Math.Max(TxSizes.Width(txSize), TxSizes.Height(txSize));
        if (squareUp > 32)
            return ExtTxSet.DctOnly;
        if (squareUp == 32 || reducedTxSet)
            return ExtTxSet.DctIdtx;
        return Math.Min(TxSizes.Width(txSize), TxSizes.Height(txSize)) == 16 ? ExtTxSet.Dtt9Idtx1DDct : ExtTxSet.All16;
    }

    // The types of an inter luma transform in the order of their symbols (av1_ext_tx_inv), one where none is coded, and
    // ext_tx_set_index, with reduced_tx_set_used 0.
    internal static ReadOnlySpan<byte> InterTypes(TxSize txSize, out int set)
    {
        ExtTxSet type = InterSetType(txSize, false);
        set =
            type == ExtTxSet.All16 ? 1
            : type == ExtTxSet.Dtt9Idtx1DDct ? 2
            : 3;
        return type switch
        {
            ExtTxSet.All16 => InverseAll16,
            ExtTxSet.Dtt9Idtx1DDct => InverseDtt9Idtx1DDct,
            ExtTxSet.DctIdtx => InverseDctIdtx,
            _ => [(byte)TxType.DctDct],
        };
    }

    // The same of an intra luma transform.
    internal static ReadOnlySpan<byte> IntraTypes(TxSize txSize, out int set)
    {
        ExtTxSet type = IntraSetType(txSize, false);
        set = type == ExtTxSet.Dtt4Idtx1DDct ? 1 : 2;
        return type switch
        {
            ExtTxSet.Dtt4Idtx1DDct => InverseDtt4Idtx1DDct,
            ExtTxSet.Dtt4Idtx => InverseDtt4Idtx,
            _ => [(byte)TxType.DctDct],
        };
    }

    // av1_get_tx_type of an intra chroma transform: intra_mode_to_tx_type of the uv mode where its set allows it,
    // DCT_DCT in a lossless segment.
    internal static TxType ChromaTxType(UvPredictionMode uvMode, TxSize txSize, bool lossless, bool reducedTxSet)
    {
        if (lossless || Math.Max(TxSizes.Width(txSize), TxSizes.Height(txSize)) > 32)
            return TxType.DctDct;
        TxType type = ModeInfoWriter.UvIntraMode(uvMode) switch
        {
            PredictionMode.V or PredictionMode.D113 or PredictionMode.D67 or PredictionMode.SmoothV => TxType.AdstDct,
            PredictionMode.H or PredictionMode.D157 or PredictionMode.D203 or PredictionMode.SmoothH => TxType.DctAdst,
            PredictionMode.D135 or PredictionMode.Smooth or PredictionMode.Paeth => TxType.AdstAdst,
            _ => TxType.DctDct,
        };
        return TxSizes.Allows(IntraSetType(txSize, reducedTxSet), type) ? type : TxType.DctDct;
    }

    // av1_read_tx_type of a luma transform with coefficients: none in a lossless segment (qindex 0) or where the set
    // holds one type; an inter block's in inter_ext_tx_cdf of its set's index (ext_tx_set_index), an intra block's in
    // intra_ext_tx_cdf of its prediction direction.
    private static TxType ReadTxType(RangeDecoder reader, FrameContext fc, TxSize txSize, in CoefficientContexts contexts)
    {
        if (contexts.SegmentQIndex == 0)
            return TxType.DctDct;
        ExtTxSet set = contexts.IsInter
            ? InterSetType(txSize, contexts.ReducedTxSet)
            : IntraSetType(txSize, contexts.ReducedTxSet);
        int count = SetSizes[(int)set];
        if (count <= 1)
            return TxType.DctDct;
        int squareIndex = System.Numerics.BitOperations.Log2((uint)Math.Min(TxSizes.Width(txSize), TxSizes.Height(txSize))) - 2;
        if (contexts.IsInter)
        {
            return set switch
            {
                ExtTxSet.All16 => (TxType)InverseAll16[reader.ReadSymbol(fc.InterExtTxCdf(1, squareIndex), count)],
                ExtTxSet.Dtt9Idtx1DDct => (TxType)
                    InverseDtt9Idtx1DDct[reader.ReadSymbol(fc.InterExtTxCdf(2, squareIndex), count)],
                _ => (TxType)InverseDctIdtx[reader.ReadSymbol(fc.InterExtTxCdf(3, squareIndex), count)],
            };
        }

        if (set == ExtTxSet.Dtt4Idtx)
            return (TxType)
                InverseDtt4Idtx[reader.ReadSymbol(fc.IntraExtTxCdf(2, squareIndex, (int)contexts.IntraDirection), count)];
        return (TxType)
            InverseDtt4Idtx1DDct[reader.ReadSymbol(fc.IntraExtTxCdf(1, squareIndex, (int)contexts.IntraDirection), count)];
    }

    // The base range symbols of a level above NUM_BASE_LEVELS: up to four of BR_CDF_SIZE - 1 each.
    private static int ReadBaseRange(RangeDecoder reader, Span<ushort> cdf)
    {
        int added = 0;
        for (int idx = 0; idx < CoeffBaseRange; idx += BrCdfSize - 1)
        {
            int k = reader.ReadSymbol4(cdf);
            added += k;
            if (k < BrCdfSize - 1)
                break;
        }

        return added;
    }

    // read_golomb.
    private static int ReadGolomb(RangeDecoder reader)
    {
        int x = 1;
        int length = 0;
        int bit = 0;
        while (bit == 0)
        {
            bit = reader.ReadBit();
            if (++length > MaxGolombLength)
                throw new MalformedFileException("An AV1 coefficient's Exp-Golomb code is longer than 20 bits.");
        }

        for (int i = 0; i < length - 1; i++)
            x = (x << 1) + reader.ReadBit();
        return x - 1;
    }
}
