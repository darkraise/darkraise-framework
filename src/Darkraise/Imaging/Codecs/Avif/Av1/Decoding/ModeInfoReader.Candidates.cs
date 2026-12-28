// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/mvref_common.c, av1/common/mvref_common.h, av1/common/mv.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// setup_ref_mv_list: the motion vectors a block's own are coded against, from the blocks around it and from the motion
// of earlier frames, with the context its mode is read in. An intra block copy block looks for reference 0.
internal sealed partial class ModeInfoReader
{
    // MAX_REF_MV_STACK_SIZE, MAX_MV_REF_CANDIDATES, REF_CAT_LEVEL and MVREF_ROW_COLS.
    private const int MaxRefMvStack = 8;
    private const int MaxMvRefCandidates = 2;
    private const int RefCatLevel = 640;
    private const int MvrefRowCols = 3;

    // MV_BORDER: 16 samples in 1/8 units.
    private const int MvBorder = 16 << 3;

    // GLOBALMV_OFFSET and REFMV_OFFSET.
    private const int GlobalContext = 3;
    private const int RefContext = 4;

    // ref_mv_stack (this_mv and comp_mv) and ref_mv_weight of the block being read.
    private readonly MotionVector[] _stack = new MotionVector[MaxRefMvStack + 1];
    private readonly MotionVector[] _stackSecond = new MotionVector[MaxRefMvStack + 1];
    private readonly int[] _stackWeight = new int[MaxRefMvStack + 1];
    private int _stackCount;
    private int _newCount;
    private int _modeContext;
    private MotionVector _global;
    private MotionVector _globalSecond;

    internal void FindMotionVectors(BlockInfo block)
    {
        int r = block.MiRow;
        int c = block.MiCol;
        BlockSize size = block.Mode.Size;
        int bw = BlockSizes.MiWidth(size);
        int bh = BlockSizes.MiHeight(size);
        int rowAdjust = bh < 2 && (r & 1) != 0 ? 1 : 0;
        int colAdjust = bw < 2 && (c & 1) != 0 ? 1 : 0;
        int processedRows = 0;
        int processedCols = 0;
        int rowMatches = 0;
        int colMatches = 0;
        _stackCount = 0;
        _newCount = 0;
        _modeContext = 0;
        _global = block.Ref0 > 0 ? GlobalVector(block, block.Ref0) : default;
        _globalSecond = block.IsCompound ? GlobalVector(block, block.Ref1) : default;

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

        if (maxRowOffset != 0)
            ScanRow(block, -1, maxRowOffset, ref processedRows, ref rowMatches);
        if (maxColOffset != 0)
            ScanColumn(block, -1, maxColOffset, ref processedCols, ref colMatches);
        if (HasTopRight(block, r, c, Math.Max(bw, bh)))
            ScanBlock(block, -1, bw, ref rowMatches);

        int nearestMatches = (rowMatches > 0 ? 1 : 0) + (colMatches > 0 ? 1 : 0);
        int nearestCount = _stackCount;
        int newCount = _newCount;
        for (int i = 0; i < nearestCount; i++)
            _stackWeight[i] += RefCatLevel;

        if (_header.UseRefFrameMvs)
            AddEarlierMotion(block, bw, bh);

        ScanBlock(block, -1, -1, ref rowMatches);
        for (int idx = 2; idx <= MvrefRowCols; idx++)
        {
            int rowOffset = -(idx << 1) + 1 + rowAdjust;
            int colOffset = -(idx << 1) + 1 + colAdjust;
            if (Math.Abs(rowOffset) <= Math.Abs(maxRowOffset) && Math.Abs(rowOffset) > processedRows)
                ScanRow(block, rowOffset, maxRowOffset, ref processedRows, ref rowMatches);
            if (Math.Abs(colOffset) <= Math.Abs(maxColOffset) && Math.Abs(colOffset) > processedCols)
                ScanColumn(block, colOffset, maxColOffset, ref processedCols, ref colMatches);
        }

        int matches = (rowMatches > 0 ? 1 : 0) + (colMatches > 0 ? 1 : 0);
        _modeContext |= nearestMatches switch
        {
            0 => (matches > 0 ? 1 : 0) | (matches << RefContext),
            1 => (newCount > 0 ? 2 : 3) | ((2 + matches) << RefContext),
            _ => (newCount > 0 ? 4 : 5) | (5 << RefContext),
        };

        SortByWeight(0, nearestCount);
        SortByWeight(nearestCount, _stackCount);

        if (block.Ref0 > 0 && _stackCount < MaxMvRefCandidates)
        {
            int units = Math.Min(Math.Min(Math.Min(bw, 16), _miCols - c), Math.Min(Math.Min(bh, 16), _miRows - r));
            if (block.IsCompound)
                ExtendCompound(block, units, maxRowOffset != 0, maxColOffset != 0);
            else
                ExtendSingle(block, units, maxRowOffset != 0, maxColOffset != 0);
        }

        // clamp_mv_ref against the block's distances to the frame's edges (xd->mb_to_*_edge), in 1/8 units.
        int left = -(c * 4 * 8) - bw * 4 * 8 - MvBorder;
        int right = (_miCols - bw - c) * 4 * 8 + bw * 4 * 8 + MvBorder;
        int top = -(r * 4 * 8) - bh * 4 * 8 - MvBorder;
        int bottom = (_miRows - bh - r) * 4 * 8 + bh * 4 * 8 + MvBorder;
        for (int i = 0; i < _stackCount; i++)
        {
            _stack[i] = Clamp(_stack[i]);
            _stackSecond[i] = Clamp(_stackSecond[i]);
        }

        MotionVector Clamp(MotionVector v) => new((short)Math.Clamp(v.Row, top, bottom), (short)Math.Clamp(v.Col, left, right));
    }

