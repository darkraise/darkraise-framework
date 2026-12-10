using System.Numerics;

namespace Darkraise.Models;

/// <summary>
/// Poses a model: samples a clip into each node's local transform, composes the world transforms, and deforms skinned
/// primitives by linear-blend skinning. A skinned primitive's deformed vertices are in the model's space: the transform
/// of the node that places it is not applied to them.
/// </summary>
public static class ModelPose
{
    /// <summary>
    /// Writes every node's local transform at <paramref name="time"/> seconds into <paramref name="local"/>: a node the
    /// clip moves takes its rest pose with the moved parts replaced; any other node keeps its transform. A time before
    /// a channel's first key holds that key, and after its last key the last.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="clip">The clip, or null for the model's own transforms.</param>
    /// <param name="time">The time in seconds.</param>
    /// <param name="local">One transform per node.</param>
    public static void Sample(Model model, ModelAnimation? clip, float time, Span<Matrix4x4> local)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfLessThan(local.Length, model.Nodes.Count, nameof(local));
        for (int i = 0; i < model.Nodes.Count; i++)
            local[i] = model.Nodes[i].LocalTransform;
        if (clip is null || clip.Channels.Count == 0)
            return;

        // Channels of one node are applied together, from its rest pose, when its first channel is reached; a scan
        // instead of a map keeps a frame's sampling free of allocations.
        IReadOnlyList<AnimationChannel> channels = clip.Channels;
        for (int i = 0; i < channels.Count; i++)
        {
            int node = channels[i].Node;
            if ((uint)node >= (uint)model.Nodes.Count || model.Nodes[node].Rest is not { } pose || Seen(channels, i, node))
                continue;
            for (int c = i; c < channels.Count; c++)
            {
                AnimationChannel channel = channels[c];
                if (channel.Node != node)
                    continue;
                pose = channel.Path switch
                {
                    AnimationPath.Translation => pose with { Translation = Vector3At(channel, time) },
                    AnimationPath.Rotation => pose with { Rotation = RotationAt(channel, time) },
                    _ => pose with { Scale = Vector3At(channel, time) },
                };
            }

            local[node] = pose.ToMatrix();
        }
    }

    private static bool Seen(IReadOnlyList<AnimationChannel> channels, int before, int node)
    {
        for (int c = 0; c < before; c++)
            if (channels[c].Node == node)
                return true;
        return false;
    }

    private static Vector3 Vector3At(AnimationChannel channel, float time)
    {
        Span<float> value = stackalloc float[3];
        ValueAt(channel, time, 3, value);
        return new Vector3(value[0], value[1], value[2]);
    }

    private static Quaternion RotationAt(AnimationChannel channel, float time)
    {
        Span<float> value = stackalloc float[4];
        if (
            channel.Interpolation == AnimationInterpolation.Linear
            && Bracket(channel.Times.Span, time) is (int key, float s)
            && s > 0
        )
        {
            ReadOnlySpan<float> values = channel.Values.Span;
            // Quaternion.Slerp takes the shorter arc, as glTF's linear rotation does.
            return Quaternion.Normalize(Quaternion.Slerp(Rotation(values, key), Rotation(values, key + 1), s));
        }

        ValueAt(channel, time, 4, value);
        return Quaternion.Normalize(new Quaternion(value[0], value[1], value[2], value[3]));
    }

    private static Quaternion Rotation(ReadOnlySpan<float> values, int key) =>
        new(values[key * 4], values[(key * 4) + 1], values[(key * 4) + 2], values[(key * 4) + 3]);

    // The key before the time and how far the time is towards the next one, or null when the time is outside the keys.
    private static (int Key, float S)? Bracket(ReadOnlySpan<float> times, float time)
    {
        if (times.Length < 2 || !(time > times[0]) || time >= times[^1])
            return null;
        int next = times.BinarySearch(time);
        next = next >= 0 ? next + 1 : ~next;
        int key = next - 1;
        float gap = times[next] - times[key];
        return (key, gap > 0 ? (time - times[key]) / gap : 0);
    }

    private static void ValueAt(AnimationChannel channel, float time, int width, Span<float> value)
    {
        ReadOnlySpan<float> times = channel.Times.Span;
        ReadOnlySpan<float> values = channel.Values.Span;
        bool cubic = channel.Interpolation == AnimationInterpolation.CubicSpline;
        // A cubic key is in-tangent, value, out-tangent: its value is the middle third.
        int stride = cubic ? width * 3 : width;
        int offset = cubic ? width : 0;
        if (Bracket(times, time) is not (int key, float s))
        {
            int held = time > times[0] ? times.Length - 1 : 0;
            values.Slice((held * stride) + offset, width).CopyTo(value);
            return;
        }

        ReadOnlySpan<float> v0 = values.Slice((key * stride) + offset, width);
        ReadOnlySpan<float> v1 = values.Slice(((key + 1) * stride) + offset, width);
        switch (channel.Interpolation)
        {
            case AnimationInterpolation.Step:
                v0.CopyTo(value);
                break;
            case AnimationInterpolation.Linear:
                for (int c = 0; c < width; c++)
                    value[c] = v0[c] + ((v1[c] - v0[c]) * s);
                break;
            default:
                float gap = times[key + 1] - times[key];
                ReadOnlySpan<float> outTangent = values.Slice((key * stride) + (width * 2), width);
                ReadOnlySpan<float> inTangent = values.Slice((key + 1) * stride, width);
                float s2 = s * s;
                float s3 = s2 * s;
                float h00 = (2 * s3) - (3 * s2) + 1;
                float h10 = s3 - (2 * s2) + s;
                float h01 = (-2 * s3) + (3 * s2);
                float h11 = s3 - s2;
                for (int c = 0; c < width; c++)
                    value[c] = (h00 * v0[c]) + (h10 * gap * outTangent[c]) + (h01 * v1[c]) + (h11 * gap * inTangent[c]);
                break;
        }
    }

    /// <summary>Composes each node's local transform with its ancestors' into <paramref name="world"/>.</summary>
    /// <param name="model">The model, whose node hierarchy is followed.</param>
    /// <param name="local">One local transform per node.</param>
    /// <param name="world">One transform per node, from its space to the model's.</param>
    public static void World(Model model, ReadOnlySpan<Matrix4x4> local, Span<Matrix4x4> world)
    {
        ArgumentNullException.ThrowIfNull(model);
        int count = model.Nodes.Count;
        ArgumentOutOfRangeException.ThrowIfLessThan(local.Length, count, nameof(local));
        ArgumentOutOfRangeException.ThrowIfLessThan(world.Length, count, nameof(world));
        bool[] done = new bool[count];
        Span<int> chain = count <= 256 ? stackalloc int[count] : new int[count];
        for (int i = 0; i < count; i++)
        {
            // Walk up to the first composed ancestor, then compose back down.
            int depth = 0;
            for (int at = i; at >= 0 && !done[at]; at = model.Nodes[at].Parent)
                chain[depth++] = at;
            for (int d = depth - 1; d >= 0; d--)
            {
                int node = chain[d];
                int parent = model.Nodes[node].Parent;
                world[node] = parent >= 0 ? local[node] * world[parent] : local[node];
                done[node] = true;
            }
        }
    }

    /// <summary>Each joint's skinning matrix: its inverse bind matrix, then its world transform.</summary>
    /// <param name="skin">The skin.</param>
    /// <param name="world">Every node's world transform.</param>
    /// <param name="joints">One matrix per joint of the skin.</param>
    public static void JointMatrices(ModelSkin skin, ReadOnlySpan<Matrix4x4> world, Span<Matrix4x4> joints)
    {
        ArgumentNullException.ThrowIfNull(skin);
        ArgumentOutOfRangeException.ThrowIfLessThan(joints.Length, skin.Joints.Count, nameof(joints));
        for (int j = 0; j < skin.Joints.Count; j++)
            joints[j] = skin.InverseBindMatrices[j] * world[skin.Joints[j]];
    }

    /// <summary>A vertex's skinning matrix: its four joints' matrices weighted.</summary>
    internal static Matrix4x4 Blend(in JointInfluences at, ReadOnlySpan<Matrix4x4> joints) =>
        (joints[at.Joint0] * at.Weights.X)
        + (joints[at.Joint1] * at.Weights.Y)
        + (joints[at.Joint2] * at.Weights.Z)
        + (joints[at.Joint3] * at.Weights.W);

    /// <summary>
    /// Deforms a skinned primitive's positions and normals by its vertices' four weighted joint matrices; the normals
    /// are normalised again. A primitive without normals leaves <paramref name="normals"/> as it is.
    /// </summary>
    /// <param name="primitive">The primitive, with its influences.</param>
    /// <param name="joints">The skin's joint matrices (<see cref="JointMatrices"/>).</param>
    /// <param name="positions">One deformed position per vertex.</param>
    /// <param name="normals">One deformed normal per vertex, when the primitive has normals.</param>
    public static void Deform(
        MeshPrimitive primitive,
        ReadOnlySpan<Matrix4x4> joints,
        Span<Vector3> positions,
        Span<Vector3> normals
    )
    {
        ArgumentNullException.ThrowIfNull(primitive);
        ReadOnlySpan<Vector3> sourcePositions = primitive.Positions.Span;
        ReadOnlySpan<Vector3> sourceNormals = primitive.Normals.Span;
        ReadOnlySpan<JointInfluences> influences = primitive.Influences.Span;
        ArgumentOutOfRangeException.ThrowIfLessThan(positions.Length, sourcePositions.Length, nameof(positions));
        if (sourceNormals.Length > 0)
            ArgumentOutOfRangeException.ThrowIfLessThan(normals.Length, sourceNormals.Length, nameof(normals));
        for (int v = 0; v < sourcePositions.Length; v++)
        {
            Matrix4x4 blend = Blend(influences[v], joints);
            positions[v] = Vector3.Transform(sourcePositions[v], blend);
            if (sourceNormals.Length > 0)
            {
                Vector3 normal = Vector3.TransformNormal(sourceNormals[v], blend);
                float length = normal.Length();
                normals[v] = length > 0 ? normal / length : sourceNormals[v];
            }
        }
    }
}
