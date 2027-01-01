using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Gives the mesh a clip from typed key poses. All that is typed is a share of the figure or an angle, so the same keys fit any
/// two-legged figure that looks along -Y. Each value goes from one key that names it to the next one that does, and never past either.
/// </summary>
/// <param name="As">The name of the clip, which no other clip of the mesh has.</param>
/// <param name="Seconds">How long it is, at 30 frames a second.</param>
/// <param name="Keys">The poses, in the order of their moments.</param>
[Experimental("DRMODEL001")]
public sealed record AnimateStep(string As, double Seconds, IReadOnlyList<PoseKey> Keys) : PolygonStep
{
    /// <summary>The frames of each second.</summary>
    internal const double Rate = 30;

    /// <summary>The most keys there can be.</summary>
    internal const int MostKeys = 256;

    /// <summary>What stands for all bones of the spine together, which share its turn.</summary>
    internal const string Spine = "spine";

    /// <summary>Whether it runs round: the last key goes over into the first.</summary>
    public bool Loop { get; init; }

    /// <summary>Whether the keys, all before the moment 0.5, come once more half a cycle later with left and right exchanged.</summary>
    public bool Mirror { get; init; }

    /// <summary>Which bone is what, such as LeftFoot, for a figure whose names do not tell it.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Bones { get; init; } = [];

    /// <inheritdoc/>
    public override string Name => "animate";

    /// <inheritdoc/>
    /// <exception cref="MalformedFileException">
    /// The mesh has no bones or a clip of this name, a limb of it is not known, or the keys do not go together.
    /// </exception>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Run(mesh, limits ?? PolygonLimits.Default, null, cancellationToken);

    /// <inheritdoc/>
    internal override void Do(PolygonWork work, CancellationToken cancellationToken) =>
        work.Mesh = Run(work.Mesh, work.Limits, work.Told, cancellationToken);

    private PolygonMesh Run(PolygonMesh mesh, PolygonLimits limits, List<string>? notes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        if (mesh.Skin is not PolygonSkin skin)
            throw new MalformedFileException(PolygonSkin.None);
        if (mesh.Clips.Any(clip => clip.Name == As))
            throw new MalformedFileException($"the mesh has a clip '{As}' already");
        if (Fault(Keys, Loop, Mirror) is (int key, string wrong))
            throw new MalformedFileException(key < 0 ? wrong : $"keys[{key}]: {wrong}");
        if (!(Seconds > 0) || !double.IsFinite(Seconds))
            throw new MalformedFileException("a clip lasts longer than no time");
        limits.CheckClips(mesh.Clips.Count + 1);
        long frames = FramesOf(Seconds);
        limits.CheckFrames(frames, As);
        // Every bone that is anything moves by itself.
        limits.CheckBoneFrames(mesh.Clips.Sum(clip => clip.BoneFrames) + (frames * skin.Bones.Count));
        PolygonClip made = new TypedClip(mesh, this, notes).Make((int)frames, cancellationToken);
        return mesh.With(clips: [.. mesh.Clips, made]);
    }

    /// <summary>How many frames a clip has: one at its beginning and one at its end, and at least these.</summary>
    internal static long FramesOf(double seconds) => (long)Math.Clamp(Math.Round(seconds * Rate), 1, 1e15) + 1;

    /// <summary>What is wrong with keys, and at which one; -1 is all of them.</summary>
    internal static (int Key, string Wrong)? Fault(IReadOnlyList<PoseKey> keys, bool loop, bool mirror)
    {
        if (keys.Count is < 2 or > MostKeys)
            return (
                -1,
                string.Create(CultureInfo.InvariantCulture, $"2 to {MostKeys} keys are expected, there are {keys.Count}")
            );
        if (mirror && !loop)
            return (-1, "keys that are mirrored make a loop: \"loop\" has to be true");
        double end = mirror ? 0.5 : 1;
        string[] byFeet = [.. keys.SelectMany(key => key.Feet.Select(foot => foot.Key)).Distinct()];
        for (int i = 0; i < keys.Count; i++)
        {
            PoseKey key = keys[i];
            if (!(key.At >= 0) || !(key.At <= end))
                return (i, string.Create(CultureInfo.InvariantCulture, $"its moment has to lie between 0 and {end}"));
            if (i > 0 && !(key.At > keys[i - 1].At))
                return (i, "its moment does not come after that of the key before it");
            if (loop && key.At == end)
                return (
                    i,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"a loop is at {end} where it was at 0: that key is the first one"
                    )
                );
            if (!IsFinite(key))
                return (i, "it holds a number that is none");
            foreach ((string role, _) in key.Turn)
            {
                if (role != Spine && !FigureBones.IsRole(role))
                    return (i, Unknown("turn", role));
            }

            foreach ((string role, Vector3 way) in key.Aim)
            {
                if (!IsLimb(role))
                    return (i, Unknown("aim", role));
                if (!(way.Length() > 1e-6f) || !float.IsFinite(way.Length()))
                    return (i, $"aim.{role} points nowhere");
            }

            foreach (string side in key.Feet.Select(foot => foot.Key).Concat(key.Grip.Select(grip => grip.Key)))
            {
                if (!FigureBones.Sides.Contains(side, StringComparer.Ordinal))
                    return (i, $"'{FileNode.Cut(side)}' is no side: \"Left\" or \"Right\"");
            }

            string? leg = key
                .Turn.Select(one => one.Key)
                .Concat(key.Aim.Select(one => one.Key))
                .FirstOrDefault(role =>
                    IsLeg(role)
                    && (mirror ? byFeet.Length > 0 : byFeet.Any(side => role.StartsWith(side, StringComparison.Ordinal)))
                );
            if (leg is not null)
                return (i, $"{leg} is moved by where its foot is, which 'feet' says: only one of the two can");
        }

