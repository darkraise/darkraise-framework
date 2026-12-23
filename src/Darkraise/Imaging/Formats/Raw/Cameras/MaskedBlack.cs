using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>Black levels measured from the covered pixels at a sensor's edge.</summary>
internal static class MaskedBlack
{
    /// <summary>
    /// The mean sample of each place of the 2x2 pattern that starts at the active area's corner, over <paramref name="areas"/>,
    /// rounded down as dcraw does: four numbers, row by row. Null when the areas hold no sample of a place or only zeros.
    /// </summary>
    /// <param name="frame">A frame of one channel, already decoded.</param>
    /// <param name="activeArea">The lit part, whose corner the pattern counts from.</param>
    /// <param name="areas">Covered parts in frame coordinates; each is cut to the frame.</param>
    public static int[]? Measure(RawFrame frame, RectI activeArea, ReadOnlySpan<RectI> areas) =>
        throw new NotImplementedException();
}
