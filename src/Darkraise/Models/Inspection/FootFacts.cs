using System.Numerics;

namespace Darkraise.Models.Inspection;

/// <summary>A time in which a foot is said to stand on the ground.</summary>
/// <param name="Bone">The bone of the foot, or one below it such as the toes.</param>
/// <param name="From">When it comes down, in seconds on the clock of the clip's keys.</param>
/// <param name="To">When it leaves; before <paramref name="From"/> when the foot stands over the seam of a loop.</param>
public sealed record FootContact(string Bone, double From, double To);

/// <summary>The points of one foot's sole in each frame.</summary>
/// <param name="Name">The name of the foot.</param>
/// <param name="Frames">
/// For each frame the same points in the same order; Y is up. A flat figure leaves one of the two other axes 0. The
/// frames stand at an even distance in time.
/// </param>
public sealed record FootTrack(string Name, IReadOnlyList<IReadOnlyList<Vector3>> Frames)
{
    /// <summary>Other names that a <see cref="FootContact"/> may use for this foot.</summary>
    public IReadOnlyList<string> OtherNames { get; init; } = [];
}

/// <summary>What one foot does.</summary>
/// <param name="Name">The name of the foot.</param>
/// <param name="ContactSeconds">
/// The measured contact: how long the sole is within 1 % of the figure's height of the ground and moves backwards
/// under the figure. When the figure does not go anywhere, near the ground is enough. The ground is the height it was
/// given, or that of the lowest sole of the clip when all of it stands higher.
/// </param>
/// <param name="ClaimedShare">
/// Which share of the measured contact lies in the given contacts, 0 to 1. 1 when no contact was measured, so look at
/// <paramref name="ContactSeconds"/> first.
/// </param>
/// <param name="MeanSlide">The mean slide of this foot, as in <see cref="FootFacts.MeanSlide"/>.</param>
/// <param name="WorstSlide">The worst slide of this foot, as in <see cref="FootFacts.WorstSlide"/>.</param>
/// <param name="Speed">
/// How fast the standing foot moves backwards, the middle one of all steps of the measured contact; the speed at which
/// this foot would not slide. 0 when no contact was measured.
/// </param>
public sealed record FootMeasure(
    string Name,
    double ContactSeconds,
    double ClaimedShare,
    double MeanSlide,
    double WorstSlide,
    double Speed
)
{
    /// <summary>Whether the slides were taken from the measured contact, because no given contact covers a step of this foot.</summary>
    public bool WasGuessed { get; init; }

    /// <summary>The moment of <see cref="WorstSlide"/>, in seconds.</summary>
    public double WorstAt { get; init; }
}

/// <summary>
/// How well the feet of a clip stand on the ground. For each two frames the point of the sole that carries the foot
/// (the lowest over both) is followed, not the foot as one stiff piece, since a foot rolls over its heel and toes. The
/// contact is always measured too: what a file says about it can be compared and cannot switch the measure off.
/// </summary>
/// <param name="MeanSlide">
/// How far a standing foot moves against the ground, as a mean over its contact and as a share of the walking speed;
/// the foot that does worst. Without a speed it is the farthest that a foot gets from where it came down, as a share
/// of the figure's height.
/// </param>
/// <param name="WorstSlide">The same for the worst two frames.</param>
/// <param name="Depth">How far the lowest sole goes under the ground in any frame, as a share of the figure's height.</param>
/// <param name="Lift">How far a standing foot is above the ground at most, as a share of the figure's height.</param>
/// <param name="WasGuessed">Whether at least one foot was measured over its measured contact, because none was given for it.</param>
/// <param name="WorstAt">The moment of <paramref name="WorstSlide"/>, in seconds.</param>
public sealed record FootFacts(double MeanSlide, double WorstSlide, double Depth, double Lift, bool WasGuessed, double WorstAt)
{
    /// <summary>
    /// Each foot by itself. Empty when the model has none that could be found, or a foot with no measured contact, mean
    /// that nothing was measured and not that all is well.
    /// </summary>
    public IReadOnlyList<FootMeasure> Feet { get; init; } = [];

