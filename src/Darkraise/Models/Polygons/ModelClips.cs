using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Comparing;
using Darkraise.Models.Inspection;

namespace Darkraise.Models.Polygons;

/// <summary>Takes clips of a model along with its bones: each bone that something moves, in every frame.</summary>
[Experimental("DRMODEL001")]
internal static class ModelClips
{
    /// <summary>The name that stands for all clips.</summary>
    public const string All = "*";

    // A size nearer to that at rest is what single precision makes of the same.
    private const float SameSize = 1e-4f;

    // A frame is taken at a key's own time when it lies this near, in frames: a step just beside it would show the key before.
    private const double SameTime = 0.002;

    /// <summary>The names the clips of a model get in a mesh, in their order.</summary>
    public static string[] Names(Model model)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        return
        [
            .. model.Animations.Select(clip => PolygonModel.OwnName(PolygonModel.CleanName(clip.Name, "clip"), names, numbers)),
        ];
    }

    /// <summary>The first of some wished names that no clip has, or -1.</summary>
    public static int Missing(string[] names, IReadOnlyList<string> wanted)
    {
        for (int i = 0; i < wanted.Count; i++)
        {
            if (wanted[i] != All && !names.Contains(wanted[i], StringComparer.Ordinal))
                return i;
        }

        return -1;
    }

    /// <summary>What to say of a name that no clip has.</summary>
    public static string Unknown(string name, string[] names) =>
        names.Length == 0
            ? "there is no clip"
            : $"there is no clip '{FileNode.Cut(name)}'; the nearest is '{FileNode.Nearest(name, names)}', and there are {Some(names)}";

    /// <summary>The first names of a list, each cut when it is long, and how many more there are.</summary>
    public static string Some(IReadOnlyList<string> names)
    {
        const int Told = 8;
        string told = string.Join(", ", names.Take(Told).Select(name => $"'{FileNode.Cut(name)}'"));
        return names.Count > Told ? $"{told} and {names.Count - Told} more" : told;
    }

    /// <summary>What has to be said of a model's clips once some of them are taken, or none.</summary>
    /// <param name="model">The model.</param>
    /// <param name="wanted">The names of the clips, or <see cref="All"/>; the model has them all.</param>
    public static IEnumerable<string> Notes(Model model, IReadOnlyList<string> wanted)
    {
        if (model.Animations.Count == 0)
            yield break;
        string[] names = Names(model);
        if (wanted.Count == 0)
        {
            // One line for however many: that is all that changes for a file that asks for none.
            yield return names.Length == 1
                ? $"the model has a clip, {Some(names)}, which was left out: \"clips\": [\"*\"] beside \"model\" takes it along"
                : $"the model has {names.Length} clips, {Some(names)}, which were left out: \"clips\": [\"*\"] beside \"model\" takes them along";
            yield break;
        }

        for (int i = 0; i < names.Length; i++)
        {
            if (!wanted.Contains(All) && !wanted.Contains(names[i]))
                continue;
            ModelAnimation clip = model.Animations[i];
            if (!clip.FramesPerSecond().IsKnown)
                yield return $"the clip '{FileNode.Cut(names[i])}' does not say how many frames a second it has, and its keys lie on none that is usual: it was taken at 30";
            if (clip.Channels.Any(channel => channel.Path == AnimationPath.Weights))
                yield return $"the clip '{FileNode.Cut(names[i])}' also changes the shape of a mesh by itself, which was left out: only bones move here";
        }
    }

    /// <summary>Opens them.</summary>
    /// <param name="model">The model.</param>
    /// <param name="bones">Its bones, or null.</param>
    /// <param name="wanted">The names of the clips, or <see cref="All"/>.</param>
    /// <param name="limits">The limits to hold.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <param name="apart">The nodes that stand elsewhere than the bones at rest, which a clip has there without moving them.</param>
    /// <param name="before">The turns and places that count with them against the limit.</param>
    public static PolygonClip[] Open(
        Model model,
        ModelBones? bones,
        IReadOnlyList<string> wanted,
        PolygonLimits limits,
        CancellationToken cancellationToken,
        bool[]? apart = null,
        long before = 0
    )
    {
        if (wanted.Count == 0)
            return [];
        string[] names = Names(model);
        if (Missing(names, wanted) is >= 0 and int missing)
            throw new MalformedFileException(Unknown(wanted[missing], names));
        int[] taken =
        [
            .. Enumerable
                .Range(0, names.Length)
                .Where(clip => wanted.Contains(All) || wanted.Contains(names[clip], StringComparer.Ordinal)),
        ];
        if (taken.Length == 0)
            return [];
        if (bones is null)
            throw new MalformedFileException("the model has clips, but no bones that they could move");
        limits.CheckClips(taken.Length);

        // Counted for all of them before anything is made of one.
        var plans = new Plan[taken.Length];
        long boneFrames = before;
        for (int i = 0; i < plans.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            plans[i] = Plan.Of(model, bones, model.Animations[taken[i]], apart);
            limits.CheckFrames(plans[i].Frames, names[taken[i]]);
            boneFrames += plans[i].Frames * plans[i].Moved.Length;
            limits.CheckBoneFrames(boneFrames);
        }

        return [.. plans.Select((plan, i) => Take(model, bones, plan, names[taken[i]], cancellationToken))];
    }

    private static PolygonClip Take(Model model, ModelBones bones, Plan plan, string name, CancellationToken cancellationToken)
    {
        int frames = (int)plan.Frames;
        var turns = new Quaternion[plan.Moved.Length][];
        var places = new Vector3[plan.Moved.Length][];
        var scales = new Vector3[plan.Moved.Length][];
        var sizes = new Vector3[plan.Moved.Length];
        var local = new Matrix4x4[model.Nodes.Count];
        var world = new Matrix4x4[model.Nodes.Count];
        for (int node = 0; node < local.Length; node++)
            local[node] = model.Nodes[node].LocalTransform;
        bones.World(local, world);
        for (int i = 0; i < turns.Length; i++)
        {
            (turns[i], places[i], scales[i]) = (new Quaternion[frames], new Vector3[frames], new Vector3[frames]);
            sizes[i] = SizeOf(world[bones.Node(plan.Moved[i])]);
        }

        float[] times = plan.TimesOfFrames();
        for (int frame = 0; frame < frames; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach ((int node, List<AnimationChannel> channels) in plan.Channels)
                local[node] = LocalAt(model.Nodes[node].Rest!.Value, channels, times[frame]).ToMatrix();
            bones.World(local, world);
            for (int i = 0; i < turns.Length; i++)
            {
                Matrix4x4 at = world[bones.Node(plan.Moved[i])];
                Vector3 place = PolygonMesh.ZUp(at.Translation);
                Quaternion turn = ModelBones.TurnOf(at);
                // On the side of the one before, so that whoever goes between two frames goes the short way.
                if (frame > 0 && Quaternion.Dot(turns[i][frame - 1], turn) < 0)
                    turn = Quaternion.Negate(turn);
                (turns[i][frame], places[i][frame], scales[i][frame]) = (turn, place, Share(SizeOf(at), sizes[i]));
            }
        }

        var motions = new PolygonMotion[turns.Length];
        for (int i = 0; i < motions.Length; i++)
        {
            bool grows = scales[i]
                .Any(size =>
                    !(Vector3.Abs(size - Vector3.One) is var off && MathF.Max(off.X, MathF.Max(off.Y, off.Z)) <= SameSize)
                );
            motions[i] = new PolygonMotion(plan.Moved[i], turns[i], places[i]) { Scales = grows ? scales[i] : default };
            if (motions[i].WrongFrame() is (int frame, string what))
                throw new MalformedFileException(
                    $"the clip '{name}' of the model has the bone '{bones.Bones[plan.Moved[i]].Name}' in frame {frame} {what}"
                );
        }

        return new PolygonClip(name, plan.Rate, frames, motions);
    }

    private static NodeTransform LocalAt(NodeTransform pose, List<AnimationChannel> channels, float seconds)
    {
        foreach (AnimationChannel channel in channels)
        {
            pose = channel.Path switch
            {
                AnimationPath.Translation => pose with { Translation = ClipSampling.VectorAt(channel, seconds) },
                AnimationPath.Rotation => pose with { Rotation = ClipSampling.RotationAt(channel, seconds) },
                _ => pose with { Scale = ClipSampling.VectorAt(channel, seconds) },
            };
        }

        return pose;
    }

    private static Vector3 SizeOf(Matrix4x4 at) =>
        new(
            new Vector3(at.M11, at.M12, at.M13).Length(),
            new Vector3(at.M21, at.M22, at.M23).Length(),
            new Vector3(at.M31, at.M32, at.M33).Length()
        );

    // A bone of no size at rest has shown nothing that could grow.
    private static Vector3 Share(Vector3 size, Vector3 rest) =>
        new(rest.X > 0 ? size.X / rest.X : 1, rest.Y > 0 ? size.Y / rest.Y : 1, rest.Z > 0 ? size.Z / rest.Z : 1);

    /// <summary>What a clip of a model needs, told before memory is taken for it.</summary>
    /// <param name="Rate">Its frames a second.</param>
    /// <param name="Frames">How many it has.</param>
    /// <param name="From">The second of the first.</param>
    /// <param name="Moved">The numbers of the bones that something moves which the bone above does not hang on, or that stand elsewhere than at rest.</param>
    /// <param name="Channels">For each node that moves its channels.</param>
    private sealed record Plan(
        double Rate,
        long Frames,
        double From,
        int[] Moved,
        List<(int Node, List<AnimationChannel> Channels)> Channels
    )
    {
        public static Plan Of(Model model, ModelBones bones, ModelAnimation clip, bool[]? apart)
        {
            var span = ClipSpan.Of(clip);
            double rate = Math.Clamp(clip.FramesPerSecond().Rate, PolygonClip.LeastRate, PolygonClip.MostRate);
            // The last key is in it, also when it lies between two frames: the last one then holds it a little longer.
            double steps = Math.Ceiling((span.Length * rate) - 0.01);
            var channels = new Dictionary<int, List<AnimationChannel>>();
            foreach (AnimationChannel channel in clip.Channels)
            {
                if (
                    channel.Path == AnimationPath.Weights
                    || !ClipSampling.IsSound(model, channel)
                    || model.Nodes[channel.Node].Rest is null
                )
                    continue;
                if (!channels.TryGetValue(channel.Node, out List<AnimationChannel>? own))
                    channels[channel.Node] = own = [];
                own.Add(channel);
            }

            int[] moved = [.. Enumerable.Range(0, bones.Bones.Count).Where(IsMoved)];
            return new Plan(
                rate,
                1 + (long)Math.Clamp(steps, 0, long.MaxValue / 2),
                span.From,
                moved,
                [.. channels.Select(own => (own.Key, own.Value))]
            );

            // By a channel of its own node, or of one between it and the bone above, which is no bone and is lost.
            bool IsMoved(int bone)
            {
                int above = bones.Bones[bone].Parent < 0 ? -1 : bones.Node(bones.Bones[bone].Parent);
                for (int node = bones.Node(bone); node >= 0 && node != above; node = bones.ParentOf(node))
                {
                    if (channels.ContainsKey(node) || apart?[node] == true)
                        return true;
                }

                return false;
            }
        }

        /// <summary>The second of each frame, that of a key where one lies on it.</summary>
        public float[] TimesOfFrames()
        {
            var keys = new HashSet<float>();
            foreach ((_, List<AnimationChannel> channels) in Channels)
            {
                foreach (AnimationChannel channel in channels)
                {
                    foreach (float time in channel.Times.Span)
                        keys.Add(time);
                }
            }

            float[] sorted = [.. keys.Where(float.IsFinite)];
            Array.Sort(sorted);
            var times = new float[Frames];
            for (int frame = 0; frame < times.Length; frame++)
            {
                double at = From + (frame / Rate);
                times[frame] = (float)at;
                int next = Array.BinarySearch(sorted, times[frame]);
                if (next >= 0)
                    continue;
                next = ~next;
                double near = Math.Max(
                    SameTime / Rate,
                    2 * (double)(MathF.BitIncrement(MathF.Abs(times[frame])) - MathF.Abs(times[frame]))
                );
                foreach (int key in (ReadOnlySpan<int>)[next - 1, next])
                {
                    if ((uint)key < (uint)sorted.Length && Math.Abs(sorted[key] - at) is var off && off <= near)
                        (times[frame], near) = (sorted[key], off);
                }
            }

            return times;
        }
    }
}
