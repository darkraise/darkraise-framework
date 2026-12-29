using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Polygons;

/// <summary>What a <see cref="PolygonView"/> is framed by.</summary>
[Experimental("DRMODEL001")]
public enum PolygonFit
{
    /// <summary>The sphere round the mesh's box, so that it has one size from every side.</summary>
    Sphere,

    /// <summary>The front of its box: the greater of its width and its height.</summary>
    Front,
}

/// <summary>A picture of a mesh from one side, as a <see cref="PolygonMeshFile"/> asks for it.</summary>
/// <param name="Name">Its name.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonView(string Name)
{
    private const float FieldOfView = MathF.PI / 4;

    /// <summary>How far the viewer has walked round the mesh, in degrees: 0 looks along Y from below 0, 90 against X.</summary>
    public double Turn { get; init; }

    /// <summary>How far up the viewer has climbed, in degrees from -90 to 90.</summary>
    public double Up { get; init; }

    /// <summary>The side of the picture in dots.</summary>
    public int Size { get; init; } = 512;

    /// <summary>Whether the colours are shown as they are, without light.</summary>
    public bool Flat { get; init; }

    /// <summary>Whether what is far looks as large as what is near.</summary>
    public bool Parallel { get; init; }

    /// <summary>Whether the ground is clear, and not light grey.</summary>
    public bool Clear { get; init; }

    /// <summary>What fills the picture.</summary>
    public PolygonFit Fit { get; init; } = PolygonFit.Sphere;

    /// <summary>How much larger the picture is than that.</summary>
    public double Room { get; init; } = 1.05;

    /// <summary>How the bones are turned for the picture, from the rest; not at all when empty.</summary>
    public IReadOnlyList<PolygonTurn> Pose { get; init; } = [];

    /// <summary>Whether a face is drawn from behind too, and not only where a game that leaves backs out would draw it.</summary>
    public bool Backs { get; init; } = true;

    /// <summary>
    /// The bones whose points fill the picture as they lie in the pose, those of all bones that hang on them with them; all
    /// points when empty.
    /// </summary>
    public IReadOnlyList<string> On { get; init; } = [];

    /// <summary>What fills the picture, in shares of the mesh's box at rest whatever the pose; the whole of it when null.</summary>
    public PolygonBox? Box { get; init; }

    /// <summary>Whether the bones are drawn over the picture, those inside the mesh too.</summary>
    public bool Bones { get; init; }

    /// <summary>The mesh in the view's pose.</summary>
    /// <param name="mesh">The mesh at rest.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public PolygonMesh Posed(PolygonMesh mesh, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        return Pose.Count == 0 ? mesh : new PoseStep([], Pose).Run(mesh.With(clips: []), null, cancellationToken);
    }

    /// <summary>What is drawn for the view: the mesh in its pose, with or without the backs of its faces.</summary>
    /// <param name="mesh">The mesh at rest.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public Model ModelOf(PolygonMesh mesh, CancellationToken cancellationToken = default) =>
        PolygonToModel.Of(Posed(mesh, cancellationToken), false, cancellationToken, Backs, clips: false);

    /// <summary>Whether another view shows the same model, only from elsewhere.</summary>
    /// <param name="other">The other view.</param>
    public bool ShowsTheSameAs(PolygonView other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Backs == other.Backs && Pose.SequenceEqual(other.Pose);
    }

    /// <summary>The camera that sees a mesh so, for <see cref="ModelOf"/>.</summary>
    /// <param name="mesh">The mesh at rest.</param>
    /// <returns>The camera; its picture is square.</returns>
    /// <exception cref="MalformedFileException">There is no such bone, or no point that goes with it.</exception>
    public ModelCamera CameraOf(PolygonMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        PolygonMesh posed = Posed(mesh);
        (Vector3 low, Vector3 high) = posed.Points.Length > 0 ? posed.Bounds() : default;
        (Vector3 from, Vector3 to) =
            Box is PolygonBox part ? part.In(mesh.Bounds())
            : On.Count > 0 ? BoundsOn(posed)
            : (low, high);
        Vector3 box = to - from;
        float radius = MathF.Max(box.Length() / 2, 1e-6f);
        // All of the mesh is drawn, however little of it fills the picture.
        float reach = radius;
        if (Box is not null || On.Count > 0)
        {
            Vector3 centre = (from + to) / 2;
            reach = MathF.Max(radius, Vector3.Max(Vector3.Abs(low - centre), Vector3.Abs(high - centre)).Length());
        }

        float half = (Fit == PolygonFit.Front ? MathF.Max(MathF.Max(box.X, box.Z) / 2, 1e-6f) : radius) * (float)Room;
        // Seen in perspective the front lies nearer than the middle, and the sphere's rim is seen before its middle.
        float distance =
            Parallel ? reach * 3
            : Fit == PolygonFit.Front ? (half / MathF.Tan(FieldOfView / 2)) + (box.Y / 2)
            : half / MathF.Sin(FieldOfView / 2);
        ((float sin, float cos), (float rise, float level)) = (
            MathF.SinCos((float)double.DegreesToRadians(Turn)),
            MathF.SinCos((float)double.DegreesToRadians(Up))
        );
        var towards = new Vector3(sin * level, -cos * level, rise);
        Vector3 middle = PolygonMesh.YUp((from + to) / 2);
        return new ModelCamera
        {
            Target = middle,
            Position = middle + (PolygonMesh.YUp(towards) * distance),
            Up = PolygonMesh.YUp(new Vector3(-sin * rise, cos * rise, level)),
            VerticalFieldOfView = FieldOfView,
            ParallelHeight = Parallel ? half * 2 : null,
            Near = MathF.Max(distance - (reach * 1.01f), distance * 1e-3f),
            Far = distance + (reach * 1.01f),
        };
    }

    /// <summary>The box round the points that go most with one of the view's bones.</summary>
    private (Vector3 From, Vector3 To) BoundsOn(PolygonMesh posed)
    {
        PolygonSkin skin = posed.Skin ?? throw new MalformedFileException(PolygonSkin.None);
        bool[] under = skin.Under([.. On.Select(skin.Number)], PolygonSkin.ParentsFirst(skin.Bones));
        (Vector3 from, Vector3 to) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
        for (int point = 0; point < posed.Points.Length; point++)
        {
            (int bone, float most) = (0, 0);
            foreach ((int other, float weight) in PolygonSkin.Of(skin.Weights.Span[point]))
            {
                if (weight > most)
                    (bone, most) = (other, weight);
            }

            if (most > 0 && under[bone])
                (from, to) = (Vector3.Min(from, posed.Points.Span[point]), Vector3.Max(to, posed.Points.Span[point]));
        }

        return from.X <= to.X
            ? (from, to)
            : throw new MalformedFileException($"the view '{Name}': no point goes with '{string.Join("', '", On)}'");
    }
}

/// <summary>A part of a mesh's box, by two of its corners in shares of it: 0 is the lower end of each axis and 1 the upper.</summary>
/// <param name="From">The lower corner.</param>
/// <param name="To">The upper corner.</param>
[Experimental("DRMODEL001")]
public readonly record struct PolygonBox(Vector3 From, Vector3 To)
{
    /// <summary>Where it lies in a box.</summary>
    internal (Vector3 From, Vector3 To) In((Vector3 From, Vector3 To) box) =>
        (box.From + (From * (box.To - box.From)), box.From + (To * (box.To - box.From)));
}
