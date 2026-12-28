namespace Darkraise.Video.H264;

/// <summary>Smooths the edges of the macroblocks of a decoded picture (ITU-T H.264, 8.7). Each thread has one.</summary>
internal sealed class H264Smoother(H264Picture picture)
{
    private const int NotThere = -1;
    private const int Strongest = H264EdgeFilter.Strongest;

    private readonly H264Sequence _sequence = picture.Sequence;
    private readonly int _columns = picture.Columns;

    // How strongly each row or column of samples of an edge is smoothed; 0 for not at all.
    private readonly byte[] _strengths = new byte[16];
    private H264Motion _motion = null!;
    private ushort[][] _planes = [];
    private (int Width, int Height)[] _sizes = [];
    private H264Slice _slice = null!;
    private int _block;

    internal void Begin()
    {
        _motion = picture.Frame.Motion;
        (_planes, _sizes) = (picture.Frame.Samples!.Planes, picture.Frame.Samples.Sizes);
    }

    /// <summary>Smooths some macroblocks of a row; those of fields count in each field, and pairs as one.</summary>
    internal void SmoothRow(int row, int from, int to)
    {
        bool isAdaptive = _sequence.IsAdaptive && picture.Fields == H264Frame.Both;
        if (isAdaptive || picture.Fields != H264Frame.Both)
            row = row * 2 + (picture.Fields == H264Frame.Bottom ? 1 : 0);
        for (int column = from; column < to; column++)
        {
            SmoothBlock(column, row, isAdaptive);
            if (isAdaptive)
                SmoothBlock(column, row + 1, isAdaptive);
        }
    }

    private bool IsOfField(int block) => (_motion.Kinds[block] & H264BlockKind.Field) != 0;

    private bool IsIntra(int block) => (_motion.Kinds[block] & H264BlockKind.Intra) != 0;

    private void SmoothBlock(int column, int row, bool isAdaptive)
    {
        _block = row * _columns + column;
        _slice = picture.Slices[picture.SliceOf[_block]];
        if (_slice.Smoothing == 1)
            return;
        bool isField = IsOfField(_block),
            isLarge = (_motion.Kinds[_block] & H264BlockKind.Large) != 0;
        if (column > 0 && MayCross(isAdaptive ? (row & ~1) * _columns + column - 1 : _block - 1))
        {
            if (isAdaptive && IsOfField(_block - 1) != isField)
                SmoothMixedLeft(column, row, isField);
            else
            {
                Compare(_block - 1, 3, 0, 4, isVertical: true, isOuter: true, isMixed: false, isField);
                Smooth(column, row, isField, 0, _block - 1, isVertical: true);
            }
        }

        for (int edge = 1; edge < 4; edge++)
            SmoothInner(column, row, isField, isLarge, edge, isVertical: true);

        int above = Above(row, isField, isAdaptive);
        if (above >= 0 && MayCross(above))
        {
            if (isAdaptive && !isField && (row & 1) == 0 && IsOfField(above))
                SmoothBelowFields(column, row, above);
            else
            {
                bool isMixed = isAdaptive && IsOfField(above) != isField;
                Compare(above, 12, 0, 1, isVertical: false, isOuter: true, isMixed, isField);
                Smooth(column, row, isField, 0, above, isVertical: false);
            }
        }

        for (int edge = 1; edge < 4; edge++)
            SmoothInner(column, row, isField, isLarge, edge, isVertical: false);
    }

    private bool MayCross(int other) => _slice.Smoothing != 2 || picture.SliceOf[other] == picture.SliceOf[_block];

    private int Above(int row, bool isField, bool isAdaptive)
    {
        if (!isAdaptive)
        {
            int block = _block - (isField ? 2 : 1) * _columns;
            return block < 0 ? NotThere : block;
        }

        if (!isField && (row & 1) != 0)
            return _block - _columns;
        int pair = _block - (row & 1) * _columns - 2 * _columns;
        if (pair < 0)
            return NotThere;
        return isField && (row & 1) == 0 && IsOfField(pair) ? pair : pair + _columns;
    }