    /// <summary>The foot with the worst slide, or null when none slides.</summary>
    public string? WorstFoot { get; init; }

    /// <summary>The bones of given contacts, and asked for as feet, that are no foot of the figure.</summary>
    public IReadOnlyList<string> UnknownBones { get; init; } = [];

    /// <summary>
    /// The speed by which the slides were measured: the given one, or that of the clip when the clip itself carries
    /// the figure along.
    /// </summary>
    public double Speed { get; init; }

    /// <summary>Points that were not finite in a frame and were left out; above 0 the rest is only a part.</summary>
    public int NotFinite { get; init; }

    /// <summary>
    /// Measures the feet of a model that looks along +Z. The sole of a foot are the points that the foot and the bones
    /// below it hold by more than half and that are at rest within 1 % of the model's height of the foot's lowest one.
    /// The ground is at height 0.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="clip">One of its clips. When it carries the figure along the ground, that way is used in place of <paramref name="speed"/>.</param>
    /// <param name="contacts">When each foot is said to stand, or null.</param>
    /// <param name="speed">The speed the clip is meant for, in metres a second forwards; 0 for one that stays in its place.</param>
    /// <param name="feet">
    /// The bones of the feet, or null to find them: the bones with "foot" in their names and those of the contacts, or
    /// without such names the bones at the lowest points.
    /// </param>
    /// <param name="perSecond">
    /// The moments looked at in each second; fewer when the clip is so long that its points would fill the memory.
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The facts.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="speed"/> is not finite, or <paramref name="perSecond"/> is not above 0.</exception>
    public static FootFacts Of(
        Model model,
        ModelAnimation clip,
        IReadOnlyList<FootContact>? contacts,
        double speed,
        IReadOnlyList<string>? feet = null,
        double perSecond = 60,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(clip);
        if (!double.IsFinite(speed))
            throw new ArgumentOutOfRangeException(nameof(speed), "The speed must be finite.");
        Numbers.CheckRate(perSecond);
        ModelFeet found = ModelFeet.Of(model, clip, contacts ?? [], feet, perSecond, cancellationToken);
        Vector3 walk = found.Travel ?? new Vector3(0, 0, (float)speed);
        FootFacts facts = Measure(found.Tracks, contacts ?? [], walk, found.PerSecond, found.Height, 0, found.StartsAt);
        return facts with { UnknownBones = [.. facts.UnknownBones.Union(found.Unknown, StringComparer.Ordinal)] };
    }

    /// <summary>
    /// Measures feet from the points of their soles, for a flat skeleton or any other source. The points are taken as
    /// the figure moves in its place; what carries it over the ground is <paramref name="walk"/>.
    /// </summary>
    /// <param name="feet">Each foot with its sole in each frame.</param>
    /// <param name="contacts">When each foot is said to stand, in seconds from the first frame on, or null.</param>
    /// <param name="walk">Which way and how fast the figure walks, in units a second; its height is ignored. Zero for a clip that stays in its place.</param>
    /// <param name="perSecond">The frames in each second.</param>
    /// <param name="height">The height of the figure, in the unit of the points.</param>
    /// <param name="ground">The height of the ground.</param>
    /// <returns>The facts.</returns>
    /// <exception cref="ArgumentException">The frames of a foot have different numbers of points.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A number is not finite, or <paramref name="perSecond"/> or <paramref name="height"/> is not above 0.
    /// </exception>
    public static FootFacts Of(
        IReadOnlyList<FootTrack> feet,
        IReadOnlyList<FootContact>? contacts,
        Vector3 walk,
        double perSecond,
        double height,
        double ground = 0
    )
    {
        ArgumentNullException.ThrowIfNull(feet);
        if (!Numbers.IsFinite(walk))
            throw new ArgumentOutOfRangeException(nameof(walk), "The walk must be finite.");
        Numbers.CheckRate(perSecond);
        if (!(height > 0) || !double.IsFinite(height))
            throw new ArgumentOutOfRangeException(nameof(height), "The height must be above 0.");
        if (!double.IsFinite(ground))
            throw new ArgumentOutOfRangeException(nameof(ground), "The ground must be finite.");
        foreach (FootTrack foot in feet)
        {
            if (foot.Frames.Any(frame => frame.Count != foot.Frames[0].Count))
                throw new ArgumentException("Each frame of a foot needs the same points.", nameof(feet));
        }

        return Measure([.. feet], contacts ?? [], walk, perSecond, height, ground, 0);
    }

