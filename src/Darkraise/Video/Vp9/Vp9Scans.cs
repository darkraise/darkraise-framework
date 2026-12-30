namespace Darkraise.Video.Vp9;

/// <summary>In which order the values of a transform come.</summary>
/// <param name="Places">Where each goes, column after column.</param>
/// <param name="Neighbours">For each two places whose values tell how large it may be.</param>
internal sealed record Vp9Order(short[] Places, short[] Neighbours);

/// <summary>The orders of the values.</summary>
internal static class Vp9Scans
{
    private static readonly Vp9Order[] Orders =
    [
        .. Make(4, Vp9Tables.Scan4, Vp9Tables.Scan4Across, Vp9Tables.Scan4Down),
        .. Make(8, Vp9Tables.Scan8, Vp9Tables.Scan8Across, Vp9Tables.Scan8Down),
        .. Make(16, Vp9Tables.Scan16, Vp9Tables.Scan16Across, Vp9Tables.Scan16Down),
        Make(32, Vp9Tables.Scan32, 0),
    ];

    /// <summary>Gives the order for a transform.</summary>
    /// <param name="size">From 0 for 4 x 4 to 3 for 32 x 32.</param>
    /// <param name="kind">1 when the columns begin small, 2 when the rows do, 3 for both; 0 for 32 x 32.</param>
    internal static Vp9Order Of(int size, int kind) => Orders[4 * size + kind];

    private static Vp9Order[] Make(int size, ReadOnlySpan<short> both, ReadOnlySpan<short> across, ReadOnlySpan<short> down)
    {
        Vp9Order usual = Make(size, both, 0);
        return [usual, Make(size, across, 1), Make(size, down, 2), usual];
    }

    private static Vp9Order Make(int size, ReadOnlySpan<short> scan, int kind)
    {
        // Behind the last value one may still be asked for.
        var places = new short[scan.Length + 1];
        var neighbours = new short[2 * places.Length];
        for (int i = 0; i < scan.Length; i++)
        {
            (int row, int column) = Math.DivRem((int)scan[i], size);
            places[i] = Place(row, column);
            if (i == 0)
                continue;
            bool takesAbove = row > 0 && (kind != 1 || column == 0),
                takesLeft = column > 0 && (kind != 2 || row == 0);
            short above = takesAbove ? Place(row - 1, column) : Place(row, column - 1);
            (neighbours[2 * i], neighbours[2 * i + 1]) = (above, takesLeft ? Place(row, column - 1) : above);
        }

        return new Vp9Order(places, neighbours);

        short Place(int row, int column) => (short)(column * size + row);
    }
}
