// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/enums.h, av1/common/common_data.h, av1/common/blockd.h, av1/common/scan.c, av1/common/txb_common.c, av1/common/txb_common.h, av1/common/idct.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Transform;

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

// TX_TYPE in libaom's order: the first name is the vertical (column) transform, the second the horizontal one.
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

// TX_CLASS: a two-dimensional transform, or one that transforms only across rows or only down columns.
internal enum TxClass
{
    TwoD,
    Horizontal,
    Vertical,
}

// TxSetType in libaom's order.
internal enum ExtTxSet
{
    DctOnly,
    DctIdtx,
    Dtt4Idtx,
    Dtt4Idtx1DDct,
    Dtt9Idtx1DDct,
    All16,
}

// TX_TYPE_1D in libaom's order.
internal enum TxType1D
{
    Dct,
    Adst,
    FlipAdst,
    Identity,
}

internal static class TxSizes
{
    internal const int Count = 19;

    // Coefficients of a side longer than 32 are never coded: such a transform keeps its first 32.
    private const int MaxCodedSide = 32;

    private const short DefaultScan = 0;
    private const short RowScan = 1;
    private const short ColumnScan = 2;

    private static readonly byte[] Wide = [4, 8, 16, 32, 64, 4, 8, 8, 16, 16, 32, 32, 64, 4, 16, 8, 32, 16, 64];
    private static readonly byte[] High = [4, 8, 16, 32, 64, 8, 4, 16, 8, 32, 16, 64, 32, 16, 4, 32, 8, 64, 16];

    // vtx_tab and htx_tab.
    private static readonly TxType1D[] Vertical =
    [
        TxType1D.Dct,
        TxType1D.Adst,
        TxType1D.Dct,
        TxType1D.Adst,
        TxType1D.FlipAdst,
        TxType1D.Dct,
        TxType1D.FlipAdst,
        TxType1D.Adst,
        TxType1D.FlipAdst,
        TxType1D.Identity,
        TxType1D.Dct,
        TxType1D.Identity,
        TxType1D.Adst,
        TxType1D.Identity,
        TxType1D.FlipAdst,
        TxType1D.Identity,
    ];

    private static readonly TxType1D[] Horizontal =
    [
        TxType1D.Dct,
        TxType1D.Dct,
        TxType1D.Adst,
        TxType1D.Adst,
        TxType1D.Dct,
        TxType1D.FlipAdst,
        TxType1D.FlipAdst,
        TxType1D.FlipAdst,
        TxType1D.Adst,
        TxType1D.Identity,
        TxType1D.Identity,
        TxType1D.Dct,
        TxType1D.Identity,
        TxType1D.Adst,
        TxType1D.Identity,
        TxType1D.FlipAdst,
    ];

    // av1_ext_tx_used: the types each set holds, one bit per TX_TYPE.
    private static readonly ushort[] SetTypes = [0x0001, 0x0201, 0x020F, 0x0E0F, 0x0FFF, 0xFFFF];

    // av1_scan_orders[size][type]: the default (diagonal) scan of a size, its row scan and its column scan, built once.
    private static readonly short[][] Scans = BuildScans();
    private static readonly short[][] Orders = Array.ConvertAll(Scans, OrderOf);
    private static readonly byte[][] NzMapContextOffsets = BuildNzMapContextOffsets();

    internal static int Width(TxSize txSize) => Wide[(int)txSize];

    internal static int Height(TxSize txSize) => High[(int)txSize];

    // The coded coefficients of a size: av1_get_adjusted_tx_size's sides.
    internal static int CodedWidth(TxSize txSize) => Math.Min(Width(txSize), MaxCodedSide);

    internal static int CodedHeight(TxSize txSize) => Math.Min(Height(txSize), MaxCodedSide);

    internal static int CodedArea(TxSize txSize) => CodedWidth(txSize) * CodedHeight(txSize);

    // av1_get_tx_scale: the dequantised coefficient's right shift for a transform of more than 256 or 1024 pixels.
    internal static int Scale(TxSize txSize)
    {
        int pixels = Width(txSize) * Height(txSize);
        return (pixels > 256 ? 1 : 0) + (pixels > 1024 ? 1 : 0);
    }

    internal static TxType1D VerticalType(TxType txType) => Vertical[(int)txType];

    internal static TxType1D HorizontalType(TxType txType) => Horizontal[(int)txType];

    // tx_type_to_class.
    internal static TxClass Class(TxType txType) =>
        txType switch
        {
            TxType.VDct or TxType.VAdst or TxType.VFlipAdst => TxClass.Vertical,
            TxType.HDct or TxType.HAdst or TxType.HFlipAdst => TxClass.Horizontal,
            _ => TxClass.TwoD,
        };

    // get_tx_size for the sides of a transform (squares, 2:1 and 4:1).
    internal static TxSize FromSides(int width, int height)
    {
        for (int i = 0; i < Count; i++)
        {
            if (Wide[i] == width && High[i] == height)
                return (TxSize)i;
        }

        throw new ArgumentException($"AV1 has no {width}x{height} transform.", nameof(width));
    }