    private static FootFacts Measure(
        FootTrack[] feet,
        IReadOnlyList<FootContact> contacts,
        Vector3 walk,
        double perSecond,
        double height,
        double ground,
        double startsAt
    )
    {
        walk.Y = 0;
        var soles = new Sole[feet.Length];
        for (int f = 0; f < feet.Length; f++)
            soles[f] = Sole.Of(feet[f]);
        double lowest = double.PositiveInfinity;
        foreach (Sole sole in soles)
        {
            foreach (double low in sole.Lowest)
                lowest = Math.Min(lowest, low);
        }

        // A whole clip that hangs above the ground still has a contact, which then shows how high it hangs.
        double near = (double.IsFinite(lowest) ? Math.Max(ground, lowest) : ground) + (0.01 * height);
        var measures = new FootMeasure[feet.Length];
        double lift = 0;
        for (int f = 0; f < feet.Length; f++)
        {
            FootContact[] given = [.. contacts.Where(contact => Names(feet[f], contact.Bone))];
            measures[f] = Foot(soles[f], feet[f].Name, given, walk, perSecond, height, near, startsAt, out double highest);
            lift = Math.Max(lift, (highest - ground) / height);
        }

        FootMeasure? worst = measures.MaxBy(foot => foot.WorstSlide);
        return new FootFacts(
            measures.Length == 0 ? 0 : measures.Max(foot => foot.MeanSlide),
            worst?.WorstSlide ?? 0,
            double.IsFinite(lowest) ? Math.Max(0, (ground - lowest) / height) : 0,
            lift,
            measures.Any(foot => foot.WasGuessed),
            worst?.WorstAt ?? 0
        )
        {
            Feet = measures,
            WorstFoot = worst is { WorstSlide: > 0 } ? worst.Name : null,
            UnknownBones =
            [
                .. contacts
                    .Select(contact => contact.Bone)
                    .Where(bone => !feet.Any(foot => Names(foot, bone)))
                    .Distinct(StringComparer.Ordinal),
            ],
            Speed = walk.Length(),
            NotFinite = soles.Sum(sole => sole.NotFinite),
        };
    }

    private static bool Names(FootTrack foot, string bone) =>
        string.Equals(foot.Name, bone, StringComparison.Ordinal) || foot.OtherNames.Contains(bone, StringComparer.Ordinal);

