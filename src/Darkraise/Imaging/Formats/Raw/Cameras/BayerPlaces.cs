namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>The four arrangements of a Bayer sensor, and levels stated by colour put into their places.</summary>
internal static class BayerPlaces
{
    public static RawMosaic Rggb { get; } = new(2, 2, [0, 1, 1, 2]);

    public static RawMosaic Bggr { get; } = new(2, 2, [2, 1, 1, 0]);

    public static RawMosaic Grbg { get; } = new(2, 2, [1, 0, 2, 1]);

    public static RawMosaic Gbrg { get; } = new(2, 2, [1, 2, 0, 1]);

    /// <summary>The arrangement of four colours, row by row, 0 red, 1 green, 2 blue; null when they are not a Bayer sensor's.</summary>
    public static RawMosaic? Find(ReadOnlySpan<byte> colors)
    {
        foreach (RawMosaic mosaic in (ReadOnlySpan<RawMosaic>)[Rggb, Bggr, Grbg, Gbrg])
        {
            if (colors.SequenceEqual(mosaic.Colors))
                return mosaic;
        }

        return null;
    }

    /// <summary>
    /// The levels of the four places, row by row, from those of the four colours; the greens differ by the colour they share
    /// their row with.
    /// </summary>
    public static int[] Levels(RawMosaic mosaic, int red, int greenOfRedRow, int greenOfBlueRow, int blue)
    {
        const int Red = 0;
        const int Green = 1;
        int[] levels = new int[4];
        for (int place = 0; place < levels.Length; place++)
        {
            int color = mosaic.Colors[place];
            int neighbour = mosaic.Colors[place ^ 1];
            levels[place] =
                color == Green ? (neighbour == Red ? greenOfRedRow : greenOfBlueRow)
                : color == Red ? red
                : blue;
        }

        return levels;
    }
}
