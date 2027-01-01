using System.Numerics;

namespace Darkraise.Models;

/// <summary>A node's transform as translation, rotation and scale, the parts an animation channel replaces.</summary>
/// <param name="Translation">The translation.</param>
/// <param name="Rotation">The rotation, a unit quaternion.</param>
/// <param name="Scale">The scale.</param>
public readonly record struct NodeTransform(Vector3 Translation, Quaternion Rotation, Vector3 Scale)
{
    /// <summary>No translation, no rotation and a scale of 1.</summary>
    public static NodeTransform Identity => new(Vector3.Zero, Quaternion.Identity, Vector3.One);

    /// <summary>The transform as a matrix for row vectors: scale, then rotation, then translation.</summary>
    public Matrix4x4 ToMatrix() =>
        Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Translation);
}

/// <summary>
/// A skin: the joints that deform the meshes of the nodes using it, and the matrices that bring the meshes from their
/// bind pose into each joint's space.
/// </summary>
public sealed class ModelSkin
{
    /// <summary>The skin's name, or null when it has none.</summary>
    public string? Name { get; init; }

    /// <summary>The joints' node indices; a vertex's joint numbers are positions in this list.</summary>
    public IReadOnlyList<int> Joints { get; init; } = [];

    /// <summary>One inverse bind matrix per joint, for row vectors (identity when the file gives none).</summary>
    public IReadOnlyList<Matrix4x4> InverseBindMatrices { get; init; } = [];

    /// <summary>The node at the skeleton's root, or null when the file names none.</summary>
    public int? Skeleton { get; init; }
}

/// <summary>A vertex's four strongest joint influences: joint numbers in its skin and their weights, which sum to 1.</summary>
/// <param name="Joint0">The first joint.</param>
/// <param name="Joint1">The second joint.</param>
/// <param name="Joint2">The third joint.</param>
/// <param name="Joint3">The fourth joint.</param>
/// <param name="Weights">The four joints' weights, in the same order.</param>
public readonly record struct JointInfluences(ushort Joint0, ushort Joint1, ushort Joint2, ushort Joint3, Vector4 Weights);

/// <summary>
/// An animation clip: channels that move nodes' translations, rotations and scales, and their meshes' morph target
/// weights, over time.
/// </summary>
public sealed class ModelAnimation
{
    /// <summary>The clip's name, or null when it has none.</summary>
    public string? Name { get; init; }

    /// <summary>The clip's channels.</summary>
    public IReadOnlyList<AnimationChannel> Channels { get; init; } = [];

    /// <summary>
    /// How many frames a second the clip was made in, when its file says so; an FBX file does, a glTF file never.
    /// <see cref="FramesPerSecond"/> gives an answer for every clip.
    /// </summary>
    public double? Rate { get; init; }

    /// <summary>The clip's length in seconds: the last key time of any channel, or 0.</summary>
    public float Duration => Channels.Count == 0 ? 0 : Channels.Max(channel => channel.Times.Span[^1]);

    /// <summary>
    /// How many frames a second the clip has: <see cref="Rate"/>, or without one the first of 30, 24, 25, 50 and 60 on
    /// whose frames every key lies, counted from the first key.
    /// </summary>
    /// <returns>The rate, and false when the file says none and the keys lie on no such frames: then it is 30.</returns>
    public (double Rate, bool IsKnown) FramesPerSecond()
    {
        if (Rate is double rate)
            return (rate, true);
        float first = float.PositiveInfinity;
        foreach (AnimationChannel channel in Channels)
        {
            foreach (float time in channel.Times.Span)
                first = MathF.Min(first, time);
        }

        foreach (double usual in (ReadOnlySpan<double>)[30, 24, 25, 50, 60])
        {
            if (Channels.All(channel => LiesOn(channel.Times.Span, first, usual)))
                return (usual, true);
        }

        return (30, false);
    }

    private static bool LiesOn(ReadOnlySpan<float> times, float first, double rate)
    {
        foreach (float time in times)
        {
            double frame = ((double)time - first) * rate;
            // Near a whole one, or as near as a single number holds a time that far from 0.
            double near = Math.Max(0.01, 2 * rate * (MathF.BitIncrement(MathF.Abs(time)) - MathF.Abs(time)));
            if (!(Math.Abs(frame - Math.Round(frame)) <= near))
                return false;
        }

        return true;
    }
}

/// <summary>Which part of a node a channel moves: a part of its transform, or its mesh's morph target weights.</summary>
public enum AnimationPath
{
    /// <summary>The translation; three values per key.</summary>
    Translation,

    /// <summary>The rotation; four values per key, a quaternion as X, Y, Z, W.</summary>
    Rotation,

    /// <summary>The scale; three values per key.</summary>
    Scale,

    /// <summary>
    /// The morph target weights of the node's mesh; one value per target of the mesh
    /// (<see cref="ModelMesh.TargetCount"/>) per key.
    /// </summary>
    Weights,
}

/// <summary>How a channel's value moves between two keys.</summary>
public enum AnimationInterpolation
{
    /// <summary>A straight line; a rotation by spherical interpolation.</summary>
    Linear,

    /// <summary>The earlier key's value until the next key.</summary>
    Step,

    /// <summary>A cubic Hermite spline; each key holds an in-tangent, a value and an out-tangent.</summary>
    CubicSpline,
}

/// <summary>One animated part of one node.</summary>
public sealed class AnimationChannel
{
    /// <summary>The node moved.</summary>
    public int Node { get; init; }

    /// <summary>The part of it moved.</summary>
    public AnimationPath Path { get; init; }

    /// <summary>How values move between keys.</summary>
    public AnimationInterpolation Interpolation { get; init; }

    /// <summary>The key times in seconds, increasing; at least one.</summary>
    public ReadOnlyMemory<float> Times { get; init; }

    /// <summary>
    /// The keys' values, key after key: three floats per key for a translation or a scale, four for a rotation, one per
    /// morph target of the node's mesh for weights, and three times as many (in-tangent, value, out-tangent) for a
    /// cubic spline.
    /// </summary>
    public ReadOnlyMemory<float> Values { get; init; }
}
