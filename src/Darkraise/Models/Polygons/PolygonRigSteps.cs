using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Gives a two-legged figure bones, from marks on a picture of its front: neck, head, and for each side shoulder, elbow,
/// wrist, hip, knee, ankle and toe. A joint lies in the middle of the figure at its mark; hips, spine and collar bones are
/// placed between. Bones that were there go, and no point goes with the new ones yet. Marks of fingers alone, on any picture,
/// add their bones to the hands that are there.
/// </summary>
/// <param name="View">
/// The view whose picture was marked, of the mesh as it is when the step begins. For the body it looks at the figure's front.
/// </param>
/// <param name="Marks">
/// The marks in dots of that picture from its upper left corner. A side, or a hand, of which nothing is marked is mirrored
/// from the other.
/// </param>
[Experimental("DRMODEL001")]
public sealed record SkeletonStep(PolygonView View, IReadOnlyList<KeyValuePair<string, Vector2>> Marks) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "skeleton";

    /// <summary>The names a mark may have.</summary>
    public static IReadOnlyList<string> MarkNames => JointMarks.All;

    /// <inheritdoc/>
    /// <exception cref="MalformedFileException">
    /// A mark is unknown, missing or beside the figure, the view cannot be marked, or the mesh has clips; the message names it.
    /// </exception>
    public override PolygonMesh Run(PolygonMesh mesh, PolygonLimits? limits = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        PolygonClip.NeedNone(mesh);
        if (Marks.Count == 0)
            return mesh;
        try
        {
            return FigureJoints.Find(mesh, this, limits ?? PolygonLimits.Default, cancellationToken);
        }
        catch (BoneException e)
        {
            throw new MalformedFileException($"{e.Place}: {e.Message}", e);
        }
    }
}

/// <summary>
/// Finds how much each point goes with which bone, from where the bones lie in the figure: each place is held by the bone
/// with the shortest way inside the figure, and between two bones one passes smoothly into the other over the skin. Weights
/// that were there go.
/// </summary>
/// <param name="Bones">How many bones a point goes with at most, 1 to 4.</param>
[Experimental("DRMODEL001")]
public sealed record WeightsStep(int Bones = 4) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "weights";

    /// <inheritdoc/>
    /// <exception cref="MalformedFileException">The mesh has no bones, or has clips.</exception>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Run(mesh, limits ?? PolygonLimits.Default, new ParallelOptions { CancellationToken = cancellationToken });

    internal PolygonMesh Run(PolygonMesh mesh, PolygonLimits limits, ParallelOptions parallel)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentOutOfRangeException.ThrowIfLessThan(Bones, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Bones, 4);
        mesh.Check();
        PolygonClip.NeedNone(mesh);
        if (mesh.Skin is not PolygonSkin skin)
            throw new MalformedFileException(PolygonSkin.None);
        if (mesh.Points.Length == 0)
            return mesh;
        return mesh.With(
            skin: new PolygonSkin
            {
                Bones = skin.Bones,
                Armature = skin.Armature,
                Weights = BoneHeat.Find(mesh, skin, Bones, limits.MaxCubes, parallel),
            }
        );
    }
}
