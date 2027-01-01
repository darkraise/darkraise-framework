using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Inspection;

namespace Darkraise.Models.Polygons;

/// <summary>
/// When each foot of a figure stands in a clip. <see cref="FootFacts"/> tells for how long alone; this tells the moments, by its very
/// rule: a sole within 1 % of the height of the ground, or of the clip's lowest sole when all of it hangs higher, which does not move
/// forwards when the figure walks.
/// </summary>
/// <param name="Feet">The feet.</param>
/// <param name="PerSecond">The frames in each second that were looked at.</param>
/// <param name="StartsAt">The time of the first of them, in seconds.</param>
[Experimental("DRMODEL001")]
public sealed record StandingMoments(IReadOnlyList<StandingFoot> Feet, double PerSecond, double StartsAt)
{
    /// <summary>The longest time in which no foot stands, in seconds.</summary>
    public double LongestInTheAir
    {
        get
        {
            (int longest, int run) = (0, 0);
            for (int step = 0; step < (Feet.Count == 0 ? 0 : Feet[0].Stands.Count); step++)
            {
                run = Feet.Any(foot => foot.Stands[step]) ? 0 : run + 1;
                longest = Math.Max(longest, run);
            }

            return longest / PerSecond;
        }
    }

    /// <summary>Finds them.</summary>
    /// <param name="model">The model, which looks along +Z and has the ground at height 0.</param>
    /// <param name="clip">One of its clips. When it carries the figure along the ground, that way is used in place of <paramref name="speed"/>.</param>
    /// <param name="speed">The speed the clip is meant for, in metres a second forwards; 0 for one that stays in its place.</param>
    /// <param name="perSecond">The moments looked at in each second.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The moments. No foot at all when the model has none that could be found.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="speed"/> is not finite, or <paramref name="perSecond"/> is not above 0.</exception>
    public static StandingMoments Of(
        Model model,
        ModelAnimation clip,
        double speed = 0,
        double perSecond = 60,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(clip);
        if (!double.IsFinite(speed))
            throw new ArgumentOutOfRangeException(nameof(speed), "The speed must be finite.");
        Numbers.CheckRate(perSecond);
        ModelFeet found = ModelFeet.Of(model, clip, [], null, perSecond, cancellationToken);
        return Of(found, found.Travel ?? new Vector3(0, 0, (float)speed));
    }

    /// <summary>The same for feet that were followed already, by the way the figure goes in a second.</summary>
    internal static StandingMoments Of(ModelFeet found, Vector3 walk)
    {
        walk.Y = 0;
        double[][] lowest = [.. found.Tracks.Select(foot => foot.Frames.Select(LowestOf).ToArray())];
        double least = lowest.SelectMany(low => low).DefaultIfEmpty(double.PositiveInfinity).Min();
        double near = (double.IsFinite(least) ? Math.Max(0, least) : 0) + (0.01 * found.Height);
        return new StandingMoments(
            [
                .. found
                    .Tracks.Select(
                        (foot, f) =>
                            new StandingFoot(
                                foot.Name,
                                [
                                    .. Enumerable
                                        .Range(0, Math.Max(foot.Frames.Count - 1, 0))
                                        .Select(step =>
                                            lowest[f][step] <= near
                                            && lowest[f][step + 1] <= near
                                            && Step(foot.Frames[step], foot.Frames[step + 1]) is Vector3 way
                                            && (walk == Vector3.Zero || Vector3.Dot(way, walk) < 0)
                                        ),
                                ],
                                lowest[f]
                            )
                    )
                    .Select((foot, f) => foot with { Strays = Strayed(found, f, foot.Stands, walk) }),
            ],
            found.PerSecond,
            found.StartsAt
        );
    }

    // The farthest the point that carries a foot gets over the ground from where it came down, as a share of the height.
    private static double Strayed(ModelFeet found, int foot, IReadOnlyList<bool> stands, Vector3 walk)
    {
        (Vector3 away, double farthest) = (Vector3.Zero, 0);
        for (int step = 0; step < stands.Count; step++)
        {
            IReadOnlyList<IReadOnlyList<Vector3>> frames = found.Tracks[foot].Frames;
            away = stands[step]
                ? away + Step(frames[step], frames[step + 1])!.Value + (walk / (float)found.PerSecond)
                : Vector3.Zero;
            farthest = Math.Max(farthest, away.Length());
        }

        return found.Height > 0 ? farthest / found.Height : 0;
    }

    /// <summary>The spans of time in which a foot stands, in seconds of the clip.</summary>
    public IReadOnlyList<(double From, double To)> SpansOf(StandingFoot foot)
    {
        ArgumentNullException.ThrowIfNull(foot);
        var spans = new List<(double, double)>();
        int from = -1;
        for (int step = 0; step <= foot.Stands.Count; step++)
        {
            bool stands = step < foot.Stands.Count && foot.Stands[step];
            if (stands && from < 0)
                from = step;
            if (stands || from < 0)
                continue;
            spans.Add((StartsAt + (from / PerSecond), StartsAt + (step / PerSecond)));
            from = -1;
        }

        return spans;
    }

    /// <summary>How high the lowest point of a sole is; infinite when none is finite.</summary>
    internal static double LowestOf(IReadOnlyList<Vector3> sole) =>
        sole.Where(Numbers.IsFinite).Select(point => (double)point.Y).DefaultIfEmpty(double.PositiveInfinity).Min();

    /// <summary>What the point that carries the foot, the lowest over both frames, does between them; null when none is finite.</summary>
    internal static Vector3? Step(IReadOnlyList<Vector3> now, IReadOnlyList<Vector3> next)
    {
        (float best, Vector3? way) = (float.PositiveInfinity, null);
        for (int p = 0; p < now.Count; p++)
        {
            if (Numbers.IsFinite(now[p]) && Numbers.IsFinite(next[p]) && now[p].Y + next[p].Y < best)
                (best, way) = (now[p].Y + next[p].Y, new Vector3(next[p].X - now[p].X, 0, next[p].Z - now[p].Z));
        }

        return way;
    }
}

/// <summary>When one foot stands.</summary>
/// <param name="Name">The name of its bone.</param>
/// <param name="Stands">For each two frames that follow each other whether it stands from one to the other.</param>
/// <param name="Lowest">For each frame how high the lowest point of its sole is, in metres; infinite when none is finite.</param>
[Experimental("DRMODEL001")]
public sealed record StandingFoot(string Name, IReadOnlyList<bool> Stands, IReadOnlyList<double> Lowest)
{
    /// <summary>
    /// The farthest it gets from where it came down while it stands, as a share of the figure's height, whatever speed its slide is
    /// told by.
    /// </summary>
    public double Strays { get; init; }

    /// <summary>Which share of the clip it stands, 0 to 1.</summary>
    public double Share => Stands.Count == 0 ? 0 : (double)Stands.Count(stands => stands) / Stands.Count;
}
