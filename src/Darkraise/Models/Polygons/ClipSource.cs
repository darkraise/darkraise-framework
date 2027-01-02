using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>A clip of another model with the bones it was made for, to be put on a mesh by <see cref="ClipStep"/>.</summary>
/// <param name="File">Where it is from: the path of its file, or any name.</param>
/// <param name="Skin">The bones it moves, as they are at rest there.</param>
/// <param name="Clip">The clip.</param>
[Experimental("DRMODEL001")]
public sealed record ClipSource(string File, PolygonSkin Skin, PolygonClip Clip)
{
    /// <summary>
    /// Whether <see cref="Skin"/> is surely the skeleton at rest: a file that holds a skeleton alone may show it in some pose.
    /// </summary>
    internal bool IsRestKnown { get; init; }

    /// <summary>What was found while it was taken, such as a rate that the file does not say.</summary>
    internal IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Takes a clip from a model, which needs no mesh: then the nodes that its clips move are its bones.</summary>
    /// <param name="model">The model.</param>
    /// <param name="clip">
    /// The name of the clip, or what stands in it behind the last '|', where some programs write the skeleton's name before it. May
    /// be null when the model has one clip only.
    /// </param>
    /// <param name="file">Where the model is from.</param>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The clip and its bones.</returns>
    /// <exception cref="MalformedFileException">The model has no such clip, or no bones; the message names what there is.</exception>
    /// <exception cref="ModelLimitExceededException">The clip is longer, or moves more bones, than is allowed.</exception>
    public static ClipSource Open(
        Model model,
        string? clip = null,
        string file = "",
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Open(model, clip, file, limits, 0, cancellationToken);

    /// <summary>The same beside clips that were taken already, which count with it against the limit.</summary>
    internal static ClipSource Open(
        Model model,
        string? clip,
        string file,
        PolygonLimits? limits,
        long before,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(file);
        limits ??= PolygonLimits.Default;
        string name = NameIn(ModelClips.Names(model), clip);
        Matrix4x4[] world = BoundPose.World(model, out bool[]? apart);
        int[] skins = [.. Enumerable.Range(0, model.Skins.Count).Where(skin => model.Nodes.Any(node => node.Skin == skin))];
        ModelBones bones =
            skins.Length > 0 && ModelBones.Find(model, skins, world, limits) is { Bones.Count: > 0 } found
                ? found
                : ModelBones.Moved(model, world, limits);
        if (bones.Bones.Count == 0)
            throw new MalformedFileException($"the clip '{name}' moves no bone");
        return new ClipSource(
            file,
            new PolygonSkin
            {
                Bones = bones.Bones,
                Armature = bones.Armature,
                Weights = default,
            },
            ModelClips.Open(model, bones, [name], limits, cancellationToken, apart, before)[0]
        )
        {
            IsRestKnown = skins.Length > 0,
            Notes =
            [
                .. ModelClips.Notes(model, [name]),
                .. model.Report.Notes.Where(note => note.Kind == ModelLoadNoteKind.SkippedAnimation).Select(note => note.Message),
            ],
        };
    }

    private static string NameIn(string[] names, string? wanted)
    {
        if (names.Length == 0)
            throw new MalformedFileException("the model has no clip");
        if (wanted is null)
        {
            return names.Length == 1
                ? names[0]
                : throw new MalformedFileException(
                    $"the model has {names.Length} clips, and 'clip' has to name one: {ModelClips.Some(names)}"
                );
        }

        if (names.Contains(wanted, StringComparer.Ordinal))
            return wanted;
        string[] ends = [.. names.Where(name => name[(name.LastIndexOf('|') + 1)..] == wanted)];
        return ends.Length switch
        {
            1 => ends[0],
            0 => throw new MalformedFileException(ModelClips.Unknown(wanted, names)),
            _ => throw new MalformedFileException($"several clips end in this name: {ModelClips.Some(ends)}"),
        };
    }
}
