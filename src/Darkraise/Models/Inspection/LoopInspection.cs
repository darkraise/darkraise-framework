using System.Numerics;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Inspection;

/// <summary>Measures how well a clip loops (<see cref="LoopFacts"/>), for a model and for turns from anywhere else.</summary>
public static class LoopInspection
{
    // What counts as the same turn (degrees), place (share of the height), scale (share of itself) and weight of a shape,
    // and below which steps are only rounding. The kinds are measured each by itself, since their steps have no common unit.
    private static readonly (AnimationPath Path, double Same, double Least)[] Kinds =
    [
        (AnimationPath.Rotation, 0.5, 0.01),
        (AnimationPath.Translation, 0.001, 1e-5),
        (AnimationPath.Scale, 0.001, 1e-4),
        (AnimationPath.Weights, 0.001, 1e-4),
    ];

    /// <summary>
    /// Measures a clip of a model by the local turns, places and scales of the nodes that it moves and by the weights of
    /// their shapes. A node that ends more than
    /// a quarter of the model's height from where it began, along the ground, travels: that way is taken out first.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="clip">The clip as the reader gave it; one that was sampled again to loop has lost its fault.</param>
    /// <param name="perSecond">The moments looked at in each second.</param>
    /// <returns>The facts.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="perSecond"/> is not above 0.</exception>
    public static LoopFacts Of(Model model, ModelAnimation clip, double perSecond = 60)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(clip);
        Numbers.CheckRate(perSecond);
        ClipSpan span = ClipSpan.Of(clip);
        double[] moments = span.Moments(perSecond);
        double height = Numbers.HeightOf(ModelGeometry.Bounds(model));
        Matrix4x4[] rest = EditTools.RestWorld(model);
        var tracks = new List<Track>();
        int notFinite = 0;
        foreach (AnimationChannel channel in clip.Channels)
        {
            if (!ClipSampling.IsSound(model, channel))
            {
                notFinite++;
                continue;
            }

            string name = Numbers.NameOf(model, channel.Node);
            switch (channel.Path)
            {
                case AnimationPath.Rotation:
                    Add(Turns(channel, name, moments));
                    break;
                case AnimationPath.Translation:
                    int parent = model.Nodes[channel.Node].Parent;
                    Matrix4x4 above = (uint)parent < (uint)rest.Length ? rest[parent] : Matrix4x4.Identity;
                    Add(Places(channel, name, moments, above, height));
                    break;
                case AnimationPath.Scale:
                    Add(Scales(channel, name, moments));
                    break;
                default:
                    List<Track>? shapes = Shapes(channel, name, moments, ClipSampling.Width(model, channel));
                    if (shapes is null)
                        notFinite++;
                    else
                        tracks.AddRange(shapes);
                    break;
            }
        }

        return Judge(tracks, notFinite) with
        {
            StartsAt = span.From,
        };

