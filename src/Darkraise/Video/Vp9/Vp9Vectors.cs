namespace Darkraise.Video.Vp9;

/// <summary>Finds the vectors that a block can take over from others.</summary>
/// <remarks>After vp9_mvref_common.c and vp9_decodemv.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp9Vectors(Vp9Frame frame)
{
    // How far a vector that is taken over may lead beyond the picture: 16 pixels.
    private const int Beyond = 128;

    // Where blocks lie from which one takes its vector, for each size: across and down, in steps of 8 pixels.
    // csharpier-ignore
    private static ReadOnlySpan<sbyte> Looks =>
    [
        0, -1, -1, 0, -1, -1, 0, -2, -2, 0, -1, -2, -2, -1, -2, -2,
        0, -1, -1, 0, -1, -1, 0, -2, -2, 0, -1, -2, -2, -1, -2, -2,
        0, -1, -1, 0, -1, -1, 0, -2, -2, 0, -1, -2, -2, -1, -2, -2,
        0, -1, -1, 0, -1, -1, 0, -2, -2, 0, -1, -2, -2, -1, -2, -2,
        -1, 0, 0, -1, -1, 1, -1, -1, -2, 0, 0, -2, -1, -2, -2, -1,
        0, -1, -1, 0, 1, -1, -1, -1, 0, -2, -2, 0, -2, -1, -1, -2,
        0, -1, -1, 0, 1, -1, -1, 1, -1, -1, 0, -3, -3, 0, -3, -3,
        -1, 0, 0, -1, -1, 2, -1, -1, 1, -1, -3, 0, 0, -3, -3, -3,
        0, -1, -1, 0, 2, -1, -1, -1, -1, 1, 0, -3, -3, 0, -3, -3,
        1, -1, -1, 1, 2, -1, -1, 2, -1, -1, 0, -3, -3, 0, -3, -3,
        -1, 0, 0, -1, -1, 4, 2, -1, -1, -1, -3, 0, 0, -3, -1, 2,
        0, -1, -1, 0, 4, -1, -1, 2, -1, -1, 0, -3, -3, 0, 2, -1,
        3, -1, -1, 3, 4, -1, -1, 4, -1, -1, 0, -1, -1, 0, 6, -1,
    ];

    // Which odds a vector has, by what the two nearest blocks do.
    private static ReadOnlySpan<byte> MovedContexts => [2, 3, 4, 1, 3, 0, 0, 0, 0, 5, 5, 0, 5, 0, 0, 0, 0, 0, 6];

    // For each quarter of a block that of one to the left, and of one above, which touches it.
    private static ReadOnlySpan<byte> Touching => [1, 2, 1, 3, 3, 2, 3, 3];

    private int _firstColumn;
    private int _endColumn;

    /// <summary>Begins tiles between two columns, in steps of 8 pixels.</summary>
    internal void Begin(int firstColumn, int endColumn) => (_firstColumn, _endColumn) = (firstColumn, endColumn);

    /// <summary>Tells which odds a vector has, by what the two nearest blocks do.</summary>
    internal int ContextOf(int size, int row, int column)
    {
        Vp9Grid grid = frame.Grid;
        int context = 0;
        ReadOnlySpan<sbyte> looks = Looks.Slice(16 * size, 16);
        for (int i = 0; i < 2; i++)
        {
            if (!IsInside(row + looks[2 * i + 1], column + looks[2 * i]))
                continue;
            context += grid.Blocks[grid.Places[(row + looks[2 * i + 1]) * grid.Columns + column + looks[2 * i]]].Mode switch
            {
                < Vp9Mode.Nearest => 9,
                Vp9Mode.Still => 3,
                Vp9Mode.New => 1,
                _ => 0,
            };
        }

        return MovedContexts[context];
    }

    private bool IsInside(int row, int column) =>
        row >= 0 && column >= _firstColumn && row < frame.Grid.Rows && column < _endColumn;

    /// <summary>Tells whether a vector near this one can have eighths of a pixel.</summary>
    internal static bool CanBeFine(Vector vector) => Math.Abs((int)vector.X) < 64 && Math.Abs((int)vector.Y) < 64;

    /// <summary>Leaves out the eighths where there are none.</summary>
    internal Vector Coarser(Vector vector)
    {
        if (frame.Header.HasFinePrecision && CanBeFine(vector))
            return vector;
        return new Vector(Even(vector.X), Even(vector.Y));

        static short Even(short value) => (short)(value - (value & 1) * Math.Sign(value));
    }

    /// <summary>Finds the vector of a quarter of a block among those of the others and of the blocks around.</summary>
    internal Vector FindPart(in Vp9Block block, int row, int column, int picture, bool isNear, int part)
    {
        if (part == 0)
        {
            Find(block, row, column, picture, isNear, 0, out Vector first, out Vector second);
            return isNear ? second : first;
        }

        Vector same = block.Vectors[2 * (part == 3 ? 2 : 0) + picture];
        if (!isNear)
            return same;
        if (part == 3)
        {
            for (int other = 1; other >= 0; other--)
            {
                if (block.Vectors[2 * other + picture] != same)
                    return block.Vectors[2 * other + picture];
            }
        }

        Find(block, row, column, picture, true, part, out Vector nearest, out Vector near);
        return nearest != same ? nearest
            : near != same ? near
            : default;
    }

    /// <summary>Finds two different vectors in the blocks around, and in the frame before.</summary>
    internal void Find(
        in Vp9Block block,
        int row,
        int column,
        int picture,
        bool needsBoth,
        int part,
        out Vector nearest,
        out Vector near
    )
    {
        var found = new Found(needsBoth);
        Search(ref found, block, row, column, picture == 0 ? block.First : block.Second, part);
        int size = block.Size;
        int width = Math.Max(1 << Vp9Sizes.Widths[size] >> 1, 1),
            height = Math.Max(1 << Vp9Sizes.Heights[size] >> 1, 1);
        (nearest, near) = (Clamp(found.First), Clamp(found.Second));

        Vector Clamp(Vector vector) =>
            new(
                Within(vector.X, -(column * 64) - Beyond, (frame.Grid.Columns - width - column) * 64 + Beyond),
                Within(vector.Y, -(row * 64) - Beyond, (frame.Grid.Rows - height - row) * 64 + Beyond)
            );

        static short Within(int value, int least, int most) => (short)Math.Clamp(value, least, most);
    }

    private void Search(ref Found found, in Vp9Block block, int row, int column, int reference, int part)
    {
        ReadOnlySpan<sbyte> looks = Looks.Slice(16 * block.Size, 16);
        Vp9Block[] blocks = frame.Grid.Blocks;
        Span<int> places = stackalloc int[8];
        int count = 0;
        for (int i = 0; i < 8; i++)
        {
            int across = looks[2 * i];
            (int y, int x) = (row + looks[2 * i + 1], column + across);
            if (!IsInside(y, x))
                continue;
            int place = frame.Grid.Places[y * frame.Grid.Columns + x];
            places[count++] = place;
            ref readonly Vp9Block other = ref blocks[place];
            int which =
                other.First == reference ? 0
                : other.Second == reference ? 1
                : -1;
            if (which < 0)
                continue;
            int touching = part >= 0 && i < 2 ? Touching[2 * part + (across == 0 ? 1 : 0)] : 3;
            if (found.Add(other.Vectors[2 * touching + which]))
                return;
        }

        Vp9Grid.Trace former = default;
        if (frame.HasTraces)
        {
            former = frame.Grid.FormerTraces[row * frame.Grid.Columns + column];
            if (
                former.First == reference
                    ? found.Add(former.FirstVector)
                    : former.Second == reference && found.Add(former.SecondVector)
            )
                return;
        }

        bool isLater = frame.Header.IsLater[reference];
        foreach (int place in places[..count])
        {
            ref readonly Vp9Block other = ref blocks[place];
            if (AddOther(ref found, other.First, other.Second, other.FirstVector, other.SecondVector, reference, isLater))
                return;
        }

        if (frame.HasTraces)
            AddOther(ref found, former.First, former.Second, former.FirstVector, former.SecondVector, reference, isLater);
    }

    // Vectors into other pictures serve too, the other way round when those lie on the other side in time.
    private bool AddOther(
        ref Found found,
        int first,
        int second,
        Vector firstVector,
        Vector secondVector,
        int reference,
        bool isLater
    )
    {
        bool[] later = frame.Header.IsLater;
        if (first <= 0)
            return false;
        if (first != reference && found.Add(later[first] != isLater ? -firstVector : firstVector))
            return true;
        return second > 0
            && second != reference
            && secondVector != firstVector
            && found.Add(later[second] != isLater ? -secondVector : secondVector);
    }

    /// <summary>The vectors that were found: up to two different ones.</summary>
    private struct Found(bool needsBoth)
    {
        private bool _hasOne;

        internal Vector First { get; private set; }

        internal Vector Second { get; private set; }

        /// <summary>Adds one, and tells whether that is enough.</summary>
        internal bool Add(Vector vector)
        {
            if (!_hasOne)
            {
                (First, _hasOne) = (vector, true);
                return !needsBoth;
            }

            if (vector == First)
                return false;
            Second = vector;
            return true;
        }
    }
}
