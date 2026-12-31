namespace Darkraise.Video.Vp9.Encoding;

/// <summary>The values of all transforms of a frame, in steps, in the order they are written.</summary>
/// <remarks>
/// What belongs to a square of 64 x 64 pixels stands together, and in it the quarters one after the other, each cut in the same way.
/// So the values of a transform, and those of each square that blocks are cut from, are one piece.
/// </remarks>
internal sealed class Vp9Levels
{
    private static readonly byte[] Order = MakeOrder();
    private readonly int _across;

    /// <param name="columns">How many squares of 64 x 64 pixels a frame is wide.</param>
    /// <param name="rows">How many it is high.</param>
    internal Vp9Levels(int columns, int rows)
    {
        _across = columns;
        Values = [new short[columns * rows << 12], new short[columns * rows << 10], new short[columns * rows << 10]];
        Counts = [new ushort[columns * rows << 8], new ushort[columns * rows << 6], new ushort[columns * rows << 6]];
    }

    internal short[][] Values { get; }

    /// <summary>For every transform behind which value there are only zeros, at the place of its first 4 x 4 samples.</summary>
    internal ushort[][] Counts { get; }

    /// <summary>Tells where the samples of 4 x 4 are in the counts, and 16 times that in the values.</summary>
    /// <param name="plane">The plane.</param>
    /// <param name="x">Their place in steps of four samples.</param>
    /// <param name="y">Their row.</param>
    internal int PlaceOf(int plane, int x, int y)
    {
        int bits = plane == 0 ? 4 : 3,
            within = (1 << bits) - 1;
        return ((y >> bits) * _across + (x >> bits) << 2 * bits) + Order[(y & within) << 4 | x & within];
    }

    private static byte[] MakeOrder()
    {
        var order = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            int place = 0;
            for (int bit = 0; bit < 4; bit++)
                place |= (i >> bit & 1) << 2 * bit | (i >> bit + 4 & 1) << 2 * bit + 1;
            order[i] = (byte)place;
        }

        return order;
    }
}
