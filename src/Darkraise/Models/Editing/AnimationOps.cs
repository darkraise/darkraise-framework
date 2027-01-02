using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>How <see cref="AnimationOps.Retarget"/> moves a clip from one skeleton to another.</summary>
public sealed record RetargetOptions
{
    /// <summary>
    /// Names of source nodes and the names of the target nodes they drive, for bones the two skeletons name
    /// differently. A node not listed is matched by its own name.
    /// </summary>
    public IReadOnlyDictionary<string, string>? NameMap { get; init; }

    /// <summary>Prefixes removed from the start of both models' node names before they are compared, such as "mixamorig:".</summary>
    public IReadOnlyList<string> StripPrefixes { get; init; } = [];

    /// <summary>
    /// The name of the source's hips node, whose translation moves the whole character; null for the animated node
    /// nearest the root that has a translation channel.
    /// </summary>
    public string? HipsName { get; init; }

    /// <summary>True to keep the translation channels of nodes other than the hips; they stretch a skeleton of other proportions.</summary>
    public bool KeepTranslations { get; init; }

    /// <summary>True to keep scale channels, copied as they are.</summary>
    public bool KeepScales { get; init; }

    /// <summary>The new clip's name, or null for the source clip's.</summary>
    public string? Name { get; init; }
}

/// <summary>Edits of animation clips. A clip is never changed: each operation returns a new one.</summary>
public static class AnimationOps
{
    /// <summary>
    /// Makes a clip of <paramref name="source"/> play on <paramref name="target"/>, matching nodes by name. A rotation
    /// keeps what it does in the model's space: the bone turns from its rest pose as the source bone turns from its
    /// own, whatever the two skeletons' local axes, which for bones whose parents agree is the target's rest rotation,
    /// then the inverse of the source's, then the animated one. The hips' translation is kept as a movement from rest,
    /// scaled by the ratio of the two hips' heights above the origin (Y up). Other translations and all scales are
    /// dropped unless the options keep them. Both models must be in the same pose at rest, such as a T-pose.
    /// </summary>
    /// <param name="clip">The clip, whose channels name nodes of <paramref name="source"/>.</param>
    /// <param name="source">The model the clip was made for.</param>
    /// <param name="target">The model the clip should play on.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <returns>
    /// A clip whose channels name nodes of <paramref name="target"/>. Channels of nodes without a counterpart, or whose
    /// counterpart has no rest transform to animate, are left out.
    /// </returns>
    public static ModelAnimation Retarget(ModelAnimation clip, Model source, Model target, RetargetOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        options ??= new RetargetOptions();

        var targetByName = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < target.Nodes.Count; i++)
            if (target.Nodes[i].Name is { } name)
                targetByName.TryAdd(Strip(name, options.StripPrefixes), i);

        int[] map = new int[source.Nodes.Count];
        for (int i = 0; i < map.Length; i++)
        {
            map[i] = -1;
            if (source.Nodes[i].Name is not { } name)
                continue;
            string wanted =
                options.NameMap is not null
                && (
                    options.NameMap.TryGetValue(name, out string? mapped)
                    || options.NameMap.TryGetValue(Strip(name, options.StripPrefixes), out mapped)
                )
                    ? mapped
                    : name;
            if (
                targetByName.TryGetValue(Strip(wanted, options.StripPrefixes), out int found)
                && target.Nodes[found].Rest is not null
            )
                map[i] = found;
        }

        Matrix4x4[] sourceWorld = EditTools.RestWorld(source);
        Matrix4x4[] targetWorld = EditTools.RestWorld(target);
        Quaternion[] sourceTurn = WorldRotations(source);
        Quaternion[] targetTurn = WorldRotations(target);

        int hips = FindHips(clip, source, map, options);
        float ratio = 1;
        if (hips >= 0)
        {
            float from = MathF.Abs(sourceWorld[hips].Translation.Y);
            float to = MathF.Abs(targetWorld[map[hips]].Translation.Y);
            if (!(from > 1e-6f && to > 1e-6f))
            {
                // Hips at the origin's height say nothing: compare how tall the matched skeletons stand instead.
                float fromLow = float.PositiveInfinity;
                float fromHigh = float.NegativeInfinity;
                float toLow = float.PositiveInfinity;
                float toHigh = float.NegativeInfinity;
                for (int i = 0; i < map.Length; i++)
                {
                    if (map[i] < 0)
                        continue;
                    fromLow = MathF.Min(fromLow, sourceWorld[i].Translation.Y);
                    fromHigh = MathF.Max(fromHigh, sourceWorld[i].Translation.Y);
                    toLow = MathF.Min(toLow, targetWorld[map[i]].Translation.Y);
                    toHigh = MathF.Max(toHigh, targetWorld[map[i]].Translation.Y);
                }

                from = fromHigh - fromLow;
                to = toHigh - toLow;
            }

            if (from > 1e-6f && to > 1e-6f && float.IsFinite(to / from))
                ratio = to / from;
        }

