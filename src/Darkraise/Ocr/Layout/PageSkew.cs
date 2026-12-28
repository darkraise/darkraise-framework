using Darkraise.Imaging.Primitives;

namespace Darkraise.Ocr.Layout;

/// <summary>
/// Finds by how much the lines of a page are not level: at the right angle, the feet of the letters fall together on few
/// heights.
/// </summary>
internal static class PageSkew
{
    private const double MaxDegrees = 12;
    private const int MaxLetters = 20000;
    private const int MaxHeights = 1 << 18;

    // How wide a strip is, in heights of a letter.
    private const int StripLetters = 25;
    private const int MaxStrips = 16;

    /// <summary>Finds the angle in degrees by which the lines fall to the right.</summary>
    internal static double Find(IReadOnlyList<RectI> letters, double letterHeight, CancellationToken cancellationToken = default)
    {
        int step = letters.Count / MaxLetters + 1;
        (double X, double Y)[] feet =
        [
            .. letters.Where((_, i) => i % step == 0).Select(letter => (letter.X + letter.Width / 2.0, (double)letter.Bottom)),
        ];
        if (feet.Length < 8)
            return 0;
        // Of a very long strip there is no telling, and it could not be turned.
        double heights = feet.Max(foot => foot.Y) + feet.Max(foot => foot.X) * Math.Tan(MaxDegrees * Math.PI / 180);
        if (heights / SizeOf(letterHeight) > MaxHeights)
            return 0;
        double best = 0;
        // Ever finer around the best angle so far.
        for (double range = MaxDegrees, fineness = 0.5; fineness > 0.01; range = fineness, fineness /= 5)
        {
            double middle = best,
                highest = Score(feet, middle, letterHeight);
            for (double degrees = middle - range; degrees <= middle + range; degrees += fineness)
            {
                cancellationToken.ThrowIfCancellationRequested();
                double score = Score(feet, degrees, letterHeight);
                if (score > highest)
                    (highest, best) = (score, degrees);
            }
        }

        return best;
    }

    // What counts as one height.
    private static double SizeOf(double letterHeight) => Math.Max(letterHeight / 6, 1);

    /// <summary>
    /// Tells how much the feet of letters fall together at an angle, in each of some strips by itself: the lines of two
    /// columns are not at the same heights.
    /// </summary>
    internal static double Score(ReadOnlySpan<(double X, double Y)> feet, double degrees, double letterHeight)
    {
        double slope = Math.Tan(degrees * Math.PI / 180),
            size = SizeOf(letterHeight),
            strip = StripLetters * Math.Max(letterHeight, 1);
        double least = double.MaxValue,
            most = double.MinValue,
            right = 0;
        foreach ((double x, double y) in feet)
        {
            least = Math.Min(least, y - x * slope);
            most = Math.Max(most, y - x * slope);
            right = Math.Max(right, x);
        }

        int strips = Math.Min((int)(right / strip) + 1, MaxStrips),
            heights = (int)((most - least) / size) + 2;
        strip = Math.Max(strip, (right + 1) / strips);
        var counts = new double[strips * heights];
        foreach ((double x, double y) in feet)
        {
            // Shared between two heights, so that nothing jumps when the angle changes a little.
            double place = (y - x * slope - least) / size;
            int at = (int)place,
                first = (int)(x / strip) * heights;
            counts[first + at] += at + 1 - place;
            counts[first + at + 1] += place - at;
        }

        double score = 0;
        foreach (double count in counts)
            score += count * count;
        return score;
    }
}
