namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// The colour filter pattern of a one-channel frame: 2x2 for Bayer sensors, 6x6 for X-Trans, any other size up to 8x8.
/// </summary>
/// <param name="Columns">The pattern's width, 1-8.</param>
/// <param name="Rows">The pattern's height, 1-8.</param>
/// <param name="Colors">
/// <paramref name="Rows"/> rows of <paramref name="Columns"/> colour indices: 0 red, 1 green, 2 blue. A reader refuses a
/// sensor of other colours. The array is not changed after creation.
/// </param>
/// <remarks>The pattern's top-left entry is the active area's top-left sample, not the frame's.</remarks>
internal sealed record RawMosaic(int Columns, int Rows, byte[] Colors)
{
    /// <summary>Whether this is one of the four Bayer arrangements, which AHD and PPG need.</summary>
    public bool IsBayer => (Columns, Rows) == (2, 2) && Colors is ([0, 1, 1, 2] or [2, 1, 1, 0] or [1, 0, 2, 1] or [1, 2, 0, 1]);

    /// <summary>The colour at a position counted from the pattern's origin; negative positions are allowed.</summary>
    public int ColorAt(int x, int y) => Colors[Wrap(y, Rows) * Columns + Wrap(x, Columns)];

    private static int Wrap(int value, int size)
    {
        int rest = value % size;
        return rest < 0 ? rest + size : rest;
    }
}
