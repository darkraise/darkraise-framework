using System.Numerics;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Inspection;

/// <summary>Finds the feet of a model and follows their soles through a clip, for <see cref="FootFacts"/>.</summary>
/// <param name="Tracks">The soles, as if the figure moved in its place.</param>
/// <param name="Unknown">Bones that were asked for and that the model does not have.</param>
/// <param name="Travel">Which way and how fast the clip itself carries the figure along the ground, or null when it stays.</param>
/// <param name="PerSecond">The frames in each second.</param>
/// <param name="Height">The height of the model.</param>
/// <param name="StartsAt">The time of the first frame, in seconds.</param>
internal sealed record ModelFeet(
    FootTrack[] Tracks,
    List<string> Unknown,
    Vector3? Travel,
    double PerSecond,
    double Height,
    double StartsAt
)
{
    // The part of the height above its lowest point that is the sole of a foot.
    private const double SoleShare = 0.01;

    // From this share of the height on a translation channel moves its node. Many exporters write one that never changes.
    private const double LeastMove = 0.001;

    // The points of all soles over all moments, 12 bytes each. A clip that would pass this is looked at more seldom, so
    // that one wrong key time cannot fill the memory.
    private const int MostPoints = 4_000_000;

    public static ModelFeet Of(
        Model model,
        ModelAnimation clip,
        IReadOnlyList<FootContact> contacts,
        IReadOnlyList<string>? feet,
        double perSecond,
        CancellationToken cancellationToken
    )
    {
        double height = Numbers.HeightOf(ModelGeometry.Bounds(model));
        ClipSpan span = ClipSpan.Of(clip);
        Matrix4x4[] rest = EditTools.RestWorld(model);
        List<Held> points = Points(model, rest);
        var unknown = new List<string>();
        List<int> found = Find(model, points, contacts, feet, height, unknown);
        SolePoint[][] soles = [.. found.Select(foot => SoleOf(model, points, rest, foot, height))];
        int perMoment = Math.Max(1, soles.Sum(sole => sole.Length));
        double[] moments = span.Moments(perSecond, Math.Clamp(MostPoints / perMoment, 1, ClipSpan.MostSteps));

        var frames = new Vector3[soles.Length][][];
        for (int f = 0; f < frames.Length; f++)
            frames[f] = new Vector3[moments.Length][];
        ModelAnimation sound = ClipSampling.Sound(model, clip);
        List<int> carriers = found.Count == 0 ? [] : CarriersOf(model, sound, found[0], rest, height);
        Vector3[] starts = [];
        var local = new Matrix4x4[model.Nodes.Count];
        var world = new Matrix4x4[model.Nodes.Count];
        Matrix4x4[]?[] joints = new Matrix4x4[]?[model.Skins.Count];
        for (int i = 0; i < moments.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ClipSampling.World(model, sound, moments[i], local, world);
            Array.Clear(joints);
            for (int f = 0; f < soles.Length; f++)
                frames[f][i] = [.. soles[f].Select(point => At(model, point, world, joints))];
            if (i == 0)
                starts = [.. carriers.Select(node => world[node].Translation)];
        }

        Vector3? travel = null;
        // The world is still that of the last moment. The highest node that got far carries the figure.
        IEnumerable<Vector3> ways = carriers
            .Zip(starts, (node, start) => world[node].Translation - start)
            .Select(moved => new Vector3(moved.X, 0, moved.Z));
        Vector3 way = ways.FirstOrDefault(one => Numbers.IsFinite(one) && one.Length() > Numbers.LeastTravel * height);
        if (way != Vector3.Zero)
        {
            travel = way / (float)span.Length;
            foreach (Vector3[][] foot in frames)
            {
                for (int i = 0; i < foot.Length; i++)
                {
                    Vector3 back = way * ((float)i / (foot.Length - 1));
                    for (int p = 0; p < foot[i].Length; p++)
                        foot[i][p] -= back;
                }
            }
        }

        var tracks = new FootTrack[found.Count];
        for (int f = 0; f < tracks.Length; f++)
        {
            int foot = found[f];
            tracks[f] = new FootTrack(Numbers.NameOf(model, foot), frames[f])
            {
                OtherNames =
                [
                    .. Enumerable
                        .Range(0, model.Nodes.Count)
                        .Where(node => node != foot && Bones.IsUnder(model, node, foot))
                        .Select(node => Numbers.NameOf(model, node)),
                ],
            };
        }

        double rate = moments.Length > 1 ? (moments.Length - 1) / span.Length : perSecond;
        return new ModelFeet(tracks, unknown, travel, rate, height, span.From);
    }

    // Every point of the drawn meshes with the bone that holds it most, or the node that carries it.
    private static List<Held> Points(Model model, Matrix4x4[] rest)
    {
        var points = new List<Held>();
        foreach (int node in EditTools.MeshNodes(model))
        {
            Placement placement = Placement.Of(model, node, rest);
            foreach (MeshPrimitive primitive in model.Meshes[model.Nodes[node].Mesh!.Value].Primitives)
            {
                Vector3[] placed = placement.Positions(primitive);
                bool isSkinned = !placement.Influences(primitive).IsEmpty;
                for (int v = 0; v < placed.Length; v++)
                {
                    int holder = isSkinned ? Bones.StrongestOf(model, node, primitive, v) : node;
                    if (holder >= 0 && Numbers.IsFinite(placed[v]))
                        points.Add(new Held(node, primitive, v, isSkinned, holder, placed[v]));
                }
            }
        }

        return points;
    }

    private static List<int> Find(
        Model model,
        List<Held> points,
        IReadOnlyList<FootContact> contacts,
        IReadOnlyList<string>? feet,
        double height,
        List<string> unknown
    )
    {
        var found = new List<int>();
        if (feet is not null)
        {
            foreach (string name in feet)
            {
                int node = Bones.Find(model, name);
                if (node >= 0)
                    found.Add(node);
                else
                    unknown.Add(name);
            }

            return [.. found.Distinct()];
        }

        for (int node = 0; node < model.Nodes.Count; node++)
        {
            if (model.Nodes[node].Name?.Contains("foot", StringComparison.OrdinalIgnoreCase) == true)
                found.Add(node);
        }

        found = Bones.Topmost(model, found);
        // Helpers that only steer a foot hold no skin; without any skin on the feet all of them stay.
        var holders = new HashSet<int>(points.Select(point => point.Holder));
        List<int> withSkin = [.. found.Where(foot => holders.Any(holder => Bones.IsUnder(model, holder, foot)))];
        if (withSkin.Count > 0)
            found = withSkin;
        // A bone that is said to stand is a foot too, a hand or a paw for example. One below a foot stands for that foot.
        foreach (string name in contacts.Select(contact => contact.Bone).Distinct(StringComparer.Ordinal))
        {
            int node = Bones.Find(model, name);
            if (node >= 0 && !found.Any(foot => Bones.IsUnder(model, node, foot)))
                found.Add(node);
        }

        if (found.Count > 0 || points.Count == 0)
            return found;
        double lowest = points.Min(point => point.AtRest.Y);
        List<int> low =
        [
            .. points.Where(point => point.AtRest.Y <= lowest + (SoleShare * height)).Select(point => point.Holder).Distinct(),
        ];
        return Bones.Topmost(model, low);
    }

    private static SolePoint[] SoleOf(Model model, List<Held> points, Matrix4x4[] rest, int foot, double height)
    {
        bool[] isFoot = [.. Enumerable.Range(0, model.Nodes.Count).Select(node => Bones.IsUnder(model, node, foot))];
        List<Held> held = [.. points.Where(point => ShareOf(model, point, isFoot) > 0.5)];
        if (held.Count > 0)
        {
            double lowest = held.Min(point => point.AtRest.Y);
            // Points that a file split at a seam say the same twice.
            return
            [
                .. held.Where(point => point.AtRest.Y <= lowest + (SoleShare * height))
                    .DistinctBy(point => point.AtRest)
                    .Select(point =>
                        point.IsSkinned
                            ? new SolePoint(
                                point.Primitive.Positions.Span[point.Vertex],
                                model.Nodes[point.Node].Skin!.Value,
                                point.Primitive.Influences.Span[point.Vertex],
                                -1
                            )
                            : new SolePoint(point.Primitive.Positions.Span[point.Vertex], -1, default, point.Node)
                    ),
            ];
        }

        // No skin on the foot: the places on the ground right under its joints at rest, carried by each joint.
        var joints = new List<SolePoint>();
        for (int node = 0; node < isFoot.Length; node++)
        {
            if (!isFoot[node] || !Matrix4x4.Invert(rest[node], out Matrix4x4 inverse))
                continue;
            Vector3 at = rest[node].Translation;
            at.Y = 0;
            joints.Add(new SolePoint(Vector3.Transform(at, inverse), -1, default, node));
        }

        return [.. joints];
    }

    private static double ShareOf(Model model, Held point, bool[] isFoot)
    {
        if (!point.IsSkinned)
            return isFoot[point.Node] ? 1 : 0;
        // The joints of a skin that holds a point are nodes of the model.
        IReadOnlyList<int> joints = model.Skins[model.Nodes[point.Node].Skin!.Value].Joints;
        JointInfluences at = point.Primitive.Influences.Span[point.Vertex];
        return (isFoot[joints[at.Joint0]] ? at.Weights.X : 0)
            + (isFoot[joints[at.Joint1]] ? at.Weights.Y : 0)
            + (isFoot[joints[at.Joint2]] ? at.Weights.Z : 0)
            + (isFoot[joints[at.Joint3]] ? at.Weights.W : 0);
    }

    private static Vector3 At(Model model, SolePoint point, Matrix4x4[] world, Matrix4x4[]?[] joints)
    {
        if (point.Skin < 0)
            return Vector3.Transform(point.Source, world[point.Node]);
        if (joints[point.Skin] is not { } matrices)
        {
            matrices = new Matrix4x4[model.Skins[point.Skin].Joints.Count];
            ModelPose.JointMatrices(model.Skins[point.Skin], world, matrices);
            joints[point.Skin] = matrices;
        }

        return Vector3.Transform(point.Source, ModelPose.Blend(point.Influences, matrices));
    }

    // The nodes over a foot that the clip really moves from their places, the highest first: one of them may carry the
    // whole figure. A channel that never changes, as exporters write it for a still root, carries nothing.
    private static List<int> CarriersOf(Model model, ModelAnimation sound, int foot, Matrix4x4[] rest, double height)
    {
        var carriers = new List<int>();
        for (int step = 0, at = foot; step < model.Nodes.Count && (uint)at < (uint)model.Nodes.Count; step++)
        {
            int node = at;
            at = model.Nodes[at].Parent;
            Matrix4x4 above = (uint)at < (uint)rest.Length ? rest[at] : Matrix4x4.Identity;
            if (
                node != foot
                && sound.Channels.Any(channel =>
                    channel.Node == node && channel.Path == AnimationPath.Translation && Moves(channel, above, height)
                )
            )
                carriers.Insert(0, node);
        }

        return carriers;
    }

    private static bool Moves(AnimationChannel channel, Matrix4x4 above, double height)
    {
        ReadOnlySpan<float> times = channel.Times.Span;
        Vector3 first = ClipSampling.VectorAt(channel, times[0]);
        foreach (float time in times)
        {
            Vector3 way = Vector3.TransformNormal(ClipSampling.VectorAt(channel, time) - first, above);
            if (way.Length() > LeastMove * height)
                return true;
        }

        return false;
    }

    /// <summary>A point of a mesh at rest and what holds it.</summary>
    private readonly record struct Held(
        int Node,
        MeshPrimitive Primitive,
        int Vertex,
        bool IsSkinned,
        int Holder,
        Vector3 AtRest
    );

    /// <summary>A point of a sole: held by the bones of a skin, or carried by one node when <paramref name="Skin"/> is -1.</summary>
    private readonly record struct SolePoint(Vector3 Source, int Skin, JointInfluences Influences, int Node);
}