    // gm_get_motion_vector.
    private MotionVector GlobalVector(BlockInfo block, int reference)
    {
        WarpModel model = _header.GlobalMotion[reference - 1];
        ReadOnlySpan<int> matrix = model.Matrix;
        int row;
        int col;
        if (model.Type == WarpType.Identity)
            return default;
        if (model.Type == WarpType.Translation)
        {
            row = matrix[0] >> (WarpModel.Precision - 3);
            col = matrix[1] >> (WarpModel.Precision - 3);
        }
        else
        {
            const int One = 1 << WarpModel.Precision;
            int x = block.MiCol * 4 + BlockSizes.Width(block.Mode.Size) / 2 - 1;
            int y = block.MiRow * 4 + BlockSizes.Height(block.Mode.Size) / 2 - 1;
            col = Round((matrix[2] - One) * x + matrix[3] * y + matrix[0]);
            row = Round(matrix[4] * x + (matrix[5] - One) * y + matrix[1]);
        }

        var vector = new MotionVector((short)row, (short)col);
        return _header.ForceIntegerMv ? LowerPrecision(vector) : vector;

        int Round(int value)
        {
            int shift = WarpModel.Precision - (_header.AllowHighPrecisionMv ? 3 : 2);
            int rounded = (Math.Abs(value) + (1 << (shift - 1))) >> shift;
            return (value < 0 ? -rounded : rounded) * (_header.AllowHighPrecisionMv ? 1 : 2);
        }
    }

