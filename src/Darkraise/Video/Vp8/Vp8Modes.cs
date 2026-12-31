using Darkraise.Imaging.Codecs.WebP;

namespace Darkraise.Video.Vp8;

/// <summary>How the blocks of a frame are made, as the first part of it tells (RFC 6386, 8, 10, 11 and 16).</summary>
internal sealed class Vp8Modes
{
    /// <summary>How many parts of 4 pixels a block has.</summary>
    internal const int Parts = 16;

    /// <summary>A block of 16 pixels that is made of parts, each with its own way.</summary>
    internal const byte InParts = 10;

    /// <summary>The ways of blocks that come from another picture.</summary>
    internal const byte Still = 1,
        Moved = 2,
        MovedInParts = 3;

    // How far a movement may point past the picture, in eighths of a pixel.
    private const int Margin = 16 * 8;

    private readonly int _columns;
    private readonly int _rows;
    private readonly int _stride;
    private readonly Block[] _blocks;
    private readonly Vector[] _vectors;
    private readonly byte[] _above;
    private readonly byte[] _left = new byte[4];

    internal Vp8Modes(int columns, int rows)
    {
        (_columns, _rows, _stride) = (columns, rows, columns + 1);
        // One row above and one column to the left, which stay empty.
        _blocks = new Block[(rows + 1) * _stride + 1];
        _vectors = new Vector[_blocks.Length * Parts];
        _above = new byte[4 * columns];
    }

    /// <summary>The ways of the parts of all blocks, in which the picture makes them of itself.</summary>
    internal byte[] PartModes { get; private set; } = [];

    /// <summary>The place of a block in the lists.</summary>
    internal int PlaceOf(int column, int row) => (row + 1) * _stride + column + 1;

    internal ref Block At(int place) => ref _blocks[place];

    /// <summary>The movements of the parts of a block, where they have their own.</summary>
    internal ReadOnlySpan<Vector> VectorsOf(int place) => _vectors.AsSpan(place * Parts, Parts);

    internal void Read(ref BoolReader source, Vp8Header header)
    {
        if (PartModes.Length == 0)
            PartModes = new byte[_vectors.Length];
        BoolReader bits = source;
        Array.Clear(_above);
        for (int row = 0; row < _rows; row++)
        {
            Array.Clear(_left);
            for (int column = 0; column < _columns; column++)
            {
                int place = PlaceOf(column, row);
                ref Block block = ref _blocks[place];
                if (header.HasMap)
                    block.Segment = ReadSegment(ref bits, header.SegmentOdds);
                else if (header.IsKey)
                    block.Segment = 0;
                block.IsEmpty = header.SkipOdds >= 0 && bits.Read(header.SkipOdds);
                if (header.IsKey)
                    ReadKey(ref bits, ref block, column, place);
                else if (bits.Read(header.IntraOdds))
                    ReadMoved(ref bits, header, ref block, column, row, place);
                else
                    ReadIntra(ref bits, header.Now, ref block, place);
            }
        }

        source = bits;
    }

    private static byte ReadSegment(ref BoolReader bits, byte[] odds) =>
        bits.Read(odds[0]) ? (byte)(bits.Read(odds[2]) ? 3 : 2) : (byte)(bits.Read(odds[1]) ? 1 : 0);

    private void ReadKey(ref BoolReader bits, ref Block block, int column, int place)
    {
        (block.Reference, block.Vector, block.HasParts) = (0, default, !bits.Read(145));
        Span<byte> above = _above.AsSpan(4 * column, 4);
        if (block.HasParts)
        {
            block.Mode = InParts;
            Span<byte> modes = PartModes.AsSpan(place * Parts, Parts);
            for (int i = 0; i < Parts; i++)
            {
                ref byte left = ref _left[i / 4];
                ReadOnlySpan<byte> odds = Vp8Tables.BModeProbabilities.Slice(
                    (above[i % 4] * Vp8Tables.NumBModes + left) * (Vp8Tables.NumBModes - 1),
                    Vp8Tables.NumBModes - 1
                );
                modes[i] = left = above[i % 4] = ReadPart(ref bits, odds);
            }
        }
        else
        {
            block.Mode = bits.Read(156)
                ? bits.Read(128)
                    ? Vp8Decoder.TmPred
                    : Vp8Decoder.HPred
                : bits.Read(163)
                    ? Vp8Decoder.VPred
                    : Vp8Decoder.DcPred;
            above.Fill(block.Mode);
            Array.Fill(_left, block.Mode);
        }

        block.ColourMode = ReadColour(ref bits, [142, 114, 183]);
    }

