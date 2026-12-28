using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <content>Tells from where the parts of a macroblock come (ITU-T H.264, 7.3.5.1, 7.3.5.2 and 8.4.1).</content>
internal sealed partial class H264SliceDecoder
{
    // The motion of the macroblock with a row above it and a column on each side of it.
    private const int CacheRow = 8;
    private const int CacheStart = CacheRow + 1;
    private const int CacheSize = 5 * CacheRow;

    // What is not decoded yet, or not in the slice; NotThere (-1) is what is there and comes from no picture.
    private const int Unknown = -2;

    private readonly sbyte[][] _indexes = [new sbyte[CacheSize], new sbyte[CacheSize]];
    private readonly Vector[][] _vectors = [new Vector[CacheSize], new Vector[CacheSize]];
    private readonly ushort[][] _differences = [new ushort[CacheSize], new ushort[CacheSize]];

    // Whether a block tells a reference other than the first.
    private readonly bool[][] _told = [new bool[CacheSize], new bool[CacheSize]];

    // In pairs, what is at the corner of a row is not always above what is to its left.
    private readonly sbyte[][] _cornerIndexes = [new sbyte[4], new sbyte[4]];
    private readonly Vector[][] _cornerVectors = [new Vector[4], new Vector[4]];

    private readonly int[] _partKinds = new int[4];

    // Which lists each quarter uses, as bits, and how it is divided: whole, in rows, in columns, or both.
    private readonly int[] _partLists = new int[4];
    private readonly int[] _partShapes = new int[4];

    // Of whole macroblocks the kinds from 4 on: the lists of the first part, and of the second above two bits (table 7-14).
    private static ReadOnlySpan<byte> ListsOfHalves => [0b0101, 0b1010, 0b1001, 0b0110, 0b1101, 0b1110, 0b0111, 0b1011, 0b1111];

    private static ReadOnlySpan<byte> ListsOfParts => [0, 1, 2, 3, 1, 1, 2, 2, 3, 3, 1, 2, 3];

    private static ReadOnlySpan<byte> ShapesOfParts => [0, 0, 0, 0, 1, 2, 1, 2, 1, 2, 3, 3, 3];

    private int Lists => _slice.Kind == H264SliceKind.B ? 2 : 1;

    private void ForgetReferences()
    {
        for (int list = 0; list < 2; list++)
        {
            _motion.Indexes[list].AsSpan(_block * 4, 4).Fill(NotThere);
            _motion.Pictures[list].AsSpan(_block * 4, 4).Fill(NotThere);
        }
    }

    private void ForgetMotion()
    {
        ForgetReferences();
        _picture.Directs[_block] = 0;
        for (int list = 0; list < Lists; list++)
            _picture.Differences[list].AsSpan(_block * 16, 16).Clear();
    }

    private void LoadMotion()
    {
        for (int list = 0; list < Lists; list++)
        {
            for (int y = 0; y < 4; y++)
            {
                int row = CacheStart + y * CacheRow;
                _indexes[list].AsSpan(row, 5).Fill(Unknown);
                _differences[list].AsSpan(row, 4).Clear();
                _told[list].AsSpan(row, 4).Clear();
                Load(list, row - 1, _leftBlocks[y]);
                if (_isAdaptive)
                {
                    (_cornerIndexes[list][y], _cornerVectors[list][y]) = MotionOf(list, _cornerBlocks[y]);
                }
            }

            Load(list, CacheStart - CacheRow - 1, _cornerBlocks[0]);
            for (int x = 0; x < 4; x++)
                Load(list, CacheStart - CacheRow + x, _above < 0 ? NotThere : _above * 16 + 12 + x);
            Load(list, CacheStart - CacheRow + 4, _aboveRight < 0 ? NotThere : _aboveRight * 16 + 12);
        }
    }

