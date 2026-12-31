namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Takes the bits of a frame, each with how likely it is 0, of 256.</summary>
internal interface IVp9Sink
{
    void Write(bool bit, int zero);
}

/// <summary>Writes the bits.</summary>
internal readonly struct Vp9Writing(BoolWriter writer) : IVp9Sink
{
    public void Write(bool bit, int zero) => writer.Write(bit, zero);
}

/// <summary>Forgets the bits: only what is counted besides matters.</summary>
internal readonly struct Vp9Counting : IVp9Sink
{
    public void Write(bool bit, int zero) { }
}

/// <summary>Sums how much the bits cost, in 1/512 of a bit.</summary>
internal struct Vp9Costing : IVp9Sink
{
    internal int Cost { get; private set; }

    public void Write(bool bit, int zero) => Cost += bit ? Vp9Costs.Of(256 - zero) : Vp9Costs.Of(zero);
}

/// <summary>Writes the parts of a frame that more than one place needs.</summary>
/// <remarks>After vp9_tokenize.c, vp9_encodemv.c and vp9_treewriter.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal static class Vp9Parts
{
    /// <summary>Writes the decisions that lead to a value.</summary>
    internal static void WriteTree<TSink>(ref TSink sink, ReadOnlySpan<sbyte> tree, ReadOnlySpan<byte> odds, int value)
        where TSink : IVp9Sink
    {
        Span<byte> before = stackalloc byte[tree.Length];
        int end = 0;
        for (int i = 0; i < tree.Length; i++)
        {
            if (tree[i] > 0)
                before[tree[i] >> 1] = (byte)i;
            else if (-tree[i] == value)
                end = i;
        }

        // The way is found from its end.
        Span<byte> way = stackalloc byte[tree.Length];
        int count = 0;
        for (int i = end; ; i = before[i >> 1])
        {
            way[count++] = (byte)i;
            if (i >> 1 == 0)
                break;
        }

        while (--count >= 0)
            sink.Write((way[count] & 1) != 0, odds[way[count] >> 1]);
    }

    /// <summary>Tells how large a value is, as the odds of those behind it see it.</summary>
    internal static int ClassOf(int size) =>
        size switch
        {
            < 3 => size,
            < 5 => 3,
            < 11 => 4,
            _ => 5,
        };

    /// <summary>Writes a value of 2 or more, without its sign.</summary>
    internal static void WriteLarge<TSink>(ref TSink sink, int value, ReadOnlySpan<byte> odds, int depth)
        where TSink : IVp9Sink
    {
        sink.Write(value >= 5, odds[0]);
        if (value < 5)
        {
            sink.Write(value > 2, odds[1]);
            if (value > 2)
                sink.Write(value == 4, odds[2]);
            return;
        }

        sink.Write(value >= 11, odds[3]);
        if (value < 11)
        {
            sink.Write(value >= 7, odds[4]);
            if (value < 7)
            {
                sink.Write(value == 6, 159);
                return;
            }

            sink.Write(value >= 9, 165);
            sink.Write((value - 7 & 1) != 0, 145);
            return;
        }

        sink.Write(value >= 35, odds[5]);
        if (value < 35)
        {
            sink.Write(value >= 19, odds[6]);
            WriteBits(ref sink, value - (value < 19 ? 11 : 19), value < 19 ? Vp9Tile.Bits3 : Vp9Tile.Bits4);
            return;
        }

        sink.Write(value >= 67, odds[7]);
        if (value < 67)
        {
            WriteBits(ref sink, value - 35, Vp9Tile.Bits5);
            return;
        }

        for (int i = depth - 9; i >= 0; i--)
            sink.Write((value - 67 >> 14 + i & 1) != 0, 255);
        WriteBits(ref sink, value - 67, Vp9Tile.Bits14);
    }

    private static void WriteBits<TSink>(ref TSink sink, int value, ReadOnlySpan<byte> odds)
        where TSink : IVp9Sink
    {
        for (int i = 0; i < odds.Length; i++)
            sink.Write((value >> odds.Length - 1 - i & 1) != 0, odds[i]);
    }

    /// <summary>Writes how a vector differs from the one that was guessed.</summary>
    /// <param name="sink">Where it goes.</param>
    /// <param name="odds">All odds.</param>
    /// <param name="down">The difference down.</param>
    /// <param name="across">The difference across.</param>
    /// <param name="isFine">Whether there are eighths of a pixel.</param>
    internal static void WriteVector<TSink>(ref TSink sink, ReadOnlySpan<byte> odds, int down, int across, bool isFine)
        where TSink : IVp9Sink
    {
        int directions = (down != 0 ? 2 : 0) | (across != 0 ? 1 : 0);
        WriteTree(ref sink, Vp9Trees.Directions, odds.Slice(Vp9Odds.Directions, 3), directions);
        if (down != 0)
            WriteLength(ref sink, odds.Slice(Vp9Odds.Down, Vp9Odds.Direction), down, isFine);
        if (across != 0)
            WriteLength(ref sink, odds.Slice(Vp9Odds.Across, Vp9Odds.Direction), across, isFine);
    }

    /// <summary>Writes one part of such a difference, which is not 0.</summary>
    internal static void WriteLength<TSink>(ref TSink sink, ReadOnlySpan<byte> odds, int value, bool isFine)
        where TSink : IVp9Sink
    {
        sink.Write(value < 0, odds[Vp9Odds.Sign]);
        int size = Math.Abs(value) - 1,
            length = Vp9Trees.LengthOf(size);
        WriteTree(ref sink, Vp9Trees.Lengths, odds.Slice(Vp9Odds.Lengths, 10), length);
        int rest = length == 0 ? size : size - (2 << length + 2),
            whole = rest >> 3;
        if (length == 0)
        {
            sink.Write(whole != 0, odds[Vp9Odds.Short]);
        }
        else
        {
            for (int i = 0; i < length; i++)
                sink.Write((whole >> i & 1) != 0, odds[Vp9Odds.Bits + i]);
        }

        int quarters = length == 0 ? Vp9Odds.ShortQuarters + 3 * whole : Vp9Odds.Quarters;
        WriteTree(ref sink, Vp9Trees.Quarters, odds.Slice(quarters, 3), rest >> 1 & 3);
        if (isFine)
            sink.Write((rest & 1) != 0, odds[length == 0 ? Vp9Odds.ShortEighth : Vp9Odds.Eighth]);
    }
}
