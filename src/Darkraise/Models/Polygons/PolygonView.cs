using System.Diagnostics.CodeAnalysis;
using System.Globalization;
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

    /// <summary>The clip of the mesh whose <see cref="Moments"/> are shown, each in a picture of its own; none when null.</summary>
    public string? Clip { get; init; }

    /// <summary>The moments of the clip.</summary>
    public IReadOnlyList<PolygonMoment> Moments { get; init; } = [];

    /// <summary>The name of each picture: the view's, and behind it the number of the moment where there are some.</summary>
    public IReadOnlyList<string> ShotNames =>
        Clip is null
            ? [Name]
            : [.. Enumerable.Range(0, Moments.Count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{Name}-{i}"))];

    /// <summary>The mesh in the view's pose.</summary>
    /// <param name="mesh">The mesh at rest.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public PolygonMesh Posed(PolygonMesh mesh, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        return Pose.Count == 0 ? mesh : new PoseStep([], Pose).Run(mesh.With(clips: []), null, cancellationToken);
    }

    /// <summary>
    /// What is drawn for the view: the mesh in its pose, with or without the backs of its faces. For the moments of a clip it is the
    /// mesh at rest, and each <see cref="PolygonShot"/> says how it stands.
    /// </summary>
    /// <param name="mesh">The mesh at rest.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public Model ModelOf(PolygonMesh mesh, CancellationToken cancellationToken = default) =>
        PolygonToModel.Of(
            Clip is null ? Posed(mesh, cancellationToken) : mesh.With(clips: [ClipShots.ClipOf(this, mesh)]),
            false,
            cancellationToken,
            Backs,
            clips: Clip is not null
        );

    /// <summary>Its pictures, one after the other.</summary>
    /// <param name="mesh">The mesh at rest.</param>
    /// <param name="model">What <see cref="ModelOf"/> gives for it, or for another view that <see cref="ShowsTheSameAs"/> this one.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <exception cref="MalformedFileException">There is no such clip or bone, or a moment lies past the end of the clip.</exception>
    public IEnumerable<PolygonShot> Shots(PolygonMesh mesh, Model model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(model);
        return Clip is null
            ? [new PolygonShot(Name, CameraOf(mesh), Bones ? Posed(mesh, cancellationToken).Skin : null, default)]
            : new ClipShots(this, mesh, model).All(cancellationToken);
    }

    /// <summary>Whether another view shows the same model, only from elsewhere.</summary>
    /// <param name="other">The other view.</param>
    public bool ShowsTheSameAs(PolygonView other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Backs == other.Backs && Clip == other.Clip && Pose.SequenceEqual(other.Pose);
    }

    /// <summary>The camera that sees a mesh so, for <see cref="ModelOf"/>.</summary>
    /// <param name="mesh">The mesh at rest.</param>
    /// <returns>The camera; its picture is square.</returns>
    /// <exception cref="MalformedFileException">There is no such bone, or no point that goes with it.</exception>
    public ModelCamera CameraOf(PolygonMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        return CameraOf(mesh, Posed(mesh), null, null);
    }

    /// <summary>The camera that sees a mesh in some pose.</summary>
    /// <param name="mesh">The mesh at rest.</param>
    /// <param name="posed">The mesh as it stands.</param>
    /// <param name="all">What fills the picture when nothing else says it; the mesh as it stands when null.</param>
    /// <param name="look">Where the camera looks in place of all that.</param>
    internal ModelCamera CameraOf(PolygonMesh mesh, PolygonMesh posed, (Vector3 From, Vector3 To)? all, PolygonLook? look)
    {
        (Vector3 low, Vector3 high) = posed.Points.Length > 0 ? posed.Bounds() : default;
        if (look is PolygonLook own)
        {
            float width = (float)own.Across / 2;
            float far = MathF.Max(Vector3.Max(Vector3.Abs(low - own.Centre), Vector3.Abs(high - own.Centre)).Length(), width);
            return Camera(own.Centre, own.Turn, own.Up, width, Parallel ? far * 3 : width / MathF.Tan(FieldOfView / 2), far);
        }

        (Vector3 from, Vector3 to) =
            Box is PolygonBox part ? part.In(mesh.Bounds())
            : On.Count > 0 ? BoundsOn(posed)
            : all ?? (low, high);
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
        return Camera((from + to) / 2, Turn, Up, half, distance, reach);
    }

    private ModelCamera Camera(Vector3 centre, double turn, double up, float half, float distance, float reach)
    {
        ((float sin, float cos), (float rise, float level)) = (
            MathF.SinCos((float)double.DegreesToRadians(turn)),
            MathF.SinCos((float)double.DegreesToRadians(up))
        );
        var towards = new Vector3(sin * level, -cos * level, rise);
        Vector3 middle = PolygonMesh.YUp(centre);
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