    private void Load(int list, int at, int block)
    {
        (_indexes[list][at], _vectors[list][at]) = MotionOf(list, block);
        if (!_isArithmetic)
            return;
        if (block < 0)
        {
            (_differences[list][at], _told[list][at]) = (0, false);
            return;
        }

        int from = block >> 4,
            quarter = QuarterOf(block);
        _told[list][at] = _indexes[list][at] > 0 && (_picture.Directs[from] >> quarter & 1) == 0;
        int difference = _picture.Differences[list][block];
        if (_isAdaptive && IsOfField(from) != _isField)
        {
            int down = difference >> 8;
            difference = difference & 0xFF | (_isField ? down >> 1 : Math.Min(down * 2, 255)) << 8;
        }

        _differences[list][at] = (ushort)difference;
    }

    private static int QuarterOf(int block) => (block >> 3 & 1) * 2 + (block >> 1 & 1);

    // In the units of the macroblock: fields have twice as many references, and vectors half as long.
    private (sbyte Index, Vector Vector) MotionOf(int list, int block)
    {
        if (block < 0)
            return (Unknown, default);
        int from = block >> 4;
        sbyte index = _motion.Indexes[list][from * 4 + QuarterOf(block)];
        if (index < 0)
            return (NotThere, default);
        Vector vector = _motion.Vectors[list][block];
        if (!_isAdaptive || IsOfField(from) == _isField)
            return (index, vector);
        return _isField
            ? ((sbyte)(index << 1), vector with { Y = (short)(vector.Y / 2) })
            : ((sbyte)(index >> 1), vector with { Y = (short)(vector.Y * 2) });
    }

    // Writes the motion of a part, whose size is told in blocks.
    private void Place(int list, int at, int width, int height, int index, Vector vector)
    {
        for (int y = 0; y < height; y++, at += CacheRow)
        {
            _indexes[list].AsSpan(at, width).Fill((sbyte)index);
            _vectors[list].AsSpan(at, width).Fill(vector);
        }
    }

    private void KeepMotion()
    {
        for (int list = 0; list < 2; list++)
        {
            if (list >= Lists)
            {
                _motion.Indexes[list].AsSpan(_block * 4, 4).Fill(NotThere);
                _motion.Pictures[list].AsSpan(_block * 4, 4).Fill(NotThere);
                continue;
            }

            for (int quarter = 0; quarter < 4; quarter++)
            {
                int index = _indexes[list][CacheStart + (quarter >> 1) * 2 * CacheRow + (quarter & 1) * 2];
                _motion.Indexes[list][_block * 4 + quarter] = (sbyte)index;
                _motion.Pictures[list][_block * 4 + quarter] = index < 0 ? NotThere : ReferenceOf(list, index).Id;
            }

            for (int y = 0; y < 4; y++)
            {
                int from = CacheStart + y * CacheRow,
                    to = _block * 16 + y * 4;
                _vectors[list].AsSpan(from, 4).CopyTo(_motion.Vectors[list].AsSpan(to));
                if (_isArithmetic)
                    _differences[list].AsSpan(from, 4).CopyTo(_picture.Differences[list].AsSpan(to));
            }
        }
    }

    // What the block above and to the right of a part has, or else the one above and to the left (8.4.1.3.2).
    private (int Index, Vector Vector) Diagonal(int list, int at, int width)
    {
        int right = at - CacheRow + width,
            index = _indexes[list][right];
        if (index != Unknown)
            return (index, _vectors[list][right]);
        int x = at % CacheRow - 1,
            y = at / CacheRow - 1;
        return _isAdaptive && x == 0 && y > 0
            ? (_cornerIndexes[list][y], _cornerVectors[list][y])
            : (_indexes[list][at - CacheRow - 1], _vectors[list][at - CacheRow - 1]);
    }