    // sub_tx_size_map: the transform one depth below.
    internal static TxSize Sub(TxSize txSize) =>
        txSize switch
        {
            TxSize.Tx8x8 or TxSize.Tx4x8 or TxSize.Tx8x4 => TxSize.Tx4x4,
            TxSize.Tx16x16 or TxSize.Tx8x16 or TxSize.Tx16x8 => TxSize.Tx8x8,
            TxSize.Tx32x32 or TxSize.Tx16x32 or TxSize.Tx32x16 => TxSize.Tx16x16,
            TxSize.Tx64x64 or TxSize.Tx32x64 or TxSize.Tx64x32 => TxSize.Tx32x32,
            TxSize.Tx4x16 => TxSize.Tx4x8,
            TxSize.Tx16x4 => TxSize.Tx8x4,
            TxSize.Tx8x32 => TxSize.Tx8x16,
            TxSize.Tx32x8 => TxSize.Tx16x8,
            TxSize.Tx16x64 => TxSize.Tx16x32,
            TxSize.Tx64x16 => TxSize.Tx32x16,
            _ => TxSize.Tx4x4,
        };

    // av1_get_adjusted_tx_size: a side of 64 becomes 32.
    internal static TxSize Adjusted(TxSize txSize) =>
        txSize switch
        {
            TxSize.Tx64x64 or TxSize.Tx64x32 or TxSize.Tx32x64 => TxSize.Tx32x32,
            TxSize.Tx64x16 => TxSize.Tx32x16,
            TxSize.Tx16x64 => TxSize.Tx16x32,
            _ => txSize,
        };

    // av1_get_ext_tx_set_type for an intra block with reduced_tx_set_used 0.
    internal static ExtTxSet IntraSet(TxSize txSize)
    {
        int squareUp = Math.Max(Width(txSize), Height(txSize));
        if (squareUp >= 32)
            return ExtTxSet.DctOnly;
        return Math.Min(Width(txSize), Height(txSize)) == 16 ? ExtTxSet.Dtt4Idtx : ExtTxSet.Dtt4Idtx1DDct;
    }

    internal static bool Allows(ExtTxSet set, TxType txType) => (SetTypes[(int)set] >> (int)txType & 1) != 0;

    // The scan into coefficients laid out column by column, as libaom stores them: index = column * height + row, at
    // the coded size.
    internal static ReadOnlySpan<short> Scan(TxSize txSize, TxType txType) => Scans[(int)txSize * 3 + ScanKind(txType)];

    // One more than each coded position's place in Scan, by position.
    internal static ReadOnlySpan<short> Order(TxSize txSize, TxType txType) => Orders[(int)txSize * 3 + ScanKind(txType)];

    private static int ScanKind(TxType txType) =>
        txType switch
        {
            TxType.VDct or TxType.VAdst or TxType.VFlipAdst => RowScan,
            TxType.HDct or TxType.HAdst or TxType.HFlipAdst => ColumnScan,
            _ => DefaultScan,
        };

    // av1_nz_map_ctx_offset[size]: the base-level context offset of each coded position of a two-dimensional class.
    internal static ReadOnlySpan<byte> NzMapContextOffset(TxSize txSize) => NzMapContextOffsets[(int)txSize];

    // scan.c's tables follow three rules: the default scan walks the anti-diagonals (column plus row constant),
    // alternating direction for a square size, from the top row down for a size taller than wide and from the left
    // column right for one wider than tall; mrow visits row by row and mcol column by column.
    private static short[][] BuildScans()
    {
        var scans = new short[Count * 3][];
        for (int size = 0; size < Count; size++)
        {
            var txSize = (TxSize)size;
            int w = CodedWidth(txSize);
            int h = CodedHeight(txSize);
            var diagonal = new short[w * h];
            int n = 0;
            for (int sum = 0; sum < w + h - 1; sum++)
            {
                bool columnsDown = w == h ? (sum & 1) == 1 : w < h;
                int first = Math.Max(0, sum - h + 1);
                int last = Math.Min(w - 1, sum);
                for (int i = 0; i <= last - first; i++)
                {
                    int column = columnsDown ? last - i : first + i;
                    diagonal[n++] = (short)(column * h + sum - column);
                }
            }

            var rows = new short[w * h];
            var columns = new short[w * h];
            for (int i = 0; i < w * h; i++)
            {
                rows[i] = (short)((i % w) * h + i / w);
                columns[i] = (short)i;
            }

            scans[size * 3 + DefaultScan] = diagonal;
            scans[size * 3 + RowScan] = rows;
            scans[size * 3 + ColumnScan] = columns;
        }

        return scans;
    }

    // txb_common.h's rule for av1_nz_map_ctx_offset: the comparison of the full size's sides, the positions of the
    // coded size.
    private static byte[][] BuildNzMapContextOffsets()
    {
        var offsets = new byte[Count][];
        for (int size = 0; size < Count; size++)
        {
            var txSize = (TxSize)size;
            int width = Width(txSize);
            int height = Height(txSize);
            int h = CodedHeight(txSize);
            var table = new byte[CodedArea(txSize)];
            for (int index = 1; index < table.Length; index++)
            {
                int column = index / h;
                int row = index % h;
                table[index] = (byte)(
                    width < height && row < 2 ? 11
                    : width > height && column < 2 ? 16
                    : row + column < 2 ? 1
                    : row + column < 4 ? 6
                    : 21
                );
            }

            offsets[size] = table;
        }

        return offsets;
    }

    private static short[] OrderOf(short[] scan)
    {
        var order = new short[scan.Length];
        for (int i = 0; i < scan.Length; i++)
            order[scan[i]] = (short)(i + 1);
        return order;
    }
}