    private static FootMeasure Foot(
        Sole sole,
        string name,
        FootContact[] given,
        Vector3 walk,
        double perSecond,
        double height,
        double near,
        double startsAt,
        out double highest
    )
    {
        int steps = sole.Steps.Length;
        double length = steps / perSecond;
        double speed = walk.Length();
        var measured = new bool[steps];
        var claimed = new bool[steps];
        var backwards = new List<double>();
        int both = 0;
        for (int i = 0; i < steps; i++)
        {
            double back = speed > 0 ? -Vector3.Dot(sole.Steps[i], walk) / speed : 0;
            // A foot that swings forwards may pass near the ground: it does not stand there.
            measured[i] = sole.IsKnown[i] && sole.Lowest[i] <= near && sole.Lowest[i + 1] <= near && (speed == 0 || back > 0);
            double middle = startsAt + ((i + 0.5) / perSecond);
            claimed[i] = sole.IsKnown[i] && given.Any(contact => Covers(contact, middle, length));
            if (measured[i])
                backwards.Add(back * perSecond);
            both += measured[i] && claimed[i] ? 1 : 0;
        }

        // A given contact too short to hold a single step counts as none: it would measure nothing.
        bool isGuessed = !claimed.Contains(true);
        bool[] stands = isGuessed ? measured : claimed;
        double sum = 0;
        int count = 0;
        double worst = 0;
        double worstAt = 0;
        double farthest = 0;
        highest = double.NegativeInfinity;
        Vector3 away = Vector3.Zero;
        for (int i = 0; i < steps; i++)
        {
            if (!stands[i])
            {
                away = Vector3.Zero;
                continue;
            }

            Vector3 slide = sole.Steps[i] + (walk / (float)perSecond);
            away += slide;
            farthest = Math.Max(farthest, away.Length());
            sum += slide.Length();
            count++;
            highest = Math.Max(highest, Math.Max(sole.Lowest[i], sole.Lowest[i + 1]));
            if (slide.Length() <= worst)
                continue;
            worst = slide.Length();
            worstAt = startsAt + ((i + 0.5) / perSecond);
        }

        double unit = speed > 0 ? speed / perSecond : height;
        backwards.Sort();
        return new FootMeasure(
            name,
            backwards.Count / perSecond,
            backwards.Count == 0 ? 1 : (double)both / backwards.Count,
            (speed > 0 ? sum / Math.Max(count, 1) : farthest) / unit,
            worst / unit,
            backwards.Count == 0 ? 0 : backwards[backwards.Count / 2]
        )
        {
            WasGuessed = isGuessed,
            WorstAt = worstAt,
        };
    }

    // A loop is as long as its clip: a contact over the seam may be told from either end.
    private static bool Covers(FootContact contact, double at, double length)
    {
        return contact.To >= contact.From
            ? Holds(at) || Holds(at + length) || Holds(at - length)
            : at >= contact.From || at <= contact.To;

        bool Holds(double moment) => moment >= contact.From && moment <= contact.To;
    }

    /// <summary>A sole as numbers: how low it is in each frame, and what the point that carries it does between two.</summary>
    /// <param name="Lowest">The height of the lowest point in each frame; infinite when no point is finite.</param>
    /// <param name="Steps">Along the ground, from each frame to the next.</param>
    /// <param name="IsKnown">Whether a point was finite in both frames of a step.</param>
    /// <param name="NotFinite">The points that were left out.</param>
    private sealed record Sole(double[] Lowest, Vector3[] Steps, bool[] IsKnown, int NotFinite)
    {
        public static Sole Of(FootTrack foot)
        {
            int frames = foot.Frames.Count;
            var lowest = new double[frames];
            var steps = new Vector3[Math.Max(frames - 1, 0)];
            var isKnown = new bool[steps.Length];
            int notFinite = 0;
            for (int f = 0; f < frames; f++)
            {
                lowest[f] = double.PositiveInfinity;
                foreach (Vector3 point in foot.Frames[f])
                {
                    if (Numbers.IsFinite(point))
                        lowest[f] = Math.Min(lowest[f], point.Y);
                    else
                        notFinite++;
                }
            }

            for (int f = 0; f < steps.Length; f++)
            {
                IReadOnlyList<Vector3> now = foot.Frames[f];
                IReadOnlyList<Vector3> next = foot.Frames[f + 1];
                float best = float.PositiveInfinity;
                for (int p = 0; p < now.Count; p++)
                {
                    if (!Numbers.IsFinite(now[p]) || !Numbers.IsFinite(next[p]) || now[p].Y + next[p].Y >= best)
                        continue;
                    best = now[p].Y + next[p].Y;
                    steps[f] = new Vector3(next[p].X - now[p].X, 0, next[p].Z - now[p].Z);
                    isKnown[f] = true;
                }
            }

            return new Sole(lowest, steps, isKnown, notFinite);
        }
    }
}