    // lower_mv_precision: whole samples where the frame has only those, else a quarter unless it has eighths.
    internal MotionVector LowerPrecision(MotionVector v)
    {
        if (_header.ForceIntegerMv)
            return new MotionVector(Whole(v.Row), Whole(v.Col));
        return _header.AllowHighPrecisionMv ? v : new MotionVector(Quarter(v.Row), Quarter(v.Col));

        static short Whole(int value)
        {
            int rest = value % 8;
            value -= rest;
            if (Math.Abs(rest) > 4)
                value += rest > 0 ? 8 : -8;
            return (short)value;
        }

        static short Quarter(int value) => (short)((value & 1) != 0 ? value + (value > 0 ? -1 : 1) : value);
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
                    (_stack[i - 1], _stack[i]) = (_stack[i], _stack[i - 1]);
                    (_stackSecond[i - 1], _stackSecond[i]) = (_stackSecond[i], _stackSecond[i - 1]);
                    (_stackWeight[i - 1], _stackWeight[i]) = (_stackWeight[i], _stackWeight[i - 1]);
                    last = i;
                }
            }

            length = last;
        }
    }

    // add_ref_mv_candidate.
    private void AddCandidate(BlockInfo block, BlockInfo candidate, int weight, ref int matches)
    {
        if (!candidate.IsInter)
            return;
        bool isGlobal =
            candidate.InterMode is InterMode.Global or InterMode.GlobalGlobal
            && Math.Min(BlockSizes.MiWidth(candidate.Mode.Size), BlockSizes.MiHeight(candidate.Mode.Size)) >= 2;
        if (block.IsCompound)
        {
            if (candidate.Ref0 != block.Ref0 || candidate.Ref1 != block.Ref1)
                return;
            Push(
                isGlobal && IsWarped(block.Ref0) ? _global : candidate.Mv0,
                isGlobal && IsWarped(block.Ref1) ? _globalSecond : candidate.Mv1,
                weight
            );
            Count(ref matches);
            return;
        }

        isGlobal = isGlobal && IsWarped(block.Ref0);
        if (candidate.Ref0 == block.Ref0)
        {
            Push(isGlobal ? _global : candidate.Mv0, default, weight);
            Count(ref matches);
        }

        if (candidate.Ref1 == block.Ref0)
        {
            Push(isGlobal ? _global : candidate.Mv1, default, weight);
            Count(ref matches);
        }

        void Count(ref int matches)
        {
            matches++;
            if (candidate.InterMode is InterMode.New or >= InterMode.NearestNew and not InterMode.GlobalGlobal)
                _newCount++;
        }
    }

    private bool IsWarped(int reference) => reference > 0 && _header.GlobalMotion[reference - 1].Type > WarpType.Translation;

    // An entry of the stack, or weight for an equal one.
    private void Push(MotionVector first, MotionVector second, int weight)
    {
        for (int i = 0; i < _stackCount; i++)
        {
            if (_stack[i] == first && _stackSecond[i] == second)
            {
                _stackWeight[i] += weight;
                return;
            }
        }

        if (_stackCount == MaxRefMvStack)
            return;
        _stack[_stackCount] = first;
        _stackSecond[_stackCount] = second;
        _stackWeight[_stackCount++] = weight;
    }

    // scan_row_mbmi: the row rowOffset above the block, across its width (at most 64 samples).
    private void ScanRow(BlockInfo block, int rowOffset, int maxRowOffset, ref int processedRows, ref int matches)
    {
        int c = block.MiCol;
        int bw = BlockSizes.MiWidth(block.Mode.Size);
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
            BlockInfo candidate = _grid[(block.MiRow + rowOffset) * _miCols + c + colOffset + i]!;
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

            AddCandidate(block, candidate, length * weight, ref matches);
            i += length;
        }
    }

    // scan_col_mbmi: the column colOffset left of the block, down its height (at most 64 samples).
    private void ScanColumn(BlockInfo block, int colOffset, int maxColOffset, ref int processedCols, ref int matches)
    {
        int r = block.MiRow;
        int bh = BlockSizes.MiHeight(block.Mode.Size);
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
            BlockInfo candidate = _grid[(r + rowOffset + i) * _miCols + block.MiCol + colOffset]!;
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

            AddCandidate(block, candidate, length * weight, ref matches);
            i += length;
        }
    }

    // scan_blk_mbmi: the single 4x4 unit at the offsets, where it lies in the tile.
    private void ScanBlock(BlockInfo block, int rowOffset, int colOffset, ref int matches)
    {
        int row = block.MiRow + rowOffset;
        int col = block.MiCol + colOffset;
        if (IsInTile(row, col))
            AddCandidate(block, _grid[row * _miCols + col]!, 4, ref matches);
    }

    private bool IsInTile(int row, int col) => row >= _tileRow && col >= _tileCol && row < _tileRowEnd && col < _tileColEnd;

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

    // The motion that earlier frames have where the block is and right below it.
    private void AddEarlierMotion(BlockInfo block, int bw, int bh)
    {
        int stepRows = bh >= 16 ? 4 : 2;
        int stepCols = bw >= 16 ? 4 : 2;
        bool isKnown = false;
        for (int row = 0; row < Math.Min(bh, 16); row += stepRows)
        {
            for (int col = 0; col < Math.Min(bw, 16); col += stepCols)
            {
                bool added = AddEarlierMotionAt(block, row, col);
                if (row == 0 && col == 0)
                    isKnown = added;
            }
        }

        if (!isKnown)
            _modeContext |= 1 << GlobalContext;
        if (bh is < 2 or >= 16 || bw is < 2 or >= 16)
            return;
        AddBelow(bh, -2);
        AddBelow(bh, bw);
        AddBelow(bh - 2, bw);

        // check_sb_border: only within the square of 64 samples.
        void AddBelow(int row, int col)
        {
            int atRow = (block.MiRow & 15) + row;
            int atCol = (block.MiCol & 15) + col;
            if (atRow < 16 && atCol is >= 0 and < 16)
                AddEarlierMotionAt(block, row, col);
        }
    }

    // add_tpl_ref_mv.
    private bool AddEarlierMotionAt(BlockInfo block, int row, int col)
    {
        int atRow = block.MiRow | 1;
        int atCol = block.MiCol | 1;
        atRow += row;
        atCol += col;
        if (!IsInTile(atRow, atCol))
            return false;
        ProjectedMotion motion = _references!.Motion!;
        int at = (atRow >> 1) * (_miCols >> 1) + (atCol >> 1);
        int distance = motion.Distances[at];
        if (distance == 0)
            return false;
        MotionVector from = motion.Vectors[at];
        MotionVector first = LowerPrecision(MotionField.Project(from, DistanceTo(block.Ref0), distance));
        MotionVector second = default;
        if (block.IsCompound)
            second = LowerPrecision(MotionField.Project(from, DistanceTo(block.Ref1), distance));
        if (row == 0 && col == 0 && (IsFar(first, _global) || IsFar(second, _globalSecond)))
            _modeContext |= 1 << GlobalContext;
        Push(first, second, 2);
        return true;

        static bool IsFar(MotionVector a, MotionVector b) => Math.Abs(a.Row - b.Row) >= 16 || Math.Abs(a.Col - b.Col) >= 16;
    }

    // How far the frame is behind a reference in order of showing.
    private int DistanceTo(int reference) =>
        FrameHeaderReader.OrderDistance(_sequence, _header.OrderHint, _header.ReferenceOrderHints[reference - 1]);

    // process_single_ref_mv_candidate over the blocks above and to the left: vectors to other references, turned round
    // where those lie on the other side of the frame.
    private void ExtendSingle(BlockInfo block, int units, bool hasAbove, bool hasLeft)
    {
        for (int i = 0; hasAbove && i < units && _stackCount < MaxMvRefCandidates; )
        {
            BlockInfo candidate = _grid[(block.MiRow - 1) * _miCols + block.MiCol + i]!;
            Add(candidate);
            i += BlockSizes.MiWidth(candidate.Mode.Size);
        }

        for (int i = 0; hasLeft && i < units && _stackCount < MaxMvRefCandidates; )
        {
            BlockInfo candidate = _grid[(block.MiRow + i) * _miCols + block.MiCol - 1]!;
            Add(candidate);
            i += BlockSizes.MiHeight(candidate.Mode.Size);
        }

        void Add(BlockInfo candidate)
        {
            if (candidate.Ref0 > 0)
                PushOther(Toward(block.Ref0, candidate.Ref0, candidate.Mv0));
            if (candidate.Ref1 > 0)
                PushOther(Toward(block.Ref0, candidate.Ref1, candidate.Mv1));
        }

        void PushOther(MotionVector vector)
        {
            for (int i = 0; i < _stackCount; i++)
            {
                if (_stack[i] == vector)
                    return;
            }

            _stack[_stackCount] = vector;
            _stackSecond[_stackCount] = default;
            _stackWeight[_stackCount++] = 2;
        }
    }

    private MotionVector Toward(int reference, int from, MotionVector vector) =>
        IsLater(reference) == IsLater(from) ? vector : new((short)-vector.Row, (short)-vector.Col);

    // ref_frame_sign_bias. Half of all order hints away the distance is negative both ways, so its order matters.
    private bool IsLater(int reference) =>
        FrameHeaderReader.OrderDistance(_sequence, _header.ReferenceOrderHints[reference - 1], _header.OrderHint) > 0;

    // process_compound_ref_mv_candidate and the pairs made of what it finds: for each reference first vectors to it,
    // then to others, then the global one.
    private void ExtendCompound(BlockInfo block, int units, bool hasAbove, bool hasLeft)
    {
        Span<MotionVector> same = stackalloc MotionVector[4];
        Span<MotionVector> other = stackalloc MotionVector[4];
        Span<int> sameCount = [0, 0];
        Span<int> otherCount = [0, 0];
        for (int i = 0; hasAbove && i < units; )
        {
            BlockInfo candidate = _grid[(block.MiRow - 1) * _miCols + block.MiCol + i]!;
            Collect(candidate.Ref0, candidate.Mv0, same, other, sameCount, otherCount);
            Collect(candidate.Ref1, candidate.Mv1, same, other, sameCount, otherCount);
            i += BlockSizes.MiWidth(candidate.Mode.Size);
        }

        for (int i = 0; hasLeft && i < units; )
        {
            BlockInfo candidate = _grid[(block.MiRow + i) * _miCols + block.MiCol - 1]!;
            Collect(candidate.Ref0, candidate.Mv0, same, other, sameCount, otherCount);
            Collect(candidate.Ref1, candidate.Mv1, same, other, sameCount, otherCount);
            i += BlockSizes.MiHeight(candidate.Mode.Size);
        }

        Span<MotionVector> pairs = stackalloc MotionVector[4];
        for (int which = 0; which < 2; which++)
        {
            int n = 0;
            for (int i = 0; i < sameCount[which]; i++)
                pairs[2 * n++ + which] = same[2 * i + which];
            for (int i = 0; i < otherCount[which] && n < 2; i++)
                pairs[2 * n++ + which] = other[2 * i + which];
            while (n < 2)
                pairs[2 * n++ + which] = which == 0 ? _global : _globalSecond;
        }

        if (_stackCount == 1)
        {
            int take = pairs[0] == _stack[0] && pairs[1] == _stackSecond[0] ? 2 : 0;
            Append(pairs[take], pairs[take + 1]);
            return;
        }

        Append(pairs[0], pairs[1]);
        Append(pairs[2], pairs[3]);

        void Append(MotionVector first, MotionVector second)
        {
            _stack[_stackCount] = first;
            _stackSecond[_stackCount] = second;
            _stackWeight[_stackCount++] = 2;
        }

        void Collect(
            int from,
            MotionVector vector,
            Span<MotionVector> same,
            Span<MotionVector> other,
            Span<int> sameCount,
            Span<int> otherCount
        )
        {
            for (int which = 0; which < 2; which++)
            {
                int reference = which == 0 ? block.Ref0 : block.Ref1;
                if (from == reference && sameCount[which] < 2)
                    same[2 * sameCount[which]++ + which] = vector;
                else if (from > 0 && otherCount[which] < 2)
                    other[2 * otherCount[which]++ + which] = Toward(reference, from, vector);
            }
        }
    }
}
