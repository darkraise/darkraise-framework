using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <content>Reads from where the parts of a macroblock come (ITU-T H.264, 7.3.5.1 and 7.3.5.2).</content>
internal sealed partial class H264SliceDecoder
{
    private readonly int[] _partKinds = new int[4];

    // Which lists each quarter uses, as bits, and how it is divided: whole, in rows, in columns, or both.
    private readonly int[] _partLists = new int[4];
    private readonly int[] _partShapes = new int[4];

    // Of whole macroblocks the kinds from 4 on: the lists of the first part, and of the second above two bits (table 7-14).
    private static ReadOnlySpan<byte> ListsOfHalves => [0b0101, 0b1010, 0b1001, 0b0110, 0b1101, 0b1110, 0b0111, 0b1011, 0b1111];

    private static ReadOnlySpan<byte> ListsOfParts => [0, 1, 2, 3, 1, 1, 2, 2, 3, 3, 1, 2, 3];

    private static ReadOnlySpan<byte> ShapesOfParts => [0, 0, 0, 0, 1, 2, 1, 2, 1, 2, 3, 3, 3];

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
