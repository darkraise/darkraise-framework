using System.Numerics;

namespace Darkraise.Models.Inspection;

/// <summary>
/// The time in which a clip moves: from its first key to its last. A clip need not begin at 0, and what stands before
/// the first key is only that key held, so a measure or a film that begins at 0 would see a pause that is not in the
/// motion.
/// </summary>
/// <param name="From">The first key time of any channel, in seconds.</param>
/// <param name="To">The last key time of any channel, in seconds.</param>
public readonly record struct ClipSpan(double From, double To)
{
    // A longer clip is sampled more thinly, so that a wrong key time cannot ask for endless work.
    internal const int MostSteps = 20_000;

    /// <summary>The seconds between the first and the last key.</summary>
    public double Length => To - From;

    /// <summary>The span of a clip; both ends are 0 when it has no key with a finite time.</summary>
    /// <param name="clip">The clip.</param>
    /// <returns>The span.</returns>
    public static ClipSpan Of(ModelAnimation clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        double from = double.PositiveInfinity;
        double to = double.NegativeInfinity;
        foreach (AnimationChannel channel in clip.Channels)
        {
            foreach (float time in channel.Times.Span)
            {
                if (!float.IsFinite(time))
                    continue;
                from = Math.Min(from, time);
                to = Math.Max(to, time);
            }
        }

        return from <= to ? new ClipSpan(from, to) : new ClipSpan(0, 0);
    }

    /// <summary>
    /// Moments at an even distance, the first and the last on the ends of the span, about <paramref name="perSecond"/>
    /// for each second and never more than <paramref name="most"/> steps; one moment when the span has no length.
    /// </summary>
    internal double[] Moments(double perSecond, int most = MostSteps)
    {
        if (!(Length > 0))
            return [From];
        int steps = (int)Math.Clamp(Math.Round(Length * perSecond), 1, most);
        var moments = new double[steps + 1];
        for (int i = 0; i <= steps; i++)
            moments[i] = i == steps ? To : From + (Length * i / steps);
        return moments;
    }
}

/// <summary>
/// Reads single channels as a glTF player does, and keeps channels that no player can read away from
/// <see cref="ModelPose"/>.
/// </summary>
internal static class ClipSampling
{
    /// <summary>The numbers of one key's value, without tangents; 0 for weights of a node whose mesh has no targets.</summary>
    public static int Width(Model model, AnimationChannel channel) =>
        channel.Path switch
        {
            AnimationPath.Rotation => 4,
            AnimationPath.Weights => (uint)channel.Node < (uint)model.Nodes.Count
            && model.Nodes[channel.Node].Mesh is int mesh
            && (uint)mesh < (uint)model.Meshes.Count
                ? model.Meshes[mesh].TargetCount
                : 0,
            _ => 3,
        };

    /// <summary>The numbers of one whole key: a spline key holds two tangents too.</summary>
    public static int PerKey(AnimationChannel channel, int width) =>
        channel.Interpolation == AnimationInterpolation.CubicSpline ? width * 3 : width;

    /// <summary>Whether the channel moves a node that is there and has a value for each of its keys.</summary>
    public static bool IsSound(Model model, AnimationChannel channel)
    {
        int width = Width(model, channel);
        return (uint)channel.Node < (uint)model.Nodes.Count
            && width > 0
            && channel.Times.Length > 0
            && channel.Values.Length >= (long)channel.Times.Length * PerKey(channel, width);
    }

    /// <summary>The clip with its sound channels only; the clip itself when all are.</summary>
    public static ModelAnimation Sound(Model model, ModelAnimation clip)
    {
        bool all = true;
        foreach (AnimationChannel channel in clip.Channels)
            all &= IsSound(model, channel);
        return all
            ? clip
            : new ModelAnimation { Name = clip.Name, Channels = [.. clip.Channels.Where(channel => IsSound(model, channel))] };
    }

