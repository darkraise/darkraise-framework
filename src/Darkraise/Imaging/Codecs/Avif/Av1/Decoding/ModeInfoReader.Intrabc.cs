// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/decodemv.c, av1/decoder/decodeframe.c, av1/common/mvref_common.c, av1/common/mvref_common.h, av1/common/av1_common_int.h, av1/common/entropymv.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// read_intrabc_info's displacement vector (av1_find_mv_refs and setup_ref_mv_list for INTRA_FRAME, whose candidates are
// the intra block copy blocks around the block, av1_find_best_ref_mvs, av1_find_ref_dv, read_mv with the ndvc CDFs
// and av1_is_dv_valid), and an intra block copy block's transform sizes as parse_decode_block reads an inter block's
// (read_tx_size_vartx, or read_tx_size and set_txfm_ctxs). An intra frame has no reference frame motion vectors, so
// add_tpl_ref_mv and process_single_ref_mv_candidate add nothing.
internal sealed partial class ModeInfoReader
{
    // MAX_REF_MV_STACK_SIZE, MAX_MV_REF_CANDIDATES, REF_CAT_LEVEL and MVREF_ROW_COLS.
    private const int MaxRefMvStack = 8;
    private const int MaxMvRefCandidates = 2;
    private const int RefCatLevel = 640;
    private const int MvrefRowCols = 3;

    // MV_BORDER: 16 samples in 1/8 units.
    private const int MvBorder = 16 << 3;

    // MV_UPP and MV_LOW.
    private const int MvUpp = 1 << 14;
    private const int MvLow = -(1 << 14);

    // INTRABC_DELAY_PIXELS and INTRABC_DELAY_SB64.
    private const int IntrabcDelayPixels = 256;
    private const int IntrabcDelaySb64 = IntrabcDelayPixels / 64;

    // MV_JOINTS, MV_CLASSES and CLASS0_SIZE.
    private const int MvJoints = 4;
    private const int MvClasses = 11;
    private const int Class0Size = 2;

    // MAX_VARTX_DEPTH.
    private const int MaxVarTxDepth = 2;

    // TX_SIZES: the square transforms.
    private const int SquareTxSizes = 5;

    // ref_mv_stack and ref_mv_weight of the block being read: rows, columns and weights.
    private readonly int[] _stackRow = new int[MaxRefMvStack];
    private readonly int[] _stackCol = new int[MaxRefMvStack];
    private readonly int[] _stackWeight = new int[MaxRefMvStack];
    private int _stackCount;

    // read_intrabc_info after use_intrabc: the reference vector (the nearest or near candidate, else av1_find_ref_dv),
    // then the coded difference in whole samples. An invalid vector is MalformedFileException.
    private void ReadDisplacement(BlockInfo block)
    {
        FindRefMvs(block);
        int count = Math.Min(_stackCount, MaxMvRefCandidates);
        Span<int> rows = [0, 0];
        Span<int> cols = [0, 0];
        for (int i = 0; i < count; i++)
        {
            rows[i] = LowerPrecision(_stackRow[i]);
            cols[i] = LowerPrecision(_stackCol[i]);
        }

        int refRow = rows[0];
        int refCol = cols[0];
        if (refRow == 0 && refCol == 0)
        {
            refRow = rows[1];
            refCol = cols[1];
        }

        if (refRow == 0 && refCol == 0)
        {
            // av1_find_ref_dv: a superblock up, or with no superblock row above in the tile, a superblock and the
            // intra block copy delay to the left.
            if (block.MiRow - _superblockMi < _tileRow)
            {
                refRow = 0;
                refCol = (-4 * _superblockMi - IntrabcDelayPixels) * 8;
            }
            else
            {
                refRow = -4 * _superblockMi * 8;
                refCol = 0;
            }
        }

        bool valid = (refCol & 7) == 0 && (refRow & 7) == 0;
        refCol = (refCol >> 3) * 8;
        refRow = (refRow >> 3) * 8;

        // read_mv with MV_SUBPEL_NONE, then assign_dv; MV holds int16 fields.
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        int joint = reader.ReadSymbol(fc.NdvcJointsCdf(), MvJoints);
        int diffRow = joint is 2 or 3 ? ReadMvComponent(row: true) : 0;
        int diffCol = joint is 1 or 3 ? ReadMvComponent(row: false) : 0;
        int dvRow = (short)(refRow + diffRow);
        int dvCol = (short)(refCol + diffCol);
        dvCol = (dvCol >> 3) * 8;
        dvRow = (dvRow >> 3) * 8;
        valid = valid && dvRow > MvLow && dvRow < MvUpp && dvCol > MvLow && dvCol < MvUpp && IsDvValid(block, dvRow, dvCol);
        if (!valid)
            throw new MalformedFileException("An AV1 intra block copy vector points outside the decoded area.");
        block.DvRow = dvRow;
        block.DvCol = dvCol;
    }