    private Vector Expect(int list, int at, int width, int index)
    {
        sbyte[] indexes = _indexes[list];
        Vector[] vectors = _vectors[list];
        int left = indexes[at - 1],
            above = indexes[at - CacheRow];
        (int corner, Vector ofCorner) = Diagonal(list, at, width);
        Vector ofLeft = vectors[at - 1],
            ofAbove = vectors[at - CacheRow];
        // Where only the left one is there, it stands for all.
        if (above == Unknown && corner == Unknown && left != Unknown)
            return ofLeft;
        int same = (left == index ? 1 : 0) + (above == index ? 1 : 0) + (corner == index ? 1 : 0);
        if (same == 1)
        {
            return left == index ? ofLeft
                : above == index ? ofAbove
                : ofCorner;
        }

        return new Vector(Middle(ofLeft.X, ofAbove.X, ofCorner.X), Middle(ofLeft.Y, ofAbove.Y, ofCorner.Y));

        static short Middle(short a, short b, short c) => Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
    }

    // Halves look first at the one beside them that they are most likely to move with (8.4.1.3).
    private Vector ExpectOfHalf(int list, int at, bool isRow, bool isSecond, int index)
    {
        if (isRow)
        {
            int beside = isSecond ? at - 1 : at - CacheRow;
            return _indexes[list][beside] == index ? _vectors[list][beside] : Expect(list, at, 4, index);
        }

        if (!isSecond)
            return _indexes[list][at - 1] == index ? _vectors[list][at - 1] : Expect(list, at, 2, index);
        (int corner, Vector ofCorner) = Diagonal(list, at, 2);
        return corner == index ? ofCorner : Expect(list, at, 2, index);
    }

    private void PredictSkipped()
    {
        int left = _indexes[0][CacheStart - 1],
            above = _indexes[0][CacheStart - CacheRow];
        bool isStill =
            left == Unknown
            || above == Unknown
            || (left == 0 && _vectors[0][CacheStart - 1].IsZero)
            || (above == 0 && _vectors[0][CacheStart - CacheRow].IsZero);
        Place(0, CacheStart, 4, 4, 0, isStill ? default : Expect(0, CacheStart, 4, 0));
        _picture.Directs[_block] = 0;
    }

    private void ReadMotion(int kind, out bool isWithoutSmall)
    {
        bool isB = _slice.Kind == H264SliceKind.B;
        LoadMotion();
        isWithoutSmall = true;
        Keep(isB && kind == 0 ? H264BlockKind.Direct : H264BlockKind.None);
        _picture.Directs[_block] = 0;
        if (isB && kind == 0)
        {
            isWithoutSmall = _picture.Sequence.HasCoarseDirect;
            _picture.Directs[_block] = 15;
            PredictDirect(15);
        }
        else if (kind >= (isB ? 22 : 3))
            ReadQuarters(isFirstOnly: !isB && kind == 4, out isWithoutSmall);
        else
            ReadHalves(kind, isB);
        KeepMotion();
    }