        var channels = new List<AnimationChannel>();
        foreach (AnimationChannel channel in clip.Channels)
        {
            if ((uint)channel.Node >= (uint)map.Length || map[channel.Node] < 0 || !IsValid(channel))
                continue;
            int from = channel.Node;
            int to = map[from];
            int fromParent = source.Nodes[from].Parent;
            int toParent = target.Nodes[to].Parent;
            float[] values = channel.Values.ToArray();
            switch (channel.Path)
            {
                case AnimationPath.Rotation:
                {
                    Quaternion fromParentTurn =
                        (uint)fromParent < (uint)sourceTurn.Length ? sourceTurn[fromParent] : Quaternion.Identity;
                    Quaternion toParentTurn =
                        (uint)toParent < (uint)targetTurn.Length ? targetTurn[toParent] : Quaternion.Identity;
                    // In the order applied: the target's rest in the model's space, back out of the source's rest, the
                    // animated rotation, out of the source parent's frame and into the target parent's.
                    Quaternion before = Quaternion.Concatenate(targetTurn[to], Quaternion.Inverse(sourceTurn[from]));
                    Quaternion after = Quaternion.Concatenate(fromParentTurn, Quaternion.Inverse(toParentTurn));
                    bool cubic = channel.Interpolation == AnimationInterpolation.CubicSpline;
                    Quaternion previous = default;
                    for (int i = 0; i + 3 < values.Length; i += 4)
                    {
                        var value = new Quaternion(values[i], values[i + 1], values[i + 2], values[i + 3]);
                        value = Quaternion.Concatenate(Quaternion.Concatenate(before, value), after);
                        bool isValue = !cubic || (i / 4) % 3 == 1;
                        if (isValue)
                        {
                            value = Quaternion.Normalize(value);
                            // Keys stay on one side of the sphere so that interpolation takes the short way.
                            if (!cubic && i > 0 && Quaternion.Dot(previous, value) < 0)
                                value = Quaternion.Negate(value);
                            previous = value;
                        }

                        (values[i], values[i + 1], values[i + 2], values[i + 3]) = (value.X, value.Y, value.Z, value.W);
                    }

                    break;
                }
                case AnimationPath.Translation:
                {
                    if (from != hips && !options.KeepTranslations)
                        continue;
                    // A movement from rest, carried through the model's space into the target parent's frame.
                    Matrix4x4 outOf = (uint)fromParent < (uint)sourceWorld.Length ? sourceWorld[fromParent] : Matrix4x4.Identity;
                    Matrix4x4 into =
                        (uint)toParent < (uint)targetWorld.Length
                        && Matrix4x4.Invert(targetWorld[toParent], out Matrix4x4 inverse)
                            ? inverse
                            : Matrix4x4.Identity;
                    Matrix4x4 carry = outOf * into;
                    Vector3 fromRest = source.Nodes[from].Rest?.Translation ?? source.Nodes[from].LocalTransform.Translation;
                    Vector3 toRest = target.Nodes[to].Rest!.Value.Translation;
                    bool cubic = channel.Interpolation == AnimationInterpolation.CubicSpline;
                    for (int i = 0; i + 2 < values.Length; i += 3)
                    {
                        var value = new Vector3(values[i], values[i + 1], values[i + 2]);
                        bool isValue = !cubic || (i / 3) % 3 == 1;
                        value = Vector3.TransformNormal(isValue ? value - fromRest : value, carry) * ratio;
                        if (isValue)
                            value += toRest;
                        (values[i], values[i + 1], values[i + 2]) = (value.X, value.Y, value.Z);
                    }

                    break;
                }
                default:
                    if (!options.KeepScales)
                        continue;
                    break;
            }

            channels.Add(With(channel, to, channel.Interpolation, channel.Times, values));
        }