        return null;

        static bool IsFinite(PoseKey key) =>
            float.IsFinite((key.Hips ?? default).Length())
            && key.Turn.All(one => float.IsFinite(one.Value.Length()))
            && key.Feet.All(one =>
                float.IsFinite(one.Value.At.Length()) && double.IsFinite(one.Value.Pitch) && one.Value.Under is >= 0 and <= 1
            )
            && key.Grip.All(one => one.Value is >= 0 and <= 1);

        static string Unknown(string what, string role) =>
            $"{what}: '{FileNode.Cut(role)}' is nothing that a bone can be; there are {Spine}, {FigureBones.Hips}, {FigureBones.Neck}, {FigureBones.Head} and, of Left and Right, {FigureBones.Shoulder}, {FigureBones.Arm}, {FigureBones.ForeArm}, {FigureBones.Hand}, {FigureBones.UpLeg}, {FigureBones.Leg}, {FigureBones.Foot}";
    }

    /// <summary>Whether a role is one that <c>aim</c> can point.</summary>
    internal static bool IsLimb(string role) =>
        Part(role) is FigureBones.Arm or FigureBones.ForeArm or FigureBones.Hand || IsLeg(role);

    /// <summary>Whether a role is a thigh or a shin.</summary>
    internal static bool IsLeg(string role) => Part(role) is FigureBones.UpLeg or FigureBones.Leg;

    private static string? Part(string role) =>
        FigureBones.Sides.FirstOrDefault(side => role.StartsWith(side, StringComparison.Ordinal)) is string side
            ? role[side.Length..]
            : null;
}

/// <summary>One typed pose. What it does not name goes on from the key before it to the one after it.</summary>
/// <param name="At">Its moment, 0 for the beginning of the clip to 1 for its end.</param>
[Experimental("DRMODEL001")]
public sealed record PoseKey(double At)
{
    /// <summary>How far the hips are from where they are at rest, in leg lengths: to the figure's left, to its back, up.</summary>
    public Vector3? Hips { get; init; }

    /// <summary>
    /// For what a bone is, or "spine" for all of the spine, the degrees that it is turned on top of the bone it hangs on: X leans it
    /// forwards, Y to its left, Z turns it to its left. A foot is turned as the ground sees it.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, Vector3>> Turn { get; init; } = [];

    /// <summary>For an arm, a forearm, a hand, a thigh or a shin the direction it points, whatever the trunk does.</summary>
    public IReadOnlyList<KeyValuePair<string, Vector3>> Aim { get; init; } = [];

    /// <summary>For "Left" and "Right" where the foot is; the knee is found. A foot that no key names stays where it is at rest.</summary>
    public IReadOnlyList<KeyValuePair<string, PoseFoot>> Feet { get; init; } = [];

    /// <summary>For "Left" and "Right" how far the fingers are closed, 0 to 1.</summary>
    public IReadOnlyList<KeyValuePair<string, double>> Grip { get; init; } = [];
}

/// <summary>Where a foot is.</summary>
/// <param name="At">How far it is from where it is at rest, laid flat, in leg lengths, as <see cref="PoseKey.Hips"/> has it.</param>
/// <param name="Pitch">
/// The degrees that its toes point down, or up when negative. The foot rolls over the ball of its toes for it, or over its heel, and
/// its lowest point stays as high as it was.
/// </param>
[Experimental("DRMODEL001")]
public readonly record struct PoseFoot(Vector3 At, double Pitch)
{
    /// <summary>
    /// How far the foot has come sideways from its place at rest to right under its hip joint, 0 to 1. Figures stand more or less
    /// astride; a runner's feet are under the hips, or the shins swing outwards as they are lifted.
    /// </summary>
    public double Under { get; init; }
}
