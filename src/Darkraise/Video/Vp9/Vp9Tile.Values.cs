namespace Darkraise.Video.Vp9;

internal sealed partial class Vp9Tile
{
    private readonly byte[] _classes = new byte[32 * 32 + 1];

    private static ReadOnlySpan<byte> SmallBands => [0, 1, 1, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 5, 5, 5];

    // How likely the bits of large values are, from the highest on.
    internal static ReadOnlySpan<byte> Bits3 => [173, 148, 140];

    internal static ReadOnlySpan<byte> Bits4 => [176, 155, 140, 135];

    internal static ReadOnlySpan<byte> Bits5 => [180, 157, 141, 134, 130];

    internal static ReadOnlySpan<byte> Bits14 => [254, 254, 254, 252, 249, 243, 230, 196, 177, 153, 140, 133, 130, 129];

    // Reads the values of a transform and adds what they stand for; false when there are none.
    private bool AddValues(ref Vp9Block block, in Part part, int x, int y, int size, int kind, Span<ushort> samples, int stride)
    {
        int step = 1 << size,
            depth = frame.Header.Format.Depth;
        Span<byte> above = _aboveValues[part.Plane].AsSpan((part.X >> 2) + x, step),
            left = _leftValues[part.Plane].AsSpan((part.Y >> 2 & 15) + y, step);
        int context = ContextOf(above, left);
        int count = ReadValues(block, part.Plane > 0, size, kind, context, out int used);
        KeepContexts(
            part,
            x,
            y,
            step,
            count > 0,
            _aboveValues[part.Plane].AsSpan(part.X >> 2),
            _leftValues[part.Plane].AsSpan(part.Y >> 2 & 15)
        );
        if (count == 0)
            return false;
        if (frame.Header.IsLossless)
            Vp9Transforms.AddLossless(_values, samples, stride, depth);
        else
            Vp9Transforms.Add(_values, used, size, kind, samples, stride, depth);
        return true;
    }

    /// <summary>Tells whether there are values above a transform and to its left.</summary>
    internal static int ContextOf(ReadOnlySpan<byte> above, ReadOnlySpan<byte> left) =>
        (above.ContainsAnyExcept((byte)0) ? 1 : 0) + (left.ContainsAnyExcept((byte)0) ? 1 : 0);

    /// <summary>Remembers whether a transform has values, for those behind it.</summary>
    /// <param name="part">The part of the block in the plane.</param>
    /// <param name="x">Where the transform begins in it, in steps of four samples.</param>
    /// <param name="y">In which row.</param>
    /// <param name="step">Its size.</param>
    /// <param name="hasValues">Whether it has any.</param>
    /// <param name="above">What is remembered below the block, from its beginning on.</param>
    /// <param name="left">What is remembered to its right.</param>
    internal static void KeepContexts(in Part part, int x, int y, int step, bool hasValues, Span<byte> above, Span<byte> left)
    {
        byte has = hasValues ? (byte)1 : (byte)0;
        // Beyond the edge of the picture there is nothing.
        int seenAcross = Math.Min(step, part.SeenWidth - x),
            seenDown = Math.Min(step, part.SeenHeight - y);
        above.Slice(x, seenAcross).Fill(has);
        above[(x + seenAcross)..(x + step)].Clear();
        left.Slice(y, seenDown).Fill(has);
        left[(y + seenDown)..(y + step)].Clear();
    }

