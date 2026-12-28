namespace Darkraise.Video.H264;

/// <content>Finds what lies beside a macroblock (ITU-T H.264, 6.4.9 to 6.4.12).</content>
internal abstract partial class H264BlockMaker
{
    // Macroblocks: the one above, that to its right, and that to its left; -1 where there is none in the slice.
    private protected int _above;
    private int _aboveRight;

    // Blocks: 16 times the macroblock, four times the row, and the column. For each row of blocks the one to the left, and the
    // one at the corner above that.
    private readonly int[] _leftBlocks = new int[4];
    private readonly int[] _cornerBlocks = new int[4];

    /// <summary>The macroblock to the left of the first row.</summary>
    private int Left => _leftBlocks[0] < 0 ? NotThere : _leftBlocks[0] >> 4;

    private protected void Locate()
    {
        const int LastColumn = 3;
        if (_isAdaptive)
        {
            LocateInPairs();
            return;
        }

        int columns = _picture.Columns,
            above = _block - (_isField ? 2 * columns : columns),
            left = _column > 0 ? InSlice(_block - 1) : NotThere;
        _above = InSlice(above);
        _aboveRight = _column + 1 < columns ? InSlice(above + 1) : NotThere;
        int corner = _column > 0 ? InSlice(above - 1) : NotThere;
        for (int y = 0; y < 4; y++)
        {
            _leftBlocks[y] = left < 0 ? NotThere : left * 16 + y * 4 + LastColumn;
            _cornerBlocks[y] = _leftBlocks[y] - 4;
        }

        if (left < 0)
            _cornerBlocks.AsSpan().Fill(NotThere);
        _cornerBlocks[0] = corner < 0 ? NotThere : corner * 16 + 15;
    }

    private int InSlice(int block) => block >= 0 && _picture.SliceOf[block] == _number ? block : NotThere;

    private protected bool IsOfField(int block) => (_motion.Kinds[block] & H264BlockKind.Field) != 0;

    // Table 6-4. Pairs stand one above the other, and a pair of fields has that of the upper field first.
    private void LocateInPairs()
    {
        const int LastColumn = 3;
        int columns = _picture.Columns,
            upper = (_row & ~1) * columns + _column,
            pairAbove = InSlice(upper - 2 * columns),
            pairRight = _column + 1 < columns ? InSlice(upper - 2 * columns + 1) : NotThere,
            pairCorner = _column > 0 ? InSlice(upper - 2 * columns - 1) : NotThere,
            pairLeft = _column > 0 ? InSlice(upper - 1) : NotThere;
        bool isLower = (_row & 1) != 0;
        if (!_isField && isLower)
        {
            _above = upper;
            _aboveRight = NotThere;
        }
        else
        {
            _above = Beside(pairAbove);
            _aboveRight = Beside(pairRight);
        }

        if (pairLeft < 0)
        {
            _leftBlocks.AsSpan().Fill(NotThere);
            _cornerBlocks.AsSpan().Fill(NotThere);
        }
        else
        {
            bool isLeftOfField = IsOfField(pairLeft);
            for (int y = 0; y < 4; y++)
            {
                _leftBlocks[y] = LeftOf(y * 4, isLeftOfField, isLower, pairLeft);
                _cornerBlocks[y] = LeftOf(y * 4 - 1, isLeftOfField, isLower, pairLeft);
            }
        }

        if (_isField || !isLower)
        {
            int corner = Beside(pairCorner);
            _cornerBlocks[0] = corner < 0 ? NotThere : corner * 16 + 15;
        }

        // Above the upper field lies the upper field, when the pair there has fields, and else its lower macroblock.
        int Beside(int pair) =>
            pair < 0 ? NotThere
            : _isField && !isLower && IsOfField(pair) ? pair
            : pair + columns;

        // The block to the left of a row; the row above the first is asked only for the lower one of a pair of frames.
        int LeftOf(int y, bool isOfField, bool isLowerOne, int pair)
        {
            if (y < 0 && (_isField || !isLowerOne))
                return NotThere;
            if (isOfField == _isField)
                return y < 0
                    ? pair * 16 + 12 + LastColumn
                    : (isLowerOne ? pair + columns : pair) * 16 + (y >> 2) * 4 + LastColumn;
            int inPair = _isField ? 2 * y + (isLowerOne ? 1 : 0) : y + (isLowerOne ? 16 : 0),
                block = _isField ? pair + (inPair >> 4) * columns : pair + (inPair & 1) * columns,
                row = _isField ? inPair & 15 : inPair >> 1;
            return block * 16 + (row >> 2) * 4 + LastColumn;
        }
    }

    // A pair that is left out has fields when that to its left has, or else that above.
    private protected bool InferField()
    {
        (int left, int above) = PairsBeside();
        return left >= 0 ? IsOfField(left) : above >= 0 && IsOfField(above);
    }

    private protected (int Left, int Above) PairsBeside()
    {
        int upper = (_row & ~1) * _picture.Columns + _column;
        return (_column > 0 ? InSlice(upper - 1) : NotThere, InSlice(upper - 2 * _picture.Columns));
    }
}