        return new ModelAnimation
        {
            Name = options.Name ?? clip.Name,
            Channels = channels,
            Rate = clip.Rate,
        };
    }

    private static string Strip(string name, IReadOnlyList<string> prefixes)
    {
        foreach (string prefix in prefixes)
            if (!string.IsNullOrEmpty(prefix) && name.StartsWith(prefix, StringComparison.Ordinal))
                return name[prefix.Length..];
        return name;
    }

    private static int FindHips(ModelAnimation clip, Model source, int[] map, RetargetOptions options)
    {
        if (options.HipsName is { } wanted)
        {
            for (int i = 0; i < map.Length; i++)
                if (
                    map[i] >= 0
                    && source.Nodes[i].Name is { } name
                    && Strip(name, options.StripPrefixes) == Strip(wanted, options.StripPrefixes)
                )
                    return i;
            return -1;
        }

        int best = -1;
        int bestDepth = int.MaxValue;
        foreach (AnimationChannel channel in clip.Channels)
        {
            if (channel.Path != AnimationPath.Translation || (uint)channel.Node >= (uint)map.Length || map[channel.Node] < 0)
                continue;
            int depth = 0;
            for (
                int at = source.Nodes[channel.Node].Parent;
                (uint)at < (uint)map.Length && depth <= map.Length;
                at = source.Nodes[at].Parent
            )
                depth++;
            if (depth < bestDepth)
            {
                best = channel.Node;
                bestDepth = depth;
            }
        }

        return best;
    }

    // Each node's rotation in the model's space at rest, from the rotations alone.
    private static Quaternion[] WorldRotations(Model model)
    {
        int count = model.Nodes.Count;
        var result = new Quaternion[count];
        var state = new byte[count];
        var chain = new Stack<int>();
        for (int i = 0; i < count; i++)
        {
            for (int at = i; (uint)at < (uint)count && state[at] == 0; at = model.Nodes[at].Parent)
            {
                state[at] = 1;
                chain.Push(at);
            }

            while (chain.Count > 0)
            {
                int node = chain.Pop();
                int parent = model.Nodes[node].Parent;
                Quaternion local =
                    (model.Nodes[node].Rest ?? ModelGeometry.TryDecompose(model.Nodes[node].LocalTransform))?.Rotation
                    ?? Quaternion.Identity;
                result[node] =
                    (uint)parent < (uint)count && state[parent] == 2
                        ? Quaternion.Normalize(Quaternion.Concatenate(local, result[parent]))
                        : local;
                state[node] = 2;
            }
        }

        return result;
    }

    /// <summary>
    /// The part of a clip from <paramref name="start"/> to <paramref name="end"/> seconds, starting at time 0. Each
    /// channel gets a key at both ends holding the value it had there, so the trimmed clip plays exactly as that part
    /// of the original did.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="start">The first second kept.</param>
    /// <param name="end">The last second kept; more than <paramref name="start"/>.</param>
    /// <returns>The trimmed clip.</returns>
    public static ModelAnimation Trim(ModelAnimation clip, float start, float end)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (!(start >= 0) || !float.IsFinite(start))
            throw new ArgumentOutOfRangeException(nameof(start), "The start must be zero or more.");
        if (!(end > start) || !float.IsFinite(end))
            throw new ArgumentOutOfRangeException(nameof(end), "The end must be after the start.");
        var channels = new List<AnimationChannel>();
        Span<float> key = stackalloc float[12];
        foreach (AnimationChannel channel in clip.Channels)
        {
            if (!IsValid(channel))
                continue;
            int stride = Stride(channel);
            ReadOnlySpan<float> times = channel.Times.Span;
            ReadOnlySpan<float> values = channel.Values.Span;
            var newTimes = new List<float>();
            var newValues = new List<float>();
            KeyAt(channel, start, key[..stride]);
            newTimes.Add(0);
            newValues.AddRange((ReadOnlySpan<float>)key[..stride]);
            for (int k = 0; k < times.Length; k++)
            {
                if (!(times[k] > start && times[k] < end))
                    continue;
                newTimes.Add(times[k] - start);
                newValues.AddRange(values.Slice(k * stride, stride));
            }

            KeyAt(channel, end, key[..stride]);
            float last = end - start;
            if (last > newTimes[^1])
            {
                newTimes.Add(last);
                newValues.AddRange((ReadOnlySpan<float>)key[..stride]);
            }

            channels.Add(With(channel, channel.Node, channel.Interpolation, newTimes.ToArray(), newValues.ToArray()));
        }

        return new ModelAnimation
        {
            Name = clip.Name,
            Channels = channels,
            Rate = clip.Rate,
        };
    }

    /// <summary>
    /// Samples every channel at a fixed rate from 0 to the clip's duration, the last key exactly at the duration so
    /// that the clip keeps its length. Curves become straight lines between samples (stepped channels stay stepped),
    /// and rotation keys stay on one side so that interpolation takes the short way.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="framesPerSecond">The number of keys per second.</param>
    /// <param name="loop">True to make the last key equal the first, so that the clip repeats without a jump.</param>
    /// <returns>The resampled clip.</returns>
    public static ModelAnimation Resample(ModelAnimation clip, float framesPerSecond, bool loop = false)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (!(framesPerSecond > 0) || !float.IsFinite(framesPerSecond))
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond), "The rate must be positive.");
        float duration = clip.Channels.Where(IsValid).Select(channel => channel.Times.Span[^1]).DefaultIfEmpty(0).Max();
        if (!float.IsFinite(duration) || duration < 0)
            duration = 0;
        int steps =
            duration > 0 ? Math.Max(1, (int)Math.Min(MathF.Ceiling((duration * framesPerSecond) - 1e-4f), 10_000_000)) : 0;
        float[] times = new float[steps + 1];
        for (int i = 0; i <= steps; i++)
            times[i] = i == steps ? duration : MathF.Min(i / framesPerSecond, duration);
        // The last step may be shorter than the others, but never empty.
        if (steps > 0 && times[steps - 1] >= duration)
            times[steps - 1] = (times[Math.Max(steps - 2, 0)] + duration) / 2;

        var channels = new List<AnimationChannel>();
        Span<float> value = stackalloc float[4];
        foreach (AnimationChannel channel in clip.Channels)
        {
            if (!IsValid(channel))
                continue;
            int width = Width(channel.Path);
            float[] values = new float[times.Length * width];
            for (int i = 0; i < times.Length; i++)
            {
                Sample(channel, loop && i == steps && steps > 0 ? times[0] : times[i], value[..width], out _);
                if (channel.Path == AnimationPath.Rotation && i > 0)
                {
                    float dot = 0;
                    for (int c = 0; c < 4; c++)
                        dot += value[c] * values[((i - 1) * 4) + c];
                    if (dot < 0)
                        for (int c = 0; c < 4; c++)
                            value[c] = -value[c];
                }

                value[..width].CopyTo(values.AsSpan(i * width));
            }

            AnimationInterpolation interpolation =
                channel.Interpolation == AnimationInterpolation.Step
                    ? AnimationInterpolation.Step
                    : AnimationInterpolation.Linear;
            channels.Add(With(channel, channel.Node, interpolation, times, values));
        }

        return new ModelAnimation
        {
            Name = clip.Name,
            Channels = channels,
            Rate = framesPerSecond,
        };
    }

    /// <summary>The clip under another name.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="name">The new name, or null for none.</param>
    /// <returns>The renamed clip, sharing the channels.</returns>
    public static ModelAnimation Rename(ModelAnimation clip, string? name)
    {
        ArgumentNullException.ThrowIfNull(clip);
        return new ModelAnimation
        {
            Name = name,
            Channels = clip.Channels,
            Rate = clip.Rate,
        };
    }

    /// <summary>The model with other animation clips.</summary>
    /// <param name="model">The model.</param>
    /// <param name="animations">The clips; their channels must name nodes of the model.</param>
    /// <param name="append">True to add the clips after the model's own; false to replace them.</param>
    /// <returns>The model with the clips.</returns>
    public static Model WithAnimations(Model model, IEnumerable<ModelAnimation> animations, bool append = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(animations);
        ModelAnimation[] clips = [.. animations];
        foreach (ModelAnimation clip in clips)
        {
            ArgumentNullException.ThrowIfNull(clip, nameof(animations));
            if (clip.Channels.Any(channel => (uint)channel.Node >= (uint)model.Nodes.Count))
                throw new ArgumentException(
                    $"The clip '{clip.Name}' animates a node the model does not have.",
                    nameof(animations)
                );
        }

        return new ModelEdit(model) { Animations = append ? [.. model.Animations, .. clips] : clips }.Build();
    }

    /// <summary>
    /// One clip that plays <paramref name="first"/> and then <paramref name="second"/>. A node animated in only one of
    /// them holds its nearest key through the other. Where the two clips move the same part of a node with different
    /// interpolations, the joined channel is linear between the keys' values.
    /// </summary>
    /// <param name="first">The clip played first.</param>
    /// <param name="second">The clip played after it; both must be for the same model.</param>
    /// <param name="name">The joined clip's name, or null for the first clip's.</param>
    /// <returns>The joined clip.</returns>
    public static ModelAnimation Concat(ModelAnimation first, ModelAnimation second, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        float offset = first.Channels.Where(IsValid).Select(channel => channel.Times.Span[^1]).DefaultIfEmpty(0).Max();
        var channels = new List<AnimationChannel>();
        var used = new HashSet<AnimationChannel>();
        foreach (AnimationChannel channel in first.Channels)
        {
            if (!IsValid(channel))
                continue;
            AnimationChannel? other = second.Channels.FirstOrDefault(candidate =>
                candidate.Node == channel.Node
                && candidate.Path == channel.Path
                && IsValid(candidate)
                && !used.Contains(candidate)
            );
            if (other is null)
            {
                channels.Add(channel);
                continue;
            }

            used.Add(other);
            AnimationChannel head = channel;
            AnimationChannel tail = other;
            if (head.Interpolation != tail.Interpolation)
            {
                head = ValuesOnly(head);
                tail = ValuesOnly(tail);
            }

            int stride = Stride(head);
            ReadOnlySpan<float> headTimes = head.Times.Span;
            ReadOnlySpan<float> tailTimes = tail.Times.Span;
            float[] times = new float[headTimes.Length + tailTimes.Length];
            headTimes.CopyTo(times);
            for (int k = 0; k < tailTimes.Length; k++)
            {
                // Times must keep increasing: a key that would land on the one before it comes just after.
                float time = tailTimes[k] + offset;
                float previous = times[headTimes.Length + k - 1];
                times[headTimes.Length + k] = time > previous ? time : MathF.BitIncrement(previous);
            }

            float[] values = new float[times.Length * stride];
            head.Values.Span[..(headTimes.Length * stride)].CopyTo(values);
            tail.Values.Span[..(tailTimes.Length * stride)].CopyTo(values.AsSpan(headTimes.Length * stride));
            channels.Add(With(head, head.Node, head.Interpolation, times, values));
        }

        foreach (AnimationChannel channel in second.Channels)
        {
            if (!IsValid(channel) || used.Contains(channel))
                continue;
            float[] times = channel.Times.ToArray();
            for (int k = 0; k < times.Length; k++)
                times[k] += offset;
            channels.Add(With(channel, channel.Node, channel.Interpolation, times, channel.Values));
        }

        return new ModelAnimation
        {
            Name = name ?? first.Name,
            Channels = channels,
            Rate = first.Rate == second.Rate ? first.Rate : null,
        };
    }

    // A channel as linear keys: a cubic channel's tangents are dropped.
    private static AnimationChannel ValuesOnly(AnimationChannel channel)
    {
        if (channel.Interpolation != AnimationInterpolation.CubicSpline)
            return With(channel, channel.Node, AnimationInterpolation.Linear, channel.Times, channel.Values);
        int width = Width(channel.Path);
        int keys = channel.Times.Length;
        float[] values = new float[keys * width];
        ReadOnlySpan<float> source = channel.Values.Span;
        for (int k = 0; k < keys; k++)
            source.Slice((k * width * 3) + width, width).CopyTo(values.AsSpan(k * width));
        return With(channel, channel.Node, AnimationInterpolation.Linear, channel.Times, values);
    }

    private static AnimationChannel With(
        AnimationChannel channel,
        int node,
        AnimationInterpolation interpolation,
        ReadOnlyMemory<float> times,
        ReadOnlyMemory<float> values
    ) =>
        new()
        {
            Node = node,
            Path = channel.Path,
            Interpolation = interpolation,
            Times = times,
            Values = values,
        };

    private static int Width(AnimationPath path) => path == AnimationPath.Rotation ? 4 : 3;

    private static int Stride(AnimationChannel channel) =>
        channel.Interpolation == AnimationInterpolation.CubicSpline ? Width(channel.Path) * 3 : Width(channel.Path);

    // Whether the channel has a key and a whole value for every key.
    private static bool IsValid(AnimationChannel channel) =>
        channel.Times.Length > 0 && channel.Values.Length >= (long)channel.Times.Length * Stride(channel);

    /// <summary>
    /// The channel's value at a time, as the pose sampler gives it (a rotation normalised), and for a cubic channel
    /// its rate of change there.
    /// </summary>
    private static void Sample(AnimationChannel channel, float time, Span<float> value, out Vector4 rate)
    {
        rate = default;
        int width = value.Length;
        int stride = Stride(channel);
        bool cubic = channel.Interpolation == AnimationInterpolation.CubicSpline;
        int offset = cubic ? width : 0;
        ReadOnlySpan<float> times = channel.Times.Span;
        ReadOnlySpan<float> values = channel.Values.Span;
        bool rotation = channel.Path == AnimationPath.Rotation;
        if (times.Length < 2 || !(time > times[0]) || time >= times[^1])
        {
            int held = time > times[0] ? times.Length - 1 : 0;
            values.Slice((held * stride) + offset, width).CopyTo(value);
        }
        else
        {
            int next = times.BinarySearch(time);
            next = next >= 0 ? next + 1 : ~next;
            int key = next - 1;
            float gap = times[next] - times[key];
            float s = gap > 0 ? (time - times[key]) / gap : 0;
            ReadOnlySpan<float> v0 = values.Slice((key * stride) + offset, width);
            ReadOnlySpan<float> v1 = values.Slice((next * stride) + offset, width);
            switch (channel.Interpolation)
            {
                case AnimationInterpolation.Step:
                    v0.CopyTo(value);
                    break;
                case AnimationInterpolation.Linear when rotation:
                    Quaternion turned = Quaternion.Slerp(
                        new Quaternion(v0[0], v0[1], v0[2], v0[3]),
                        new Quaternion(v1[0], v1[1], v1[2], v1[3]),
                        s
                    );
                    (value[0], value[1], value[2], value[3]) = (turned.X, turned.Y, turned.Z, turned.W);
                    break;
                case AnimationInterpolation.Linear:
                    for (int c = 0; c < width; c++)
                        value[c] = v0[c] + ((v1[c] - v0[c]) * s);
                    break;
                default:
                    ReadOnlySpan<float> outTangent = values.Slice((key * stride) + (width * 2), width);
                    ReadOnlySpan<float> inTangent = values.Slice(next * stride, width);
                    float s2 = s * s;
                    float s3 = s2 * s;
                    Span<float> rates = [0, 0, 0, 0];
                    for (int c = 0; c < width; c++)
                    {
                        value[c] =
                            (((2 * s3) - (3 * s2) + 1) * v0[c])
                            + ((s3 - (2 * s2) + s) * gap * outTangent[c])
                            + (((-2 * s3) + (3 * s2)) * v1[c])
                            + ((s3 - s2) * gap * inTangent[c]);
                        rates[c] =
                            gap > 0
                                ? (
                                    (((6 * s2) - (6 * s)) * v0[c])
                                    + (((3 * s2) - (4 * s) + 1) * gap * outTangent[c])
                                    + (((-6 * s2) + (6 * s)) * v1[c])
                                    + (((3 * s2) - (2 * s)) * gap * inTangent[c])
                                ) / gap
                                : 0;
                    }

                    rate = new Vector4(rates[0], rates[1], rates[2], rates[3]);
                    break;
            }
        }

        if (rotation)
        {
            float length = MathF.Sqrt(
                (value[0] * value[0]) + (value[1] * value[1]) + (value[2] * value[2]) + (value[3] * value[3])
            );
            if (length > 0 && float.IsFinite(length))
            {
                for (int c = 0; c < 4; c++)
                    value[c] /= length;
                rate /= length;
            }
            else
            {
                (value[0], value[1], value[2], value[3]) = (0, 0, 0, 1);
                rate = default;
            }
        }
    }

    // A whole key at a time: the value, and for a cubic channel the rate of change there as both tangents, which is
    // what keeps the curve's shape on either side of a new key.
    private static void KeyAt(AnimationChannel channel, float time, Span<float> key)
    {
        int width = Width(channel.Path);
        if (channel.Interpolation != AnimationInterpolation.CubicSpline)
        {
            Sample(channel, time, key[..width], out _);
            return;
        }

        Sample(channel, time, key.Slice(width, width), out Vector4 rate);
        for (int c = 0; c < width; c++)
        {
            key[c] = rate[c];
            key[(width * 2) + c] = rate[c];
        }
    }
}