    private void ReadHalves(int kind, bool isB)
    {
        // 0 is a whole macroblock, 1 is divided in rows and 2 in columns.
        int shape,
            lists;
        if (!isB)
            (shape, lists) = (kind, 0b0101);
        else if (kind < 4)
            (shape, lists) = (0, kind);
        else
            (shape, lists) = (kind % 2 == 0 ? 1 : 2, ListsOfHalves[(kind - 4) / 2]);
        int parts = shape == 0 ? 1 : 2,
            width = shape == 2 ? 2 : 4,
            height = shape == 1 ? 2 : 4;
        Span<int> indexes = stackalloc int[4];
        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < parts; part++)
            {
                int at = AtOf(part),
                    index = (lists >> part * 2 + list & 1) != 0 ? ReadReference(list, at) : NotThere;
                indexes[list * 2 + part] = index;
                Tell(list, at, width, height, index);
            }
        }

        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < parts; part++)
            {
                int at = AtOf(part),
                    index = indexes[list * 2 + part];
                Vector vector = default;
                if (index >= 0)
                {
                    Vector expected =
                        shape == 0 ? Expect(list, at, 4, index) : ExpectOfHalf(list, at, shape == 1, part == 1, index);
                    vector = ReadVector(list, at, width, height, expected);
                }

                Place(list, at, width, height, index, vector);
            }
        }

        int AtOf(int part) =>
            CacheStart
            + (
                part == 0 ? 0
                : shape == 1 ? 2 * CacheRow
                : 2
            );
    }

    private void Tell(int list, int at, int width, int height, int index)
    {
        if (!_isArithmetic)
            return;
        for (int y = 0; y < height; y++)
            _told[list].AsSpan(at + y * CacheRow, width).Fill(index > 0);
    }

    private void ReadQuarters(bool isFirstOnly, out bool isWithoutSmall)
    {
        bool isB = _slice.Kind == H264SliceKind.B;
        isWithoutSmall = true;
        int directs = 0;
        for (int part = 0; part < 4; part++)
        {
            int kind = _isArithmetic ? ReadPartKindArithmetic() : _bits.ReadUnsigned(isB ? 12 : 3);
            _partKinds[part] = kind;
            _partLists[part] = isB ? ListsOfParts[kind] : 1;
            _partShapes[part] = isB ? ShapesOfParts[kind] : kind;
            bool isDirect = isB && kind == 0;
            if (isDirect)
                directs |= 1 << part;
            isWithoutSmall &= isDirect ? _picture.Sequence.HasCoarseDirect : _partShapes[part] == 0;
        }

        if (directs != 0)
        {
            _picture.Directs[_block] = (byte)directs;
            CountDirect(directs);
        }

        Span<int> indexes = stackalloc int[8];
        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < 4; part++)
            {
                int at = AtOf(part),
                    index = (_partLists[part] >> list & 1) == 0 ? NotThere
                    : isFirstOnly ? 0
                    : ReadReference(list, at);
                indexes[list * 4 + part] = index;
                Tell(list, at, 2, 2, index);
            }
        }

        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < 4; part++)
            {
                if ((directs >> part & 1) != 0)
                    PlaceDirect(list, part);
                else
                    ReadQuarter(list, AtOf(part), _partShapes[part], indexes[list * 4 + part]);
            }
        }

        static int AtOf(int part) => CacheStart + (part >> 1) * 2 * CacheRow + (part & 1) * 2;
    }

    private void ReadQuarter(int list, int at, int shape, int index)
    {
        if (index < 0)
        {
            Place(list, at, 2, 2, NotThere, default);
            return;
        }

        int width = shape is 0 or 1 ? 2 : 1,
            height = shape is 0 or 2 ? 2 : 1;
        for (int y = 0; y < 2; y += height)
        {
            for (int x = 0; x < 2; x += width)
            {
                int own = at + y * CacheRow + x;
                Vector vector = ReadVector(list, own, width, height, Expect(list, own, width, index));
                Place(list, own, width, height, index, vector);
            }
        }
    }

    private int ReadReference(int list, int at)
    {
        int count = _slice.References[list] << (_isAdaptive && _isField ? 1 : 0);
        if (count == 1)
            return 0;
        int index =
            _isArithmetic ? ReadReferenceArithmetic(list, at)
            : count == 2 ? 1 - (int)_bits.Read(1)
            : _bits.ReadUnsigned(count - 1);
        return index < count
            ? index
            : throw new MalformedFileException("A macroblock of H.264 names a reference that cannot be.");
    }

    private Vector ReadVector(int list, int at, int width, int height, Vector expected)
    {
        int across,
            down;
        if (_isArithmetic)
        {
            const int Most = 255;
            ushort[] differences = _differences[list];
            int left = differences[at - 1],
                above = differences[at - CacheRow];
            across = ReadDifferenceArithmetic(40, (left & 0xFF) + (above & 0xFF));
            down = ReadDifferenceArithmetic(47, (left >> 8) + (above >> 8));
            ushort kept = (ushort)(Math.Min(Math.Abs(across), Most) | Math.Min(Math.Abs(down), Most) << 8);
            for (int y = 0; y < height; y++)
                differences.AsSpan(at + y * CacheRow, width).Fill(kept);
        }
        else
            (across, down) = (_bits.ReadSigned(), _bits.ReadSigned());

        return new Vector((short)(expected.X + across), (short)(expected.Y + down));
    }
}