    private int ReadValues(in Vp9Block block, bool isColour, int size, int kind, int context, out int used)
    {
        ReadOnlySpan<short> steps = frame.StepsOf(block.Segment).Slice(isColour ? 2 : 0, 2);
        int first = (size * 2 + (isColour ? 1 : 0)) * 2 + (block.IsWithin ? 0 : 1),
            most = 16 << 2 * size,
            shift = size == 3 ? 1 : 0,
            step = steps[0],
            at = 0;
        ReadOnlySpan<byte> odds = frame.Odds.All.AsSpan(first * 6 * 6 * 3, 6 * 6 * 3);
        Span<int> counts = Counts.Coefficients.AsSpan(first * 6 * 6 * Vp9Counts.PerContext, 6 * 6 * Vp9Counts.PerContext);
        Vp9Order order = Vp9Scans.Of(size, kind);
        ReadOnlySpan<short> places = order.Places,
            neighbours = order.Neighbours;
        Span<byte> classes = _classes;
        Span<int> values = _values;
        BoolReader bits = _bits;
        used = 0;
        while (at < most)
        {
            int own = 6 * BandOf(at, size) + context;
            ReadOnlySpan<byte> odd = odds.Slice(3 * own, 3);
            counts[own * Vp9Counts.PerContext + 4]++;
            if (!bits.Read(odd[0]))
            {
                counts[own * Vp9Counts.PerContext + 3]++;
                break;
            }

            while (!bits.Read(odd[1]))
            {
                counts[own * Vp9Counts.PerContext]++;
                step = steps[1];
                classes[places[at]] = 0;
                if (++at >= most)
                {
                    _bits = bits;
                    return at;
                }

                own = 6 * BandOf(at, size) + ContextOf(classes, neighbours, at);
                odd = odds.Slice(3 * own, 3);
            }

            int place = places[at],
                value = 1,
                kindOfValue = 1;
            if (bits.Read(odd[2]))
            {
                counts[own * Vp9Counts.PerContext + 2]++;
                value = ReadLarge(ref bits, Vp9Tables.Tails.Slice((odd[2] - 1) * 8, 8), out kindOfValue);
            }
            else
            {
                counts[own * Vp9Counts.PerContext + 1]++;
            }

            classes[place] = (byte)kindOfValue;
            value = (int)((long)value * step >> shift);
            values[place] = bits.Read() ? -value : value;
            used |= place;
            step = steps[1];
            at++;
            context = ContextOf(classes, neighbours, at);
        }

        _bits = bits;
        return at;
    }

    internal static int BandOf(int at, int size) =>
        size == 0 ? SmallBands[at]
        : at >= 21 ? 5
        : at >= 10 ? 4
        : at >= 6 ? 3
        : SmallBands[at];

    internal static int ContextOf(ReadOnlySpan<byte> classes, ReadOnlySpan<short> neighbours, int at) =>
        1 + classes[neighbours[2 * at]] + classes[neighbours[2 * at + 1]] >> 1;

    private int ReadLarge(ref BoolReader bits, ReadOnlySpan<byte> odds, out int kind)
    {
        if (!bits.Read(odds[0]))
        {
            if (!bits.Read(odds[1]))
            {
                kind = 2;
                return 2;
            }

            kind = 3;
            return bits.Read(odds[2]) ? 4 : 3;
        }

        if (!bits.Read(odds[3]))
        {
            kind = 4;
            if (!bits.Read(odds[4]))
                return bits.Read(159) ? 6 : 5;
            int two = bits.Read(165) ? 2 : 0;
            return 7 + two + (bits.Read(145) ? 1 : 0);
        }

        kind = 5;
        if (!bits.Read(odds[5]))
            return bits.Read(odds[6]) ? 19 + ReadBits(ref bits, Bits4) : 11 + ReadBits(ref bits, Bits3);
        if (!bits.Read(odds[7]))
            return 35 + ReadBits(ref bits, Bits5);
        int upper = 0;
        // The more bits a sample has, the more a value can have.
        for (int i = frame.Header.Format.Depth - 8; i > 0; i--)
            upper = upper << 1 | (bits.Read(255) ? 1 : 0);
        return 67 + (upper << 14) + ReadBits(ref bits, Bits14);
    }

    private static int ReadBits(ref BoolReader bits, ReadOnlySpan<byte> odds)
    {
        int value = 0;
        foreach (byte odd in odds)
            value = value << 1 | (bits.Read(odd) ? 1 : 0);
        return value;
    }
}