    // read_mv_component without subpel precision: the fraction is 3 and the high-precision bit 1.
    private int ReadMvComponent(bool row)
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        int sign = reader.ReadSymbol(row ? fc.NdvcComps0SignCdf() : fc.NdvcComps1SignCdf(), 2);
        int mvClass = reader.ReadSymbol(row ? fc.NdvcComps0ClassesCdf() : fc.NdvcComps1ClassesCdf(), MvClasses);
        int d;
        int magnitude;
        if (mvClass == 0)
        {
            d = reader.ReadSymbol(row ? fc.NdvcComps0Class0Cdf() : fc.NdvcComps1Class0Cdf(), Class0Size);
            magnitude = 0;
        }
        else
        {
            d = 0;
            for (int i = 0; i < mvClass; i++)
                d |= reader.ReadSymbol(row ? fc.NdvcComps0BitsCdf(i) : fc.NdvcComps1BitsCdf(i), 2) << i;
            magnitude = Class0Size << (mvClass + 2);
        }

        magnitude += ((d << 3) | (3 << 1) | 1) + 1;
        return sign != 0 ? -magnitude : magnitude;
    }

    // lower_mv_precision without high precision: an odd component moves one toward zero.
    private static int LowerPrecision(int v) => (v & 1) != 0 ? v + (v > 0 ? -1 : 1) : v;

    // setup_ref_mv_list for INTRA_FRAME: the stack of the neighbours' vectors with their weights, the nearest rows and
    // columns first, sorted by weight, each vector clamped (clamp_mv_ref).
    private void FindRefMvs(BlockInfo block)
    {
        int r = block.MiRow;
        int c = block.MiCol;
        BlockSize size = block.Mode.Size;
        int bw = BlockSizes.MiWidth(size);
        int bh = BlockSizes.MiHeight(size);
        bool hasTopRight = HasTopRight(block, r, c, Math.Max(bw, bh));
        int rowAdjust = bh < 2 && (r & 1) != 0 ? 1 : 0;
        int colAdjust = bw < 2 && (c & 1) != 0 ? 1 : 0;
        int processedRows = 0;
        int processedCols = 0;
        _stackCount = 0;

        int maxRowOffset = 0;
        if (Up(r))
        {
            maxRowOffset = bh < 2 ? -(2 << 1) + rowAdjust : -(MvrefRowCols << 1) + rowAdjust;
            maxRowOffset = Math.Clamp(maxRowOffset, _tileRow - r, _tileRowEnd - r - 1);
        }

        int maxColOffset = 0;
        if (Left(c))
        {
            maxColOffset = bw < 2 ? -(2 << 1) + colAdjust : -(MvrefRowCols << 1) + colAdjust;
            maxColOffset = Math.Clamp(maxColOffset, _tileCol - c, _tileColEnd - c - 1);
        }

        if (Math.Abs(maxRowOffset) >= 1)
            ScanRow(r, c, bw, -1, maxRowOffset, ref processedRows);
        if (Math.Abs(maxColOffset) >= 1)
            ScanColumn(r, c, bh, -1, maxColOffset, ref processedCols);
        if (hasTopRight)
            ScanBlock(r, c, -1, bw);

        int nearestCount = _stackCount;
        for (int i = 0; i < nearestCount; i++)
            _stackWeight[i] += RefCatLevel;

        ScanBlock(r, c, -1, -1);
        for (int idx = 2; idx <= MvrefRowCols; idx++)
        {
            int rowOffset = -(idx << 1) + 1 + rowAdjust;
            int colOffset = -(idx << 1) + 1 + colAdjust;
            if (Math.Abs(rowOffset) <= Math.Abs(maxRowOffset) && Math.Abs(rowOffset) > processedRows)
                ScanRow(r, c, bw, rowOffset, maxRowOffset, ref processedRows);
            if (Math.Abs(colOffset) <= Math.Abs(maxColOffset) && Math.Abs(colOffset) > processedCols)
                ScanColumn(r, c, bh, colOffset, maxColOffset, ref processedCols);
        }

        SortByWeight(0, nearestCount);
        SortByWeight(nearestCount, _stackCount);

        // clamp_mv_ref against the block's distances to the frame's edges (xd->mb_to_*_edge), in 1/8 units.
        int left = -(c * 4 * 8) - bw * 4 * 8 - MvBorder;
        int right = (_miCols - bw - c) * 4 * 8 + bw * 4 * 8 + MvBorder;
        int top = -(r * 4 * 8) - bh * 4 * 8 - MvBorder;
        int bottom = (_miRows - bh - r) * 4 * 8 + bh * 4 * 8 + MvBorder;
        for (int i = 0; i < _stackCount; i++)
        {
            _stackCol[i] = Math.Clamp(_stackCol[i], left, right);
            _stackRow[i] = Math.Clamp(_stackRow[i], top, bottom);
        }
    }

    // The bubble sort of setup_ref_mv_list over [start, end): a heavier entry moves ahead of a lighter one.
    private void SortByWeight(int start, int end)
    {
        int length = end;
        while (length > start)
        {
            int last = start;
            for (int i = start + 1; i < length; i++)
            {
                if (_stackWeight[i - 1] < _stackWeight[i])
                {
                    (_stackRow[i - 1], _stackRow[i]) = (_stackRow[i], _stackRow[i - 1]);
                    (_stackCol[i - 1], _stackCol[i]) = (_stackCol[i], _stackCol[i - 1]);
                    (_stackWeight[i - 1], _stackWeight[i]) = (_stackWeight[i], _stackWeight[i - 1]);
                    last = i;
                }
            }

            length = last;
        }
    }

    // add_ref_mv_candidate for INTRA_FRAME: only an intra block copy block (is_inter_block) adds its vector, or adds
    // weight to an equal one already stacked.
    private void AddCandidate(BlockInfo candidate, int weight)
    {
        if (!candidate.UseIntrabc)
            return;
        int index = 0;
        for (; index < _stackCount; index++)
        {
            if (_stackRow[index] == candidate.DvRow && _stackCol[index] == candidate.DvCol)
            {
                _stackWeight[index] += weight;
                return;
            }
        }

        if (_stackCount < MaxRefMvStack)
        {
            _stackRow[index] = candidate.DvRow;
            _stackCol[index] = candidate.DvCol;
            _stackWeight[index] = weight;
            _stackCount++;
        }
    }

    // scan_row_mbmi: the row rowOffset above the block, across its width (at most 64 samples).
    private void ScanRow(int r, int c, int bw, int rowOffset, int maxRowOffset, ref int processedRows)
    {
        int end = Math.Min(Math.Min(bw, _miCols - c), 16);
        int colOffset = 0;
        if (Math.Abs(rowOffset) > 1)
        {
            colOffset = 1;
            if ((c & 1) != 0 && bw < 2)
                colOffset--;
        }

        bool step16 = bw >= 16;
        for (int i = 0; i < end; )
        {
            BlockInfo candidate = _grid[(r + rowOffset) * _miCols + c + colOffset + i]!;
            int candidateWide = BlockSizes.MiWidth(candidate.Mode.Size);
            int length = Math.Min(bw, candidateWide);
            if (step16)
                length = Math.Max(4, length);
            else if (Math.Abs(rowOffset) > 1)
                length = Math.Max(length, 2);
            int weight = 2;
            if (bw >= 2 && bw <= candidateWide)
            {
                int increment = Math.Min(-maxRowOffset + rowOffset + 1, BlockSizes.MiHeight(candidate.Mode.Size));
                weight = Math.Max(weight, increment);
                processedRows = increment - rowOffset - 1;
            }

            AddCandidate(candidate, length * weight);
            i += length;
        }
    }

    // scan_col_mbmi: the column colOffset left of the block, down its height (at most 64 samples).
    private void ScanColumn(int r, int c, int bh, int colOffset, int maxColOffset, ref int processedCols)
    {
        int end = Math.Min(Math.Min(bh, _miRows - r), 16);
        int rowOffset = 0;
        if (Math.Abs(colOffset) > 1)
        {
            rowOffset = 1;
            if ((r & 1) != 0 && bh < 2)
                rowOffset--;
        }

        bool step16 = bh >= 16;
        for (int i = 0; i < end; )
        {
            BlockInfo candidate = _grid[(r + rowOffset + i) * _miCols + c + colOffset]!;
            int candidateHigh = BlockSizes.MiHeight(candidate.Mode.Size);
            int length = Math.Min(bh, candidateHigh);
            if (step16)
                length = Math.Max(4, length);
            else if (Math.Abs(colOffset) > 1)
                length = Math.Max(length, 2);
            int weight = 2;
            if (bh >= 2 && bh <= candidateHigh)
            {
                int increment = Math.Min(-maxColOffset + colOffset + 1, BlockSizes.MiWidth(candidate.Mode.Size));
                weight = Math.Max(weight, increment);
                processedCols = increment - colOffset - 1;
            }

            AddCandidate(candidate, length * weight);
            i += length;
        }
    }

    // scan_blk_mbmi: the single 4x4 unit at the offsets, where it lies in the tile.
    private void ScanBlock(int r, int c, int rowOffset, int colOffset)
    {
        int row = r + rowOffset;
        int col = c + colOffset;
        if (row < _tileRow || col < _tileCol || row >= _tileRowEnd || col >= _tileColEnd)
            return;
        AddCandidate(_grid[row * _miCols + col]!, 4);
    }

    // has_top_right with set_mi_row_col's is_last_vertical_rect and is_first_horizontal_rect.
    private bool HasTopRight(BlockInfo block, int r, int c, int bs)
    {
        int bw = BlockSizes.MiWidth(block.Mode.Size);
        int bh = BlockSizes.MiHeight(block.Mode.Size);
        int maskRow = r & (_superblockMi - 1);
        int maskCol = c & (_superblockMi - 1);
        if (bs > 16)
            return false;
        bool hasTopRight = !((maskRow & bs) != 0 && (maskCol & bs) != 0);
        while (bs < _superblockMi)
        {
            if ((maskCol & bs) == 0)
                break;
            if ((maskCol & (2 * bs)) != 0 && (maskRow & (2 * bs)) != 0)
            {
                hasTopRight = false;
                break;
            }

            bs <<= 1;
        }

        if (bw < bh && ((c + bw) & (bh - 1)) != 0)
            hasTopRight = true;
        if (bw > bh && (r & (bw - 1)) != 0)
            hasTopRight = false;
        if (block.Partition == PartitionType.VertA && bw == bh && (maskRow & bs) != 0)
            hasTopRight = false;
        return hasTopRight;
    }

    // av1_is_dv_valid: the source block lies in the tile (with a chroma sample to its left and above for a sub-8x8
    // chroma block), in a superblock already decoded at least INTRABC_DELAY_SB64 64-sample columns back, and above
    // the wavefront.
    private bool IsDvValid(BlockInfo block, int dvRow, int dvCol)
    {
        const int Scale = 8;
        int r = block.MiRow;
        int c = block.MiCol;
        int bw = BlockSizes.Width(block.Mode.Size);
        int bh = BlockSizes.Height(block.Mode.Size);
        if ((dvRow & (Scale - 1)) != 0 || (dvCol & (Scale - 1)) != 0)
            return false;
        int srcTop = r * 4 * Scale + dvRow;
        int tileTop = _tileRow * 4 * Scale;
        if (srcTop < tileTop)
            return false;
        int srcLeft = c * 4 * Scale + dvCol;
        int tileLeft = _tileCol * 4 * Scale;
        if (srcLeft < tileLeft)
            return false;
        int srcBottom = (r * 4 + bh) * Scale + dvRow;
        if (srcBottom > _tileRowEnd * 4 * Scale)
            return false;
        int srcRight = (c * 4 + bw) * Scale + dvCol;
        if (srcRight > _tileColEnd * 4 * Scale)
            return false;

        if (block.ChromaReference && _sequence.NumPlanes > 1)
        {
            if (bw < 8 && _subX != 0 && srcLeft < tileLeft + 4 * Scale)
                return false;
            if (bh < 8 && _subY != 0 && srcTop < tileTop + 4 * Scale)
                return false;
        }

        int sbLog2 = System.Numerics.BitOperations.Log2((uint)_superblockMi);
        int activeSbRow = r >> sbLog2;
        int activeSb64Col = (c * 4) >> 6;
        int sbSize = _superblockMi * 4;
        int srcSbRow = ((srcBottom >> 3) - 1) / sbSize;
        int srcSb64Col = ((srcRight >> 3) - 1) >> 6;
        int sb64PerRow = ((_tileColEnd - _tileCol - 1) >> 4) + 1;
        int activeSb64 = activeSbRow * sb64PerRow + activeSb64Col;
        int srcSb64 = srcSbRow * sb64PerRow + srcSb64Col;
        if (srcSb64 >= activeSb64 - IntrabcDelaySb64)
            return false;

        int gradient = 1 + IntrabcDelaySb64 + (sbSize > 64 ? 1 : 0);
        int wavefront = gradient * (activeSbRow - srcSbRow);
        return srcSbRow <= activeSbRow && srcSb64Col < activeSb64Col - IntrabcDelaySb64 + wavefront;
    }

    // parse_decode_block's transform size of an inter block: read_tx_size_vartx from the largest transform under
    // TX_MODE_SELECT for a block above 4x4 that is neither skipped nor lossless, else read_tx_size's inter rules (no
    // symbol) and set_txfm_ctxs, which gives a skipped block's contexts its own size.
    private void ReadInterTxSize(BlockInfo block, bool lossless)
    {
        int r = block.MiRow;
        int c = block.MiCol;
        BlockSize size = block.Mode.Size;
        int bw = BlockSizes.MiWidth(size);
        int bh = BlockSizes.MiHeight(size);
        if (_header.TxMode == TxMode.Select && size != BlockSize.Block4x4 && !block.Mode.Skip && !lossless)
        {
            TxSize largest = ModeInfoWriter.MaxTxSize(size);
            block.InterTxSizes = new TxSize[bw * bh];
            int txHigh = TxSizes.Height(largest) >> 2;
            int txWide = TxSizes.Width(largest) >> 2;
            for (int row = 0; row < bh; row += txHigh)
            {
                for (int col = 0; col < bw; col += txWide)
                    ReadVarTx(block, largest, 0, row, col);
            }

            return;
        }

        TxSize txSize = lossless || _header.TxMode == TxMode.Only4x4 ? TxSize.Tx4x4 : ModeInfoWriter.MaxTxSize(size);
        block.Mode.TxSize = txSize;
        bool skip = block.Mode.Skip;
        _aboveTxfm.AsSpan(c, bw).Fill((byte)(skip ? bw * 4 : TxSizes.Width(txSize)));
        _leftTxfm.AsSpan(r & (MaxMib - 1), bh).Fill((byte)(skip ? bh * 4 : TxSizes.Height(txSize)));
    }

    // read_tx_size_vartx at (row, col) in 4x4 units of the block: a split flag per level down to MAX_VARTX_DEPTH or
    // TX_4X4, each leaf's size recorded over its units (set_inter_tx_size) and the contexts (txfm_partition_update).
    private void ReadVarTx(BlockInfo block, TxSize txSize, int depth, int row, int col)
    {
        int r = block.MiRow;
        int c = block.MiCol;
        BlockSize size = block.Mode.Size;
        int maxHigh = Math.Min(BlockSizes.MiHeight(size), _miRows - r);
        int maxWide = Math.Min(BlockSizes.MiWidth(size), _miCols - c);
        if (row >= maxHigh || col >= maxWide)
            return;
        if (depth == MaxVarTxDepth)
        {
            SetVarTx(block, txSize, txSize, row, col);
            return;
        }

        int context = TxfmPartitionContext(c + col, r + row, size, txSize);
        if (_reader!.ReadSymbol(_fc!.TxfmPartitionCdf(context), 2) == 0)
        {
            SetVarTx(block, txSize, txSize, row, col);
            return;
        }

        TxSize sub = TxSizes.Sub(txSize);
        if (sub == TxSize.Tx4x4)
        {
            SetVarTx(block, sub, txSize, row, col);
            return;
        }

        int subHigh = TxSizes.Height(sub) >> 2;
        int subWide = TxSizes.Width(sub) >> 2;
        for (int y = 0; y < TxSizes.Height(txSize) >> 2; y += subHigh)
        {
            for (int x = 0; x < TxSizes.Width(txSize) >> 2; x += subWide)
                ReadVarTx(block, sub, depth + 1, row + y, col + x);
        }
    }

    // set_inter_tx_size of txSize over region's units, mbmi->tx_size, and txfm_partition_update: the above contexts
    // across region's width take txSize's width, the left contexts down its height its height.
    private void SetVarTx(BlockInfo block, TxSize txSize, TxSize region, int row, int col)
    {
        int stride = BlockSizes.MiWidth(block.Mode.Size);
        int regionHigh = TxSizes.Height(region) >> 2;
        int regionWide = TxSizes.Width(region) >> 2;
        for (int y = 0; y < regionHigh; y++)
            block.InterTxSizes.AsSpan((row + y) * stride + col, regionWide).Fill(txSize);
        block.Mode.TxSize = txSize;
        _aboveTxfm.AsSpan(block.MiCol + col, regionWide).Fill((byte)TxSizes.Width(txSize));
        _leftTxfm.AsSpan((block.MiRow + row) & (MaxMib - 1), regionHigh).Fill((byte)TxSizes.Height(txSize));
    }

    // txfm_partition_context: whether the neighbours' transforms are narrower or shorter than txSize, in the category
    // of the block's largest square transform and whether txSize's square is that one.
    private int TxfmPartitionContext(int col, int row, BlockSize size, TxSize txSize)
    {
        int txw = TxSizes.Width(txSize);
        int txh = TxSizes.Height(txSize);
        int above = _aboveTxfm[col] < txw ? 1 : 0;
        int left = _leftTxfm[row & (MaxMib - 1)] < txh ? 1 : 0;
        if (txSize == TxSize.Tx4x4)
            return 0;
        int largest = SquareIndex(Math.Max(BlockSizes.Width(size), BlockSizes.Height(size)));
        int squareUp = SquareIndex(Math.Max(txw, txh));
        int category = (squareUp != largest && largest > (int)TxSize.Tx8x8 ? 1 : 0) + (SquareTxSizes - 1 - largest) * 2;
        return category * 3 + above + left;
    }

    // get_sqr_tx_size as a TX_SIZE index: TX_4X4 to TX_64X64, a side of 128 taking TX_64X64.
    private static int SquareIndex(int side) => Math.Min(System.Numerics.BitOperations.Log2((uint)side) - 2, 4);
}