    private void ReadIntra(ref BoolReader bits, Vp8Header.Odds now, ref Block block, int place)
    {
        (block.Reference, block.Vector, block.HasParts) = (0, default, false);
        byte[] odds = now.Modes;
        if (!bits.Read(odds[0]))
        {
            block.Mode = Vp8Decoder.DcPred;
        }
        else if (!bits.Read(odds[1]))
        {
            block.Mode = bits.Read(odds[2]) ? Vp8Decoder.HPred : Vp8Decoder.VPred;
        }
        else if (!bits.Read(odds[3]))
        {
            block.Mode = Vp8Decoder.TmPred;
        }
        else
        {
            (block.Mode, block.HasParts) = (InParts, true);
            foreach (ref byte mode in PartModes.AsSpan(place * Parts, Parts))
                mode = ReadPart(ref bits, [120, 90, 79, 133, 87, 85, 80, 111, 151]);
        }

        block.ColourMode = ReadColour(ref bits, now.ColourModes);
    }

    private static byte ReadColour(ref BoolReader bits, ReadOnlySpan<byte> odds) =>
        !bits.Read(odds[0]) ? Vp8Decoder.DcPred
        : !bits.Read(odds[1]) ? Vp8Decoder.VPred
        : bits.Read(odds[2]) ? Vp8Decoder.TmPred
        : Vp8Decoder.HPred;

    // The numbers of the ways are those of the tables.
    private static byte ReadPart(ref BoolReader bits, ReadOnlySpan<byte> odds)
    {
        const byte Diagonal = 4;
        if (!bits.Read(odds[0]))
            return Vp8Decoder.DcPred;
        if (!bits.Read(odds[1]))
            return Vp8Decoder.TmPred;
        if (!bits.Read(odds[2]))
            return Vp8Decoder.VPred;
        if (!bits.Read(odds[3]))
        {
            if (!bits.Read(odds[4]))
                return Vp8Decoder.HPred;
            return (byte)(Diagonal + (bits.Read(odds[5]) ? 1 : 0));
        }

        if (!bits.Read(odds[6]))
            return Diagonal + 2;
        if (!bits.Read(odds[7]))
            return Diagonal + 3;
        return (byte)(Diagonal + (bits.Read(odds[8]) ? 5 : 4));
    }

    private void ReadMoved(ref BoolReader bits, Vp8Header header, ref Block block, int column, int row, int place)
    {
        // How likely each way is, by how many of the blocks beside this one move likewise.
        ReadOnlySpan<byte> odds =
        [
            7,
            1,
            1,
            143,
            14,
            18,
            14,
            107,
            135,
            64,
            57,
            68,
            60,
            56,
            128,
            65,
            159,
            134,
            128,
            34,
            234,
            188,
            128,
            28,
        ];
        block.Reference = (byte)(bits.Read(header.LastOdds) ? 2 + (bits.Read(header.GoldenOdds) ? 1 : 0) : 1);
        (block.HasParts, block.Mode, block.IsFar) = (false, Still, false);
        ref readonly Block above = ref _blocks[place - _stride],
            left = ref _blocks[place - 1],
            corner = ref _blocks[place - _stride - 1];
        // None, the nearest, the next and one more; and how much speaks for each.
        Span<Vector> near = stackalloc Vector[4];
        Span<int> counts = stackalloc int[4];
        near.Clear();
        counts.Clear();
        int found = 0;
        Count(above, 2, near, counts);
        Count(left, 2, near, counts);
        Count(corner, 1, near, counts);
        if (!bits.Read(odds[4 * counts[0]]))
        {
            block.Vector = default;
            return;
        }

        block.Mode = Moved;
        if (counts[3] > 0 && near[found] == near[1])
            counts[1]++;
        if (counts[2] > counts[1])
        {
            (counts[1], counts[2]) = (counts[2], counts[1]);
            (near[1], near[2]) = (near[2], near[1]);
        }

        Bounds bounds = new(
            -(column * Margin) - Margin,
            (_columns - column) * Margin,
            -(row * Margin) - Margin,
            (_rows - row) * Margin
        );
        if (!bits.Read(odds[4 * counts[1] + 1]))
        {
            block.Vector = bounds.Clamp(near[1]);
            return;
        }

        if (!bits.Read(odds[4 * counts[2] + 2]))
        {
            block.Vector = bounds.Clamp(near[2]);
            return;
        }

        Vector best = bounds.Clamp(near[counts[1] >= counts[0] ? 1 : 0]);
        int parts = ((IsSplit(above) ? 1 : 0) + (IsSplit(left) ? 1 : 0)) * 2 + (IsSplit(corner) ? 1 : 0);
        if (bits.Read(odds[4 * parts + 3]))
        {
            (block.HasParts, block.Mode) = (true, MovedInParts);
            ReadParts(ref bits, header.Now.Vectors, ref block, place, best, bounds);
            return;
        }

        block.Vector = ReadVector(ref bits, header.Now.Vectors, best);
        block.IsFar = !bounds.Contains(block.Vector);

        void Count(in Block other, int weight, Span<Vector> near, Span<int> counts)
        {
            if (other.Reference == 0)
                return;
            if (other.Vector.IsZero)
            {
                counts[0] += weight;
                return;
            }

            Vector vector =
                header.AreTurned[other.Reference] != header.AreTurned[_blocks[place].Reference] ? -other.Vector : other.Vector;
            if (found == 0 || vector != near[found])
                near[++found] = vector;
            counts[found] += weight;
        }
    }

