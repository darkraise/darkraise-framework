using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Inspection;
using Darkraise.Models.Rigging;

namespace Darkraise.Models.Polygons;

/// <summary>Looks at a clip of the mesh as it is by then: its loop, its feet and its skin. The mesh stays; what was found is in <see cref="PolygonWork.Checks"/>.</summary>
/// <param name="Clip">The name of the clip.</param>
/// <param name="Speed">How fast the figure walks or runs by it, in metres a second; 0 for one that stays in its place.</param>
[Experimental("DRMODEL001")]
public sealed record CheckStep(string Clip, double Speed) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "check";

    /// <inheritdoc/>
    public override PolygonMesh Run(PolygonMesh mesh, PolygonLimits? limits = null, CancellationToken cancellationToken = default)
    {
        ClipCheck.Of(mesh, Clip, Speed, cancellationToken);
        return mesh;
    }

    /// <inheritdoc/>
    internal override void Do(PolygonWork work, CancellationToken cancellationToken) =>
        work.Checked.Add(ClipCheck.Of(work.Mesh, Clip, Speed, cancellationToken));
}

/// <summary>What was found when a clip of a mesh was looked at.</summary>
/// <param name="Clip">The clip.</param>
/// <param name="Height">The height of the figure, of which depths and lifts are shares.</param>
/// <param name="Loop">Whether it runs round, and the bone that jumps most at the seam.</param>
/// <param name="Feet">How far standing feet slide, and how deep soles go or how high they hang.</param>
/// <param name="Standing">When each foot stands.</param>
/// <param name="Skin">Edges that tear, and how low and high the figure's lowest point gets.</param>
[Experimental("DRMODEL001")]
public sealed record ClipCheck(
    PolygonClip Clip,
    double Height,
    LoopFacts Loop,
    FootFacts Feet,
    StandingMoments Standing,
    MotionFaults Skin
)
{
    /// <summary>The bone that moves the place of the worst torn edge most, or null when none is torn.</summary>
    public string? TornAt { get; init; }

    /// <summary>What has to be known to read the numbers, such as that the figure has no feet.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Looks at a clip.</summary>
    /// <param name="mesh">The mesh; it looks along -Y and stands on the ground at height 0.</param>
    /// <param name="clip">The name of its clip.</param>
    /// <param name="speed">How fast the figure walks or runs by it, in metres a second; 0 for one that stays in its place.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What was found.</returns>
    /// <exception cref="MalformedFileException">The mesh has no bones or no such clip.</exception>
    public static ClipCheck Of(PolygonMesh mesh, string clip, double speed = 0, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(clip);
        mesh.Check();
        if (mesh.Skin is not PolygonSkin skin)
            throw new MalformedFileException(PolygonSkin.None);
        PolygonClip one =
            mesh.Clips.FirstOrDefault(own => own.Name == clip)
            ?? throw new MalformedFileException(ModelClips.Unknown(clip, [.. mesh.Clips.Select(own => own.Name)]));
        Model model = PolygonToModel.Of(mesh.With(clips: [one]), shared: true, cancellationToken);
        ModelAnimation moved = model.Animations[0];
        (float low, float high) = (float.MaxValue, float.MinValue);
        foreach (Vector3 point in mesh.Points.Span)
            (low, high) = (MathF.Min(low, point.Z), MathF.Max(high, point.Z));
        float height = high - low;
        if (!(height > 0))
            throw new MalformedFileException("the figure is flat: it has no height to tell its numbers by");
        LoopFacts loop = LoopInspection.Of(model, moved);
        FootFacts feet = FootFacts.Of(model, moved, null, speed, cancellationToken: cancellationToken);
        var standing = StandingMoments.Of(model, moved, speed, cancellationToken: cancellationToken);
        var faults = MotionFaults.Find(model, moved, height / 1000, cancellationToken);
        return new ClipCheck(one, height, loop, feet, standing, faults)
        {
            TornAt = faults.Torn.Count == 0 ? null : BoneAt(mesh, skin, PolygonMesh.ZUp(faults.Torn[0].Place)),
            Notes = [.. Told()],
        };

        IEnumerable<string> Told()
        {
            string[] names = [.. feet.Feet.Select(foot => foot.Name)];
            if (names.Length == 0)
                yield return "the figure has no feet that could be found, so nothing is told of standing and sliding";
            else if (!names.Any(name => name.Contains("foot", StringComparison.OrdinalIgnoreCase)))
                yield return $"no bone has 'foot' in its name; the lowest were taken for feet: {ModelClips.Some(names)}";
            if (speed != 0 && FigureBones.LooksElsewhere(skin, null) is string elsewhere)
                yield return $"{elsewhere}, and its speed is told along there";
            if (speed != 0 && Math.Abs(feet.Speed - Math.Abs(speed)) > 1e-3 * Math.Abs(speed))
                yield return string.Create(
                    CultureInfo.InvariantCulture,
                    $"the clip carries the figure along by itself, {feet.Speed:0.###} metres a second, which was taken in place of {speed:0.###}"
                );
            else if (
                speed != 0
                && names.Length > 0
                && Stand(feet) < Stand(FootFacts.Of(model, moved, null, -speed, cancellationToken: cancellationToken))
            )
                yield return "the feet go forwards while they are on the ground: the clip walks the other way";
        }

        static double Stand(FootFacts facts) => facts.Feet.Sum(foot => foot.ContactSeconds);
    }

    private static string? BoneAt(PolygonMesh mesh, PolygonSkin skin, Vector3 place)
    {
        (float near, int nearest) = (float.PositiveInfinity, 0);
        for (int point = 0; point < mesh.Points.Length; point++)
        {
            float far = Vector3.DistanceSquared(mesh.Points.Span[point], place);
            if (far < near)
                (near, nearest) = (far, point);
        }

        (int bone, float most) = (-1, 0);
        FourWeights four = PolygonSkin.Of(skin.Weights.Span[nearest]);
        foreach ((int one, float weight) in four)
        {
            if (weight > most)
                (bone, most) = (one, weight);
        }

        return bone < 0 ? null : skin.Bones[bone].Name;
    }
}
