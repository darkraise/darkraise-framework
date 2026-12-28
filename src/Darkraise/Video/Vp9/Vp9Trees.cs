namespace Darkraise.Video.Vp9;

/// <summary>Which decisions lead to a value: each pair says where to go on, and what is 0 or below is a value.</summary>
internal static class Vp9Trees
{
    /// <summary>The ways to make a block from those around it, as <see cref="Vp9Mode"/> numbers them.</summary>
    internal static ReadOnlySpan<sbyte> Within => [0, 2, -9, 4, -1, 6, 8, 12, -2, 10, -4, -5, -3, 14, -8, 16, -6, -7];

    /// <summary>Which vector a block has: 0 the nearest, 1 the near, 2 none, 3 a new one.</summary>
    internal static ReadOnlySpan<sbyte> Moved => [-2, 2, 0, 4, -1, -3];

    /// <summary>How a block is cut: not, into two on each other, into two beside each other, or into four.</summary>
    internal static ReadOnlySpan<sbyte> Cuts => [0, 2, -1, 4, -2, -3];

    internal static ReadOnlySpan<sbyte> Filters => [0, 2, -1, -2];

    internal static ReadOnlySpan<sbyte> Segments => [2, 4, 6, 8, 10, 12, 0, -1, -2, -3, -4, -5, -6, -7];

    /// <summary>In which directions a vector goes: 1 across, 2 down, as bits.</summary>
    internal static ReadOnlySpan<sbyte> Directions => [0, 2, -1, 4, -2, -3];

    /// <summary>How long a vector is about.</summary>
    internal static ReadOnlySpan<sbyte> Lengths => [0, 2, -1, 4, 6, 8, -2, -3, 10, 12, -4, -5, -6, 14, 16, 18, -7, -8, -9, -10];

    internal static ReadOnlySpan<sbyte> Quarters => [0, 2, -1, 4, -2, -3];

    /// <summary>Tells how many bits the whole pixels of a vector have, by its size less one.</summary>
    internal static int LengthOf(int size) =>
        size >= 8192 ? 10 : Math.Max(0, System.Numerics.BitOperations.Log2((uint)size | 1) - 3);

    internal static int Read(ref BoolReader bits, ReadOnlySpan<sbyte> tree, ReadOnlySpan<byte> odds)
    {
        int at = 0;
        do at = tree[at + (bits.Read(odds[at >> 1]) ? 1 : 0)];
        while (at > 0);
        return -at;
    }
}

/// <summary>How a block is made: from what is around it, or from another picture.</summary>
internal static class Vp9Mode
{
    internal const int Mean = 0,
        Down = 1,
        Across = 2,
        D45 = 3,
        D135 = 4,
        D117 = 5,
        D153 = 6,
        D207 = 7,
        D63 = 8,
        Slope = 9,
        Nearest = 10,
        Near = 11,
        Still = 12,
        New = 13;
}
