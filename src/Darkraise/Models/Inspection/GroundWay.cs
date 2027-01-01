using System.Numerics;

namespace Darkraise.Models.Inspection;

/// <summary>
/// Which way the ground goes under a clip that stays in its place. What carries a walking figure goes back under it, against the way it
/// walks; in a clip that plays backwards it goes along with it. The numbers are counts of moments, without a verdict.
/// </summary>
/// <param name="Against">In how many moments what stands on the ground clearly goes against the way of the figure, as it should.</param>
/// <param name="With">In how many moments it clearly goes along with the figure.</param>
/// <param name="Moments">How many moments were looked at. The others say neither: nothing stands, or both fit alike.</param>
public sealed record GroundWay(int Against, int With, int Moments)
{
    private const double Near = 0.01;
    private const double Slowest = 0.25;
    private const double Fastest = 2;

    /// <summary>
    /// The share of the clear moments that go along with the figure: 0 for a walk that plays forwards, 1 for one that plays backwards.
    /// Null when fewer than two moments, or fewer than a fifth of all, are clear, and when two or three are and do not agree. Null is not a
    /// good value: nothing is known then.
    /// </summary>
    public double? Share
    {
        get
        {
            int clear = Against + With;
            bool isDisputed = clear < 4 && Against > 0 && With > 0;
            return clear < 2 || clear * 5L < Moments || isDisputed ? null : (double)With / clear;
        }
    }

    /// <summary>
    /// Follows the feet of a figure that moves in its place. In each step the lowest point over all feet is what carries it, when its foot
    /// is near the ground (1 % of the height) at both ends of the step; it counts when it moves at a quarter to twice the speed of the
    /// walk.
    /// </summary>
    /// <param name="feet">Each foot with its sole in each frame, as for <see cref="FootFacts"/>.</param>
    /// <param name="walk">
    /// Which way and how fast the figure walks, in units a second; its height is ignored. With zero nothing is counted.
    /// </param>
    /// <param name="perSecond">The frames in each second.</param>
    /// <param name="height">The height of the figure, in the unit of the points.</param>
    /// <param name="ground">The height of the ground; that of the lowest sole counts when all of the clip stands higher.</param>
    /// <exception cref="ArgumentException">The points of a foot are not the same number in two frames.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A number is not finite, or <paramref name="perSecond"/> or <paramref name="height"/> is not above 0.
    /// </exception>
    public static GroundWay Of(IReadOnlyList<FootTrack> feet, Vector3 walk, double perSecond, double height, double ground = 0)
    {
        ArgumentNullException.ThrowIfNull(feet);
        if (!(perSecond > 0) || !double.IsFinite(perSecond))
            throw new ArgumentOutOfRangeException(nameof(perSecond), perSecond, "The number of frames a second is not above 0.");
        if (!(height > 0) || !double.IsFinite(height))
            throw new ArgumentOutOfRangeException(nameof(height), height, "The height is not above 0.");
        if (!double.IsFinite(ground))
            throw new ArgumentOutOfRangeException(nameof(ground), ground, "The height of the ground is not finite.");
        var level = new Vector3(walk.X, 0, walk.Z);
        double speed = level.Length();
        if (!double.IsFinite(speed))
            throw new ArgumentOutOfRangeException(nameof(walk), walk, "The walk is not finite.");
        if (feet.Any(foot => foot.Frames.Any(frame => frame.Count != foot.Frames[0].Count)))
            throw new ArgumentException("The frames of a foot have different numbers of points.", nameof(feet));
        if (feet.Count == 0 || speed == 0)
            return new GroundWay(0, 0, 0);

        Vector3 way = level / (float)speed;
        double lowest = feet.SelectMany(foot => foot.Frames).Select(Lowest).DefaultIfEmpty(double.PositiveInfinity).Min();
        double near = Math.Max(ground, lowest) + (Near * height);
        int steps = Math.Max(0, feet.Min(foot => foot.Frames.Count) - 1);
        int against = 0;
        int with = 0;
        for (int i = 0; i < steps; i++)
        {
            double least = double.PositiveInfinity;
            double moved = 0;
            foreach (FootTrack foot in feet)
            {
                IReadOnlyList<Vector3> from = foot.Frames[i];
                IReadOnlyList<Vector3> to = foot.Frames[i + 1];
                bool stands = Lowest(from) <= near && Lowest(to) <= near;
                for (int p = 0; p < from.Count; p++)
                {
                    double low = (double)from[p].Y + to[p].Y;
                    // A point that is no number is never the lowest.
                    if (!(low < least))
                        continue;
                    least = low;
                    moved = stands ? Vector3.Dot(to[p] - from[p], way) * perSecond / speed : 0;
                }
            }

            if (-moved is >= Slowest and <= Fastest)
                against++;
            else if (moved is >= Slowest and <= Fastest)
                with++;
        }

        return new GroundWay(against, with, steps);
    }

    private static double Lowest(IReadOnlyList<Vector3> points)
    {
        double lowest = double.PositiveInfinity;
        foreach (Vector3 point in points)
        {
            if (point.Y < lowest)
                lowest = point.Y;
        }
        return lowest;
    }
}