    /// <summary>Every node's transform in the model's space at a moment of a clip, or at rest.</summary>
    public static void World(Model model, ModelAnimation? sound, double seconds, Span<Matrix4x4> local, Span<Matrix4x4> world)
    {
        ModelPose.Sample(model, sound, (float)seconds, local);
        ModelPose.World(model, local, world);
    }

    /// <summary>A rotation channel at a moment: a straight line between two keys takes the shorter way round.</summary>
    public static Quaternion RotationAt(AnimationChannel channel, double seconds)
    {
        ReadOnlySpan<float> values = channel.Values.Span;
        if (channel.Interpolation == AnimationInterpolation.Linear)
        {
            (int key, float share) = Bracket(channel.Times.Span, seconds);
            Quaternion from = Key(values, key * 4);
            return share > 0
                ? Quaternion.Normalize(Quaternion.Slerp(from, Key(values, (key + 1) * 4), share))
                : Quaternion.Normalize(from);
        }

        Span<float> value = stackalloc float[4];
        ValueAt(channel, seconds, value);
        return Quaternion.Normalize(Key(value, 0));
    }

    /// <summary>A translation or scale channel at a moment.</summary>
    public static Vector3 VectorAt(AnimationChannel channel, double seconds)
    {
        Span<float> value = stackalloc float[3];
        ValueAt(channel, seconds, value);
        return new Vector3(value[0], value[1], value[2]);
    }

    public static Quaternion Key(ReadOnlySpan<float> values, int at) =>
        new(values[at], values[at + 1], values[at + 2], values[at + 3]);

    /// <summary>All numbers of a channel's value at a moment; <paramref name="value"/> has room for one key without tangents.</summary>
    public static void ValueAt(AnimationChannel channel, double seconds, Span<float> value)
    {
        int width = value.Length;
        ReadOnlySpan<float> times = channel.Times.Span;
        ReadOnlySpan<float> values = channel.Values.Span;
        int stride = PerKey(channel, width);
        // The value of a spline key stands between its two tangents.
        int offset = stride == width ? 0 : width;
        (int key, float s) = Bracket(times, seconds);
        ReadOnlySpan<float> from = values.Slice((key * stride) + offset, width);
        if (!(s > 0) || channel.Interpolation == AnimationInterpolation.Step)
        {
            from.CopyTo(value);
            return;
        }

        ReadOnlySpan<float> to = values.Slice(((key + 1) * stride) + offset, width);
        if (channel.Interpolation == AnimationInterpolation.Linear)
        {
            for (int c = 0; c < width; c++)
                value[c] = from[c] + ((to[c] - from[c]) * s);
            return;
        }

        float gap = times[key + 1] - times[key];
        ReadOnlySpan<float> leaving = values.Slice((key * stride) + (width * 2), width);
        ReadOnlySpan<float> arriving = values.Slice((key + 1) * stride, width);
        float s2 = s * s;
        float s3 = s2 * s;
        for (int c = 0; c < width; c++)
        {
            value[c] =
                (((2 * s3) - (3 * s2) + 1) * from[c])
                + ((s3 - (2 * s2) + s) * gap * leaving[c])
                + (((3 * s2) - (2 * s3)) * to[c])
                + ((s3 - s2) * gap * arriving[c]);
        }
    }

    // The key at or before the moment, and how far the moment is towards the next one: 0 on a key and outside the keys.
    private static (int Key, float Share) Bracket(ReadOnlySpan<float> times, double seconds)
    {
        float time = (float)seconds;
        if (times.Length < 2 || !(time > times[0]))
            return (0, 0);
        if (time >= times[^1])
            return (times.Length - 1, 0);
        int found = times.BinarySearch(time);
        int key = Math.Clamp(found >= 0 ? found : ~found - 1, 0, times.Length - 2);
        float gap = times[key + 1] - times[key];
        return (key, gap > 0 ? Math.Clamp((time - times[key]) / gap, 0, 1) : 0);
    }
}