    private void SmoothInner(int column, int row, bool isField, bool isLarge, int edge, bool isVertical)
    {
        // Colours of 4:2:2 have edges between rows where the brightness has none.
        bool isOfColorsOnly = isLarge && (edge & 1) != 0;
        if (isOfColorsOnly && (isVertical || _sequence.Chroma != 2))
            return;
        if (isVertical)
            Compare(_block, edge - 1, edge, 4, isVertical, isOuter: false, isMixed: false, isField);
        else
            Compare(_block, (edge - 1) * 4, edge * 4, 1, isVertical, isOuter: false, isMixed: false, isField);
        Smooth(column, row, isField, edge, _block, isVertical, isOfColorsOnly);
    }

    // Tells the strength for each of four blocks along an edge (8.7.2.1).
    private void Compare(
        int other,
        int otherPlace,
        int place,
        int along,
        bool isVertical,
        bool isOuter,
        bool isMixed,
        bool isField
    )
    {
        if (IsIntra(_block) || IsIntra(other))
        {
            _strengths.AsSpan().Fill((byte)(isOuter && (isVertical || (!isField && !isMixed)) ? Strongest : 3));
            return;
        }

        for (int i = 0; i < 4; i++, otherPlace += along, place += along)
        {
            int strength =
                (picture.Filled[_block] >> place & 1) != 0 || (picture.Filled[other] >> otherPlace & 1) != 0 ? 2
                : isMixed || Differs(other, otherPlace, place, isField ? 2 : 4) ? 1
                : 0;
            _strengths.AsSpan(i * 4, 4).Fill((byte)strength);
        }
    }

    // Whether two blocks come from other pictures, or from places that lie apart.
    private bool Differs(int other, int otherPlace, int place, int mostDown)
    {
        int quarter = _block * 4 + (place >> 3) * 2 + (place >> 1 & 1),
            otherQuarter = other * 4 + (otherPlace >> 3) * 2 + (otherPlace >> 1 & 1),
            p0 = _motion.Pictures[0][otherQuarter],
            p1 = _motion.Pictures[1][otherQuarter],
            q0 = _motion.Pictures[0][quarter],
            q1 = _motion.Pictures[1][quarter];
        bool isSame = p0 == q0 && p1 == q1,
            isCrossed = p0 == q1 && p1 == q0;
        if (!isSame && !isCrossed)
            return true;
        int from = other * 16 + otherPlace,
            to = _block * 16 + place;
        return !(isSame && IsNear(0, 0, p0) && IsNear(1, 1, p1)) && !(isCrossed && IsNear(0, 1, p0) && IsNear(1, 0, p1));

        bool IsNear(int list, int otherList, int used)
        {
            if (used < 0)
                return true;
            Vector a = _motion.Vectors[list][from],
                b = _motion.Vectors[otherList][to];
            return Math.Abs(a.X - b.X) < 4 && Math.Abs(a.Y - b.Y) < mostDown;
        }
    }

    // The rows of a macroblock of a frame lie beside both fields, and the other way round.
    private void SmoothMixedLeft(int column, int row, bool isField)
    {
        int pair = (row & ~1) * _columns + column - 1,
            parity = row & 1;
        Span<int> others = stackalloc int[16];
        for (int y = 0; y < 16; y++)
        {
            int inPair = isField ? 2 * y + parity : parity * 16 + y,
                other = pair + (isField ? inPair >> 4 : inPair & 1) * _columns,
                otherRow = isField ? inPair & 15 : inPair >> 1;
            others[y] = other;
            _strengths[y] = (byte)(
                IsIntra(_block) || IsIntra(other) ? Strongest
                : (picture.Filled[_block] >> (y >> 2) * 4 & 1) != 0 || (picture.Filled[other] >> (otherRow >> 2) * 4 + 3 & 1) != 0
                    ? 2
                : 1
            );
        }

        for (int plane = 0; plane < _planes.Length; plane++)
        {
            (int start, int stride, int rows) = Locate(plane, column, row, isField);
            bool isSmall = plane > 0 && _sequence.Chroma != 3;
            for (int y = 0; y < rows; y++)
            {
                // Rows of colours lie beside the field that has their number too.
                int asked =
                    rows == 16 ? y
                    : isField ? y * 2
                    : (y >> 1) * 4 + (y & 1);
                if (_strengths[asked] != 0)
                    SmoothLines(plane, start + y * stride, 1, stride, _strengths.AsSpan(asked, 1), others[asked], isSmall);
            }
        }
    }

