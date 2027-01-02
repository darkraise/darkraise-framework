using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>
/// Retargeting between skeletons whose rest poses differ (a T-pose library on an A-pose body): each mapped bone is
/// turned to point where its source bone points in the model's space, keeping the source bone's twist about its own
/// length, instead of copying its turn from rest, which would carry the difference of the rest poses into every frame.
/// Skeletons that look different ways are first turned about the model's Y to look the same way, by the line from one hip to
/// the other.
/// </summary>
public static class PoseRetarget
{
    /// <summary>
    /// The clip sampled at <paramref name="framesPerSecond"/> and played on <paramref name="target"/>: a rotation channel
    /// for each mapped target bone, and a translation for the hips, moved from rest as the source's are, scaled by
    /// the ratio of the hips' heights.
    /// </summary>
    /// <param name="clip">A clip of <paramref name="source"/>.</param>
    /// <param name="source">The skeleton the clip was made for.</param>
    /// <param name="target">The skeleton to play it on.</param>
    /// <param name="map">Source node → target node, for the bones that correspond.</param>
    /// <param name="sourceHips">The source's hips node.</param>
    /// <param name="targetHips">The target's hips node.</param>
    /// <param name="framesPerSecond">How often the clip is sampled.</param>
    /// <param name="name">The new clip's name, or null to keep the clip's.</param>
    public static ModelAnimation Retarget(
        ModelAnimation clip,
        Model source,
        Model target,
        IReadOnlyDictionary<int, int> map,
        int sourceHips,
        int targetHips,
        float framesPerSecond = 30,
        string? name = null
    )
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(map);
        int frames = Math.Max(2, (int)MathF.Ceiling(clip.Duration * framesPerSecond) + 1);
        var times = new float[frames];
        for (int f = 0; f < frames; f++)
            times[f] = Math.Min(clip.Duration, f / framesPerSecond);

        Matrix4x4[] sourceRest = EditTools.RestWorld(source);
        Matrix4x4[] targetRest = EditTools.RestWorld(target);
        var targetToSource = new Dictionary<int, int>();
        foreach ((int s, int t) in map)
        {
            if ((uint)s < (uint)source.Nodes.Count && (uint)t < (uint)target.Nodes.Count && target.Nodes[t].Rest is not null)
                targetToSource.TryAdd(t, s);
        }

        // A bone of a limb or a neck points toward its one mapped child; a bone that branches (the hips, a chest with
        // its shoulders) has no one direction and takes the source's turn as it is.
        var direction = new Dictionary<int, (int SourceChild, int TargetChild)>();
        foreach ((int t, int s) in targetToSource)
        {
            var found = new List<(int SourceChild, int TargetChild)>();
            foreach (int child in target.Nodes[t].Children)
            {
                foreach (int below in Descendants(target, child).Prepend(child))
                {
                    if (targetToSource.TryGetValue(below, out int sourceChild) && IsBelow(source, sourceChild, s))
                    {
                        found.Add((sourceChild, below));
                        break;
                    }
                }
            }

            if (found.Count == 1)
                direction[t] = found[0];
        }

        Quaternion facing = Facing(target, sourceRest, targetRest, targetToSource, targetHips);
        int[] order = [.. HierarchyOrder(target)];
        var local = new Matrix4x4[source.Nodes.Count];
        var world = new Matrix4x4[source.Nodes.Count];
        var rotations = new Dictionary<int, float[]>();
        foreach (int t in targetToSource.Keys)
            rotations[t] = new float[frames * 4];
        float[] hipsTranslation = new float[frames * 3];
        float hipsRatio =
            MathF.Abs(sourceRest[sourceHips].Translation.Y) > 1e-4f
                ? targetRest[targetHips].Translation.Y / sourceRest[sourceHips].Translation.Y
                : 1;
        var targetWorldRotation = new Quaternion[target.Nodes.Count];
        for (int f = 0; f < frames; f++)
        {
            ModelPose.Sample(source, clip, times[f], local);
            ModelPose.World(source, local, world);
            foreach (int t in order)
            {
                int parent = target.Nodes[t].Parent;
                Quaternion parentRotation = parent >= 0 ? targetWorldRotation[parent] : Quaternion.Identity;
                Quaternion restLocal = target.Nodes[t].Rest is { } r ? r.Rotation : Quaternion.Identity;
                if (!targetToSource.TryGetValue(t, out int s))
                {
                    targetWorldRotation[t] = Quaternion.Normalize(parentRotation * restLocal);
                    continue;
                }

                Quaternion targetRestWorld = Rotation(targetRest[t]);
                Quaternion turn = Quaternion.Normalize(
                    facing * Rotation(world[s]) * Quaternion.Inverse(Rotation(sourceRest[s])) * Quaternion.Inverse(facing)
                );
                Quaternion wanted;
                if (direction.TryGetValue(t, out (int SourceChild, int TargetChild) d))
                {
                    Vector3 sourceRestDirection = Vector3.Transform(
                        Unit(sourceRest[d.SourceChild].Translation - sourceRest[s].Translation),
                        facing
                    );
                    Vector3 sourceDirection = Vector3.Transform(
                        Unit(world[d.SourceChild].Translation - world[s].Translation),
                        facing
                    );
                    Vector3 targetRestDirection = Unit(targetRest[d.TargetChild].Translation - targetRest[t].Translation);
                    // Laid along the source's bone at rest and then turned as that is, twist and all; what is left is that the
                    // source's child may not stay at the end of its bone.
                    wanted = Quaternion.Normalize(
                        FromTo(Vector3.Transform(sourceRestDirection, turn), sourceDirection)
                            * turn
                            * FromTo(targetRestDirection, sourceRestDirection)
                            * targetRestWorld
                    );
                }
                else
                {
                    wanted = Quaternion.Normalize(turn * targetRestWorld);
                }

                targetWorldRotation[t] = wanted;
                Quaternion localRotation = Quaternion.Normalize(Quaternion.Inverse(parentRotation) * wanted);
                float[] values = rotations[t];
                values[(f * 4) + 0] = localRotation.X;
                values[(f * 4) + 1] = localRotation.Y;
                values[(f * 4) + 2] = localRotation.Z;
                values[(f * 4) + 3] = localRotation.W;
            }

            // The hips move from rest as the source's do, in the hips' parent space, scaled to the target's height.
            Vector3 moved =
                Vector3.Transform(world[sourceHips].Translation - sourceRest[sourceHips].Translation, facing) * hipsRatio;
            int hipsParent = target.Nodes[targetHips].Parent;
            Vector3 inParent =
                hipsParent >= 0 && Matrix4x4.Invert(targetRest[hipsParent], out Matrix4x4 inverse)
                    ? Vector3.TransformNormal(moved, inverse)
                    : moved;
            Vector3 hips = (target.Nodes[targetHips].Rest?.Translation ?? Vector3.Zero) + inParent;
            hipsTranslation[f * 3] = hips.X;
            hipsTranslation[(f * 3) + 1] = hips.Y;
            hipsTranslation[(f * 3) + 2] = hips.Z;
        }

