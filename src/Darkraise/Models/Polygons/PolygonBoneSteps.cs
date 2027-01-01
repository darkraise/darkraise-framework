using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Changes the bones: takes some out with the pieces they carry, takes some out and leaves their pieces to the bone above,
/// names them anew, hangs them elsewhere and adds others. It is done in this order, so each part knows the names the one
/// before it left. A bone that stays keeps its place and its turn.
/// </summary>
/// <param name="Drop">Bones that go, with all that hang on them and what they carry.</param>
/// <param name="Share">
/// A piece goes with them when more than this share of its weight is theirs. Of a piece that stays, points go that are theirs
/// by a half or more, with their faces; what is left of their weight goes to the nearest bone above that stays.
/// </param>
/// <param name="Merge">Bones that go, with all that hang on them, and leave their whole weight to the nearest bone above that stays.</param>
/// <param name="Rename">The old name and the new one.</param>
/// <param name="Parent">A bone, and the one it hangs on from now on.</param>
/// <param name="Add">Bones that are new; no point goes with one.</param>
[Experimental("DRMODEL001")]
public sealed record BonesStep(
    IReadOnlyList<string> Drop,
    double Share,
    IReadOnlyList<string> Merge,
    IReadOnlyList<KeyValuePair<string, string>> Rename,
    IReadOnlyList<KeyValuePair<string, string>> Parent,
    IReadOnlyList<PolygonNewBone> Add
) : PolygonStep
{
    /// <summary>The share when a file names none.</summary>
    internal const double UsualShare = 0.05;

    /// <inheritdoc/>
    public override string Name => "bones";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => BoneChange.Change(mesh, this, limits ?? PolygonLimits.Default, cancellationToken);

    internal override void Do(PolygonWork work, CancellationToken cancellationToken)
    {
        work.Mesh = BoneChange.Change(work.Mesh, this, work.Limits, cancellationToken, work.Told);
        work.Carried = BoneChange.Carried(work.Mesh, cancellationToken);
    }
}

/// <summary>A bone that <see cref="BonesStep"/> adds.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Parent">The bone it hangs on, or null.</param>
/// <param name="At">Where its joint is, in the mesh's metres.</param>
/// <param name="Turn">What takes its own axes to where they point in the mesh's space.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonNewBone(string Name, string? Parent, Vector3 At, Quaternion Turn);

/// <summary>Bends the mesh by its bones, first by the aims and then by the turns, and makes that its rest.</summary>
/// <param name="Aims">Bones that are to point somewhere, one after the other.</param>
/// <param name="Turns">Bones that are turned, one after the other.</param>
[Experimental("DRMODEL001")]
public sealed record PoseStep(IReadOnlyList<PolygonAim> Aims, IReadOnlyList<PolygonTurn> Turns) : PolygonStep
{
    /// <summary>
    /// Whether the pose becomes the rest of the bones too. If not they stay where they were, and the bent mesh hangs on them so.
    /// </summary>
    public bool Rest { get; init; } = true;

    /// <inheritdoc/>
    public override string Name => "pose";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => BonePose.Pose(mesh, this, cancellationToken);
}

/// <summary>
/// Turns a bone, and all that hangs on it, by the shortest way so that the line from its joint to the middle of the joints of
/// others points in a direction.
/// </summary>
/// <param name="Bone">The bone.</param>
/// <param name="With">The others, which hang on it.</param>
/// <param name="To">The direction in the mesh's space.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonAim(string Bone, IReadOnlyList<string> With, Vector3 To);

/// <summary>Turns a bone, and all that hangs on it, about an axis of the mesh's space through its joint, where that is by then.</summary>
/// <param name="Bone">The bone.</param>
/// <param name="Axis">x, y or z.</param>
/// <param name="Degrees">How far, against the clock seen from where the axis points to.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonTurn(string Bone, char Axis, double Degrees)
{
    /// <summary>A direction to turn about in place of the axis, of any length but 0; null for the axis.</summary>
    public Vector3? About { get; init; }
}

/// <summary>Takes out every piece of the mesh whose UVs lie whole in one of some rectangles; one that reaches outside stays whole.</summary>
/// <param name="Rects">The rectangles, on the first UV layer.</param>
[Experimental("DRMODEL001")]
public sealed record CutStep(IReadOnlyList<PolygonRect> Rects) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "cut";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => FaceMarking.Cut(mesh, this, cancellationToken);
}

