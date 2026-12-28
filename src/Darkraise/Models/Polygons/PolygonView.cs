using System.Diagnostics.CodeAnalysis;
using System.Numerics;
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

    /// <summary>The camera that sees a mesh so, for its <see cref="PolygonMesh.ToModel"/>.</summary>
    /// <param name="mesh">The mesh.</param>
    /// <returns>The camera; its picture is square.</returns>
    public ModelCamera CameraOf(PolygonMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        (Vector3 from, Vector3 to) = mesh.Points.Length > 0 ? mesh.Bounds() : default;
        Vector3 box = to - from;
        float radius = MathF.Max(box.Length() / 2, 1e-6f);
        float half = (Fit == PolygonFit.Front ? MathF.Max(MathF.Max(box.X, box.Z) / 2, 1e-6f) : radius) * (float)Room;
        // Seen in perspective the front lies nearer than the middle, and the sphere's rim is seen before its middle.
        float distance =
            Parallel ? radius * 3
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
            Near = MathF.Max(distance - (radius * 1.01f), distance * 1e-3f),
            Far = distance + (radius * 1.01f),
        };
    }
}