        var channels = new List<AnimationChannel>();
        foreach ((int t, float[] values) in rotations.OrderBy(r => r.Key))
            channels.Add(
                new AnimationChannel
                {
                    Node = t,
                    Path = AnimationPath.Rotation,
                    Interpolation = AnimationInterpolation.Linear,
                    Times = times,
                    Values = values,
                }
            );
        channels.Add(
            new AnimationChannel
            {
                Node = targetHips,
                Path = AnimationPath.Translation,
                Interpolation = AnimationInterpolation.Linear,
                Times = times,
                Values = hipsTranslation,
            }
        );
        return new ModelAnimation
        {
            Name = name ?? clip.Name,
            Channels = channels,
            Rate = clip.Rate,
        };
    }

    /// <summary>The angle between two bones' directions at rest, in degrees: how far apart two rest poses are.</summary>
    public static float RestAngle(Model source, int sourceBone, int sourceChild, Model target, int targetBone, int targetChild)
    {
        Matrix4x4[] s = EditTools.RestWorld(source);
        Matrix4x4[] t = EditTools.RestWorld(target);
        Vector3 a = Unit(s[sourceChild].Translation - s[sourceBone].Translation);
        Vector3 b = Unit(t[targetChild].Translation - t[targetBone].Translation);
        return MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1, 1)) * 180 / MathF.PI;
    }

    private static Quaternion Rotation(Matrix4x4 m) =>
        Matrix4x4.Decompose(m, out _, out Quaternion q, out _) ? Quaternion.Normalize(q) : Quaternion.Identity;

    private static Vector3 Unit(Vector3 v) => v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : Vector3.UnitY;

    private static Quaternion FromTo(Vector3 from, Vector3 to)
    {
        float dot = Math.Clamp(Vector3.Dot(from, to), -1, 1);
        if (dot > 0.999999f)
            return Quaternion.Identity;
        Vector3 axis = Vector3.Cross(from, to);
        if (axis.LengthSquared() < 1e-12f)
            axis = MathF.Abs(from.X) < 0.9f ? Vector3.Cross(from, Vector3.UnitX) : Vector3.Cross(from, Vector3.UnitY);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(dot));
    }

    // What turns the source about Y to look where the target looks. The hips' line runs between the two bones that hang on the
    // hips and are farthest apart, seen from above.
    private static Quaternion Facing(
        Model target,
        Matrix4x4[] sourceRest,
        Matrix4x4[] targetRest,
        Dictionary<int, int> targetToSource,
        int targetHips
    )
    {
        int[] legs =
        [
            .. targetToSource.Keys.Where(t =>
                IsBelow(target, t, targetHips)
                && !targetToSource.Keys.Any(o => IsBelow(target, o, targetHips) && IsBelow(target, t, o))
            ),
        ];
        (float most, float turn) = (1e-4f, 0);
        foreach (int a in legs)
        {
            foreach (int b in legs)
            {
                Vector3 own = targetRest[b].Translation - targetRest[a].Translation;
                Vector3 its = sourceRest[targetToSource[b]].Translation - sourceRest[targetToSource[a]].Translation;
                float across = MathF.Min(new Vector2(own.X, own.Z).Length(), new Vector2(its.X, its.Z).Length());
                if (a < b && across > most)
                    (most, turn) = (across, MathF.Atan2(its.Z, its.X) - MathF.Atan2(own.Z, own.X));
            }
        }

        return Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn);
    }

    private static IEnumerable<int> Descendants(Model model, int node)
    {
        var queue = new Queue<int>(model.Nodes[node].Children);
        while (queue.Count > 0)
        {
            int next = queue.Dequeue();
            yield return next;
            foreach (int child in model.Nodes[next].Children)
                queue.Enqueue(child);
        }
    }

    private static bool IsBelow(Model model, int node, int ancestor)
    {
        for (int p = model.Nodes[node].Parent; p >= 0; p = model.Nodes[p].Parent)
        {
            if (p == ancestor)
                return true;
        }

        return false;
    }

    private static IEnumerable<int> HierarchyOrder(Model model)
    {
        var queue = new Queue<int>(Enumerable.Range(0, model.Nodes.Count).Where(n => model.Nodes[n].Parent < 0));
        while (queue.Count > 0)
        {
            int node = queue.Dequeue();
            yield return node;
            foreach (int child in model.Nodes[node].Children)
                queue.Enqueue(child);
        }
    }
}
