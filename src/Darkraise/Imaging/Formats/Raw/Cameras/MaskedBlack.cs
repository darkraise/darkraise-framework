// Origin: https://dechifro.org/dcraw/dcraw.c (crop_masked_pixels)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>Black levels measured from the covered pixels at a sensor's edge.</summary>
internal static class MaskedBlack
{
    /// <summary>
    /// The mean sample of each place of the 2x2 pattern that starts at the active area's corner, over <paramref name="areas"/>,
    /// rounded down as dcraw does: four numbers, row by row. Null when the areas hold no sample of a place or, all places
    /// together, as many zeros as samples of the first one: such pixels were never read out.
    /// </summary>
    /// <param name="frame">A frame of one channel, already decoded.</param>
    /// <param name="activeArea">The lit part, whose corner the pattern counts from.</param>
    /// <param name="areas">Covered parts in frame coordinates; each is cut to the frame.</param>
    public static int[]? Measure(RawFrame frame, RectI activeArea, ReadOnlySpan<RectI> areas)
    {
        const int Places = 4;
        Span<long> sums = stackalloc long[Places];
        Span<long> counts = stackalloc long[Places];
        sums.Clear();
        counts.Clear();
        long zeros = 0;
        foreach (RectI area in areas)
        {
            RectI covered = RectI.Intersect(area, new RectI(0, 0, frame.Width, frame.Height));
            if (covered.IsEmpty)
                continue;

            for (int y = covered.Y; y < covered.Bottom; y++)
            {
                ReadOnlySpan<ushort> row = frame.Row(y);
                int placeRow = (y - activeArea.Y & 1) * 2;
                for (int x = covered.X; x < covered.Right; x++)
                {
                    int place = placeRow | (x - activeArea.X & 1);
                    sums[place] += row[x];
                    counts[place]++;
                    zeros += row[x] == 0 ? 1 : 0;
                }
            }
        }

        if (counts.Contains(0) || zeros >= counts[0])
            return null;

        int[] means = new int[Places];
        for (int place = 0; place < Places; place++)
            means[place] = (int)(sums[place] / counts[place]);
        return means;
    }
}