    // The two fields above a macroblock of a frame are smoothed one after the other, with its rows of the same number.
    private void SmoothBelowFields(int column, int row, int above)
    {
        int upper = above - _columns;
        Span<byte> strengths = stackalloc byte[16];
        for (int parity = 0; parity < 2; parity++)
        {
            int other = upper + parity * _columns;
            Compare(other, 12, 0, 1, isVertical: false, isOuter: true, isMixed: true, isField: false);
            for (int plane = 0; plane < _planes.Length; plane++)
            {
                (int start, int stride, _) = Locate(plane, column, row, isField: false);
                bool isSmall = plane > 0 && _sequence.Chroma != 3;
                int count = isSmall ? 8 : 16;
                Spread(strengths, count);
                SmoothLines(plane, start + parity * stride, stride * 2, 1, strengths[..count], other, isSmall);
            }
        }
    }

    private void Spread(Span<byte> strengths, int count)
    {
        for (int i = 0; i < count; i++)
            strengths[i] = _strengths[i * 16 / count];
    }

    private (int Start, int Stride, int Rows) Locate(int plane, int column, int row, bool isField)
    {
        bool isSmall = plane > 0 && _sequence.Chroma != 3;
        int width = isSmall ? 8 : 16,
            height = isSmall && _sequence.Chroma == 1 ? 8 : 16,
            stride = _sizes[plane].Width,
            line = isField ? (row & ~1) * height + (row & 1) : row * height;
        return (line * stride + column * width, isField ? stride * 2 : stride, height);
    }

    private void Smooth(int column, int row, bool isField, int edge, int other, bool isVertical, bool isOfColorsOnly = false)
    {
        if (!_strengths.AsSpan().ContainsAnyExcept((byte)0))
            return;
        Span<byte> strengths = stackalloc byte[16];
        for (int plane = isOfColorsOnly ? 1 : 0; plane < _planes.Length; plane++)
        {
            (int start, int stride, int rows) = Locate(plane, column, row, isField);
            bool isSmall = plane > 0 && _sequence.Chroma != 3;
            int columns = isSmall ? 8 : 16,
                length = isVertical ? columns : rows;
            // Where there are half as many samples, every other edge falls away.
            if (length == 8 && (edge & 1) != 0)
                continue;
            int at = edge * length / 4,
                count = isVertical ? rows : columns;
            Spread(strengths, count);
            if (isVertical)
                SmoothLines(plane, start + at, 1, stride, strengths[..count], other, isSmall);
            else
                SmoothLines(plane, start + at * stride, stride, 1, strengths[..count], other, isSmall);
        }
    }

    private int QuantizerOf(int block, int plane)
    {
        int quantizer = picture.Quantizers[block];
        return plane == 0
            ? quantizer
            : H264SliceDecoder.ColorQuantizer(quantizer, _slice.Set.ColorOffsets[plane - 1], 6 * (_sequence.Depth - 8));
    }

    // Smooths across an edge that begins at a sample; the next ones along it lie a step apart.
    private void SmoothLines(int plane, int at, int across, int along, ReadOnlySpan<byte> strengths, int other, bool isSmall)
    {
        int mean = QuantizerOf(_block, plane) + QuantizerOf(other, plane) + 1 >> 1,
            index = Math.Clamp(mean + _slice.AlphaOffset, 0, 51),
            scale = _sequence.Depth - 8,
            alpha = H264Tables.Alphas[index] << scale,
            beta = H264Tables.Betas[Math.Clamp(mean + _slice.BetaOffset, 0, 51)] << scale;
        if (alpha != 0 && beta != 0)
            H264EdgeFilter.Smooth(_planes[plane], at, across, along, strengths, new(index, alpha, beta, scale, isSmall));
    }
}
