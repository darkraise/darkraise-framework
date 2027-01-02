using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>How a clip gets from the bones it was made for to those of a mesh.</summary>
[Experimental("DRMODEL001")]
public enum ClipWay
{
    /// <summary>
    /// Onto the same skeleton: every bone stands in each frame just where the clip has it, also where the clip's bones are a little
    /// longer or leave the end of the one they hang on.
    /// </summary>
    AsItIs,

    /// <summary>
    /// Onto the skeleton of another two-legged figure: its limbs point where those of the clip do, its trunk leans and twists alike,
    /// and its hips go the same way in leg lengths. Which bone is which is known by the names of the usual skeletons.
    /// </summary>
    Moved,
}

/// <summary>Gives the mesh a clip of another model.</summary>
/// <param name="From">The clip and the bones it was made for.</param>
/// <param name="As">Its name here, which no other clip of the mesh has.</param>
/// <param name="Way">How it gets onto the bones of the mesh.</param>
[Experimental("DRMODEL001")]
public sealed record ClipStep(ClipSource From, string As, ClipWay Way) : PolygonStep
{
    /// <summary>The first and the last second that are taken, each at the nearest frame, or null for all of it.</summary>
    public (double From, double To)? Span { get; init; }

    /// <summary>
    /// Whether the clip is to run round: one whose last frame is not its first gets that behind its last, and what then would jump is
    /// shared out over its last quarter. A figure that travels goes on travelling.
    /// </summary>
    public bool Loop { get; init; }

    /// <summary>
    /// How far the hands are closed whose fingers the clip does not move, 0 to 1: at 0 they stay as they are at rest, which is mostly
    /// flat. Only for a clip that is <see cref="ClipWay.Moved"/>.
    /// </summary>
    public double Grip { get; init; }

    /// <summary>
    /// For bones of the mesh those of the clip that are called otherwise. When the clip is moved, either may also be what a bone is,
    /// such as LeftForeArm.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> Bones { get; init; } = [];

    /// <inheritdoc/>
    public override string Name => "clip";

    /// <inheritdoc/>
    /// <exception cref="MalformedFileException">
    /// The mesh has no bones, none that the clip moves, or a clip of this name; or the span lies outside the clip; or the clip is to be
    /// moved and a limb of either figure is not known.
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
        if (!(Grip is >= 0 and <= 1) || (Grip > 0 && Way != ClipWay.Moved))
            throw new MalformedFileException("a grip lies between 0 and 1, and only a clip that is moved has one");
        limits.CheckClips(mesh.Clips.Count + 1);
        PolygonClip taken = Cut(From.Clip);
        long there = mesh.Clips.Sum(clip => clip.BoneFrames);
        // A loop may get one frame more.
        limits.CheckFrames(taken.Frames + (Loop ? 1 : 0), As);
        // What the reader left out is told once, however many clips are taken from the file.
        notes?.AddRange(From.Notes.Except(notes).ToArray());
        PolygonClip put = Way switch
        {
            ClipWay.AsItIs => ClipAsItIs.Put(skin, From, taken, Bones, notes, cancellationToken, Hold),
            ClipWay.Moved => ClipMoved.Put(skin, From, taken, Bones, notes, cancellationToken, Hold),
            _ => throw new ArgumentException($"There is no way {Way}."),
        };
        if (Grip > 0)
            put = FingerCurl.Close(skin, ClipMoved.BonesOf(skin, From.Skin, Bones), put, Grip, notes, cancellationToken);
        put = put with { Name = As };
        if (Loop)
            put = ClipLoop.Close(skin, put, cancellationToken);
        limits.CheckBoneFrames(there + put.BoneFrames);
        return mesh.With(clips: [.. mesh.Clips, put]);

        // Before memory is taken for them.
        void Hold(int bones) => limits.CheckBoneFrames(there + ((long)taken.Frames * bones));
    }

    private PolygonClip Cut(PolygonClip clip)
    {
        if (Span is not (double from, double to))
            return clip;
        if (!(from >= 0 && to > from && from < clip.Seconds + (0.5 / clip.Rate) && to <= clip.Seconds + (0.5 / clip.Rate)))
            throw new MalformedFileException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the clip goes from 0 to {clip.Seconds:0.###} seconds, and {from} to {to} are asked for"
                )
            );
        int first = (int)Math.Round(from * clip.Rate);
        int frames = Math.Min((int)Math.Round(to * clip.Rate), clip.Frames - 1) - first + 1;
        if (frames < 2)
            throw new MalformedFileException("no two frames of the clip lie in the span");
        return clip with
        {
            Frames = frames,
            Motions =
            [
                .. clip.Motions.Select(motion => new PolygonMotion(
                    motion.Bone,
                    motion.Turns.Slice(first, frames),
                    motion.Places.Slice(first, frames)
                )
                {
                    Scales = motion.Scales.IsEmpty ? default : motion.Scales.Slice(first, frames),
                }),
            ],
        };
    }
}