        void Add(Track? track)
        {
            if (track is null)
                notFinite++;
            else
                tracks.Add(track);
        }
    }

    /// <summary>
    /// Measures a clip by the turns of its bones in each frame, for a flat skeleton or any other source. Turns that
    /// differ by whole rounds are the same. Places and scales are not looked at: a figure that jumps to another place at the
    /// seam gives no number here, and <see cref="LoopFacts.IsStill"/> only means that nothing turns.
    /// </summary>
    /// <param name="turnsPerFrame">For each frame the turn of each bone, in degrees.</param>
    /// <param name="names">The names of the bones, in the same order.</param>
    /// <returns>The facts.</returns>
    /// <exception cref="ArgumentException">A frame has another number of turns than there are names.</exception>
    public static LoopFacts Of(IReadOnlyList<IReadOnlyList<double>> turnsPerFrame, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(turnsPerFrame);
        ArgumentNullException.ThrowIfNull(names);
        if (turnsPerFrame.Any(frame => frame.Count != names.Count))
            throw new ArgumentException("Each frame needs one turn for each name.", nameof(turnsPerFrame));
        var turns = new List<Track>();
        int notFinite = 0;
        int frames = turnsPerFrame.Count;
        for (int bone = 0; bone < names.Count && frames > 1; bone++)
        {
            int at = bone;
            if (turnsPerFrame.Any(frame => !double.IsFinite(frame[at])))
            {
                notFinite++;
                continue;
            }

            var steps = new Vector3[frames - 1];
            double farthest = 0;
            for (int f = 0; f + 1 < frames; f++)
            {
                steps[f] = Between(turnsPerFrame[f][bone], turnsPerFrame[f + 1][bone]);
                farthest = Math.Max(farthest, Between(turnsPerFrame[0][bone], turnsPerFrame[f + 1][bone]).Length());
            }

            Vector3 seam = Between(turnsPerFrame[frames - 1][bone], turnsPerFrame[0][bone]);
            turns.Add(new Track(names[bone], AnimationPath.Rotation, steps, seam, farthest, 1, steps.Length - 1, 1));
        }

        return Judge(turns, notFinite);

        static Vector3 Between(double from, double to) => new(0, 0, (float)Math.IEEERemainder(to - from, 360));
    }

    private static Track? Turns(AnimationChannel channel, string name, double[] moments)
    {
        var turns = new Quaternion[moments.Length];
        for (int i = 0; i < turns.Length; i++)
        {
            turns[i] = ClipSampling.RotationAt(channel, moments[i]);
            if (!Numbers.IsFinite(turns[i]))
                return null;
        }

        var steps = new Vector3[turns.Length - 1];
        double farthest = 0;
        for (int i = 0; i < steps.Length; i++)
        {
            steps[i] = Numbers.TurnBetween(turns[i], turns[i + 1]);
            farthest = Math.Max(farthest, Numbers.TurnBetween(turns[0], turns[i + 1]).Length());
        }

        (int from, int to) = Inner(channel, moments);
        return new Track(
            name,
            channel.Path,
            steps,
            Numbers.TurnBetween(turns[^1], turns[0]),
            farthest,
            from,
            to,
            PerKey(channel, moments)
        );
    }

    private static Track? Places(AnimationChannel channel, string name, double[] moments, Matrix4x4 above, double height)
    {
        var places = new Vector3[moments.Length];
        for (int i = 0; i < places.Length; i++)
        {
            places[i] = Vector3.TransformNormal(ClipSampling.VectorAt(channel, moments[i]), above) / (float)height;
            if (!Numbers.IsFinite(places[i]))
                return null;
        }

        double farthest = Farthest(places);
        Vector3 way = places[^1] - places[0];
        way.Y = 0;
        if (way.Length() > Numbers.LeastTravel)
        {
            for (int i = 1; i < places.Length; i++)
                places[i] -= way * ((float)i / (places.Length - 1));
        }

        return Straight(channel, name, moments, places, farthest);
    }

    // As shares of the largest one, so that a node in other units is measured alike.
    private static Track? Scales(AnimationChannel channel, string name, double[] moments)
    {
        var scales = new Vector3[moments.Length];
        float largest = 0;
        for (int i = 0; i < scales.Length; i++)
        {
            scales[i] = ClipSampling.VectorAt(channel, moments[i]);
            if (!Numbers.IsFinite(scales[i]))
                return null;
            Vector3 size = Vector3.Abs(scales[i]);
            largest = Math.Max(largest, Math.Max(size.X, Math.Max(size.Y, size.Z)));
        }

        for (int i = 0; i < scales.Length && largest > 0; i++)
            scales[i] /= largest;
        return Straight(channel, name, moments, scales, Farthest(scales));
    }

    // Each shape by itself, its weight as the first of the three numbers.
    private static List<Track>? Shapes(AnimationChannel channel, string name, double[] moments, int width)
    {
        var shapes = new Vector3[width][];
        for (int s = 0; s < width; s++)
            shapes[s] = new Vector3[moments.Length];
        var value = new float[width];
        for (int i = 0; i < moments.Length; i++)
        {
            ClipSampling.ValueAt(channel, moments[i], value);
            for (int s = 0; s < width; s++)
            {
                if (!float.IsFinite(value[s]))
                    return null;
                shapes[s][i].X = value[s];
            }
        }

        return [.. shapes.Select(weights => Straight(channel, name, moments, weights, Farthest(weights)))];
    }

    private static double Farthest(Vector3[] values)
    {
        double farthest = 0;
        foreach (Vector3 value in values)
            farthest = Math.Max(farthest, Vector3.Distance(values[0], value));
        return farthest;
    }

    private static Track Straight(AnimationChannel channel, string name, double[] moments, Vector3[] values, double farthest)
    {
        var steps = new Vector3[values.Length - 1];
        for (int i = 0; i < steps.Length; i++)
            steps[i] = values[i + 1] - values[i];
        (int from, int to) = Inner(channel, moments);
        return new Track(name, channel.Path, steps, values[0] - values[^1], farthest, from, to, PerKey(channel, moments));
    }

    // The steps between the second key and the last but one. In a clip that was cut and then closed with a copy of its
    // first key the jump lies in the last of all gaps, and must not count as a usual step.
    private static (int From, int To) Inner(AnimationChannel channel, double[] moments)
    {
        ReadOnlySpan<float> times = channel.Times.Span;
        const double Rounding = 1e-6;
        if (times.Length < 4)
            return (1, moments.Length - 2);
        int from = 0;
        while (from < moments.Length - 1 && moments[from] < times[1] - Rounding)
            from++;
        int to = moments.Length - 1;
        while (to > 0 && moments[to] > times[^2] + Rounding)
            to--;
        return (from, to);
    }

    // An open clip lacks the last of its own frames, so the step at its seam spans the time between two keys and must be
    // held against steps of that time. Keys farther apart than a 12th of a second were set by hand and are no frames.
    private static double PerKey(AnimationChannel channel, double[] moments)
    {
        ReadOnlySpan<float> times = channel.Times.Span;
        if (times.Length < 2 || moments.Length < 2)
            return 1;
        var gaps = new double[times.Length - 1];
        for (int i = 0; i < gaps.Length; i++)
            gaps[i] = times[i + 1] - times[i];
        Array.Sort(gaps);
        double gap = gaps[gaps.Length / 2];
        return gap > 0 && gap <= (1.0 / 12) + 1e-3 ? gap / (moments[1] - moments[0]) : 1;
    }

    private static LoopFacts Judge(List<Track> tracks, int notFinite)
    {
        List<Track>[] ofKind = [.. Kinds.Select(kind => tracks.FindAll(track => track.Path == kind.Path))];
        bool isStill = notFinite == 0;
        bool isClosed = true;
        for (int k = 0; k < Kinds.Length; k++)
        {
            isStill &= ofKind[k].TrueForAll(track => track.Farthest < Kinds[k].Least);
            isClosed &= ofKind[k].TrueForAll(track => track.Seam.Length() < Kinds[k].Same);
        }

        if (isStill)
            return new LoopFacts(true, 0, null, true);
        double worst = 0;
        string? node = null;
        AnimationPath? path = null;
        for (int k = 0; k < Kinds.Length; k++)
        {
            (double ratio, string? at) = Worst(ofKind[k], Kinds[k].Least, isClosed);
            if (at is not null && (node is null || ratio > worst))
                (worst, node, path) = (ratio, at, Kinds[k].Path);
        }

        return new LoopFacts(isClosed, worst, node, false) { Path = path, NotFinite = notFinite };
    }

    private static (double Ratio, string? Node) Worst(List<Track> tracks, double least, bool isClosed)
    {
        double[] usual = [.. tracks.Select(track => track.Usual(isClosed))];
        // A bone that hardly moves is held against a quarter of what the liveliest one does, or its trembling would count.
        double floor = Math.Max(least, usual.Length == 0 ? 0 : usual.Max() / 4);
        double worst = 0;
        string? node = null;
        for (int i = 0; i < usual.Length; i++)
        {
            Track track = tracks[i];
            Vector3 seam = isClosed && track.Steps.Length > 0 ? track.Steps[0] - track.Steps[^1] : track.Seam;
            double ratio = seam.Length() / Math.Max(usual[i], floor);
            if (node is null || ratio > worst)
                (worst, node) = (ratio, track.Name);
        }

        return (worst, node);
    }

    /// <summary>
    /// What one bone does: its steps, the step from the last frame to the first, how far it ever goes from the first,
    /// which steps are not at the seam, and how many steps there are between two keys.
    /// </summary>
    private sealed record Track(
        string Name,
        AnimationPath Path,
        Vector3[] Steps,
        Vector3 Seam,
        double Farthest,
        int InnerFrom,
        int InnerTo,
        double StepsPerKey
    )
    {
        /// <summary>The largest usual step; for a closed clip without those at the seam, for an open one over the time between two keys.</summary>
        public double Usual(bool isClosed)
        {
            bool isInner = isClosed && InnerTo > InnerFrom;
            double largest = 0;
            for (int i = isInner ? InnerFrom : 0; i < (isInner ? InnerTo : Steps.Length); i++)
                largest = Math.Max(largest, Steps[i].Length());
            return isClosed ? largest : largest * StepsPerKey;
        }
    }
}