    private static bool IsSplit(in Block block) => block.HasParts && block.Reference != 0;

    private void ReadParts(ref BoolReader bits, byte[] odds, ref Block block, int place, Vector best, in Bounds bounds)
    {
        ReadOnlySpan<byte> rows = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1],
            columns = [0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1],
            quarters = [0, 0, 1, 1, 0, 0, 1, 1, 2, 2, 3, 3, 2, 2, 3, 3],
            all = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
        // By whether the parts beside this one move alike, the left one not at all, and the one above not at all.
        ReadOnlySpan<byte> likely =
        [
            147,
            136,
            18,
            223,
            1,
            34,
            106,
            145,
            1,
            208,
            1,
            1,
            179,
            121,
            1,
            223,
            1,
            34,
            179,
            121,
            1,
            208,
            1,
            1,
        ];
        ReadOnlySpan<byte> shape =
            !bits.Read(110) ? all
            : !bits.Read(111) ? quarters
            : bits.Read(150) ? columns
            : rows;
        block.HasSmallParts = shape[1] == 1;
        Span<Vector> vectors = _vectors.AsSpan(place * Parts, Parts);
        for (int part = 0, count = shape[^1] + 1; part < count; part++)
        {
            int first = shape.IndexOf((byte)part);
            Vector left = first % 4 != 0 ? vectors[first - 1] : Beside(place - 1, first + 3),
                above = first >= 4 ? vectors[first - 4] : Beside(place - _stride, first + 12);
            int way = ((above.IsZero ? 4 : 0) + (left.IsZero ? 2 : 0) + (left == above ? 1 : 0)) * 3;
            Vector own =
                !bits.Read(likely[way]) ? left
                : !bits.Read(likely[way + 1]) ? above
                : !bits.Read(likely[way + 2]) ? default
                : ReadVector(ref bits, odds, best);
            block.IsFar |= !bounds.Contains(own);
            for (int i = first; i < Parts; i++)
            {
                if (shape[i] == part)
                    vectors[i] = own;
            }
        }

        block.Vector = vectors[^1];
    }

    private Vector Beside(int place, int part) =>
        IsSplit(_blocks[place]) ? _vectors[place * Parts + part] : _blocks[place].Vector;

    private static Vector ReadVector(ref BoolReader bits, byte[] odds, Vector best)
    {
        int y = 2 * ReadLength(ref bits, odds),
            x = 2 * ReadLength(ref bits, odds.AsSpan(Vp8Header.VectorValues));
        return new Vector((short)(best.X + x), (short)(best.Y + y));
    }

    private static int ReadLength(ref BoolReader bits, ReadOnlySpan<byte> odds)
    {
        const int Sign = 1,
            Short = 2,
            Long = 9,
            LongBits = 10;
        int value = 0;
        if (bits.Read(odds[0]))
        {
            for (int i = 0; i < 3; i++)
                value |= bits.Read(odds[Long + i]) ? 1 << i : 0;
            for (int i = LongBits - 1; i > 3; i--)
                value |= bits.Read(odds[Long + i]) ? 1 << i : 0;
            // It is no short one, so that this bit is known where the higher ones are 0.
            if (value < 16 || bits.Read(odds[Long + 3]))
                value |= 8;
        }
        else
        {
            for (int i = 0, node = 0; i < 3; i++)
            {
                bool bit = bits.Read(odds[Short + node]);
                value = value << 1 | (bit ? 1 : 0);
                node =
                    i == 0
                        ? bit
                            ? 4
                            : 1
                        : node + (bit ? 2 : 1);
            }
        }

        return value != 0 && bits.Read(odds[Sign]) ? -value : value;
    }

    // How far a movement may point, in eighths of a pixel.
    private readonly record struct Bounds(int Left, int Right, int Top, int Bottom)
    {
        internal Vector Clamp(Vector vector) =>
            new((short)Math.Clamp((int)vector.X, Left, Right), (short)Math.Clamp((int)vector.Y, Top, Bottom));

        internal bool Contains(Vector vector) => vector.X >= Left && vector.X <= Right && vector.Y >= Top && vector.Y <= Bottom;
    }

    /// <summary>One block of 16 pixels.</summary>
    internal struct Block
    {
        /// <summary>How it moves, in eighths of a pixel, or how its last part does.</summary>
        internal Vector Vector;

        /// <summary>From which picture it moves: 0 for none, 1 the last, 2 the golden one, 3 the alternative one.</summary>
        internal byte Reference;

        internal byte Mode;
        internal byte ColourMode;
        internal byte Segment;
        internal bool HasParts;

        /// <summary>Whether its parts have 4 pixels, and not 8 or 16.</summary>
        internal bool HasSmallParts;

        /// <summary>Whether it points far past the picture.</summary>
        internal bool IsFar;

        /// <summary>Whether it is as the prediction has it.</summary>
        internal bool IsEmpty;
    }
}