/// <summary>
/// A rectangle of a picture, in shares of its width and height from its upper left corner. A place on the left or upper side
/// lies in it, one on the right or lower side does not.
/// </summary>
/// <param name="Left">Its left side.</param>
/// <param name="Top">Its upper side.</param>
/// <param name="Right">Its right side.</param>
/// <param name="Bottom">Its lower side.</param>
[Experimental("DRMODEL001")]
public readonly record struct PolygonRect(double Left, double Top, double Right, double Bottom)
{
    /// <summary>Whether a place of a UV layer lies in it; there 0 is the lower side of the picture.</summary>
    internal bool Holds(Vector2 uv) => uv.X >= Left && uv.X < Right && 1.0 - uv.Y >= Top && 1.0 - uv.Y < Bottom;
}

/// <summary>Marks the faces for which all holds that is given.</summary>
/// <param name="As">The mark's name.</param>
[Experimental("DRMODEL001")]
public sealed record MarkStep(string As) : PolygonStep
{
    /// <summary>The bones a face has to go with, or none for any.</summary>
    public IReadOnlyList<string> Bones { get; init; } = [];

    /// <summary>Whether all bones that hang on these count with them.</summary>
    public bool Below { get; init; }

    /// <summary>When a face goes with the bones.</summary>
    public PolygonFaceRule By { get; init; }

    /// <summary>The materials a face may have, or none for any.</summary>
    public IReadOnlyList<string> Materials { get; init; } = [];

    /// <summary>Materials whose faces are never marked.</summary>
    public IReadOnlyList<string> Without { get; init; } = [];

    /// <summary>Rectangles on the first UV layer in one of which all corners of a face have to lie, or none for anywhere.</summary>
    public IReadOnlyList<PolygonRect> Rects { get; init; } = [];

    /// <inheritdoc/>
    public override string Name => "mark";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => FaceMarking.Mark(mesh, this, limits ?? PolygonLimits.Default, cancellationToken);
}

/// <summary>When a face goes with some bones.</summary>
[Experimental("DRMODEL001")]
public enum PolygonFaceRule
{
    /// <summary>When the weight its corners have on them is over a half on the mean.</summary>
    Share,

    /// <summary>When for every corner the bone it goes with most is one of them.</summary>
    Main,
}

/// <summary>Gives the mesh normals that are smooth but where two faces meet at more than an angle.</summary>
/// <param name="Angle">The angle between the ways the faces look, in degrees.</param>
/// <param name="Over">Marks over whose faces all is smooth, and whether an edge needs both its faces in it for that.</param>
[Experimental("DRMODEL001")]
public sealed record SmoothStep(double Angle, IReadOnlyList<KeyValuePair<string, PolygonOver>> Over) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "smooth";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => NormalSmoothing.Smooth(mesh, this, cancellationToken);
}

/// <summary>Which edges of marked faces count.</summary>
[Experimental("DRMODEL001")]
public enum PolygonOver
{
    /// <summary>Those between two of them.</summary>
    Both,

    /// <summary>Those with one of them on a side at least.</summary>
    Either,
}

/// <summary>
/// Gives faces a twin a little behind them that looks the other way, so that they are seen from behind too: every face of a
/// piece with an open edge from whose back a ray gets away, at rest or in a pose.
/// </summary>
/// <param name="Offset">How far behind its face a twin lies, in metres.</param>
/// <param name="Rays">
/// How many rays leave the back of a face at its middle, spread over half a sphere; when none gets away, as many more leave
/// it halfway to each of its corners.
/// </param>
/// <param name="Reach">How far a ray looks, in metres; what is farther away hides nothing.</param>
/// <param name="Poses">The poses in which is looked, each from the rest; one without turns is the rest.</param>
[Experimental("DRMODEL001")]
public sealed record BacksStep(float Offset, int Rays, float Reach, IReadOnlyList<IReadOnlyList<PolygonTurn>> Poses) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "backs";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) =>
        BackFaces.Give(
            mesh,
            this,
            limits ?? PolygonLimits.Default,
            new ParallelOptions { CancellationToken = cancellationToken }
        );
}
