using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Models;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Mesh files as text, for the tests.</summary>
internal static class Polygons
{
    /// <summary>A square of one metre, flat on the ground, with everything a file can hold.</summary>
    public const string Leaf = """
        "version": 1, "name": "leaf", "points": [0,0,0, 1,0,0, 1,1,0, 0,1,0.5], "sizes": [4], "corners": [0,1,2,3],
        "materials": [{ "name": "green", "colour": [0.2, 0.5, 0.1] }], "faceMaterials": [0],
        "uvs": [{ "name": "UVMap", "values": [0,0, 1,0, 1,1, 0,1] }],
        "colours": [{ "name": "Col", "values": [1,1,1,0, 0.9,0.9,0.9,0.25, 0.8,0.8,0.8,1, 0.7,0.7,0.7,0.5] }],
        "normals": [0,0,1, 0,0,1, 0,0,1, 0,0,1], "marks": [{ "name": "no_strip", "faces": [0] }],
        "nodes": [{ "name": "socket.a", "place": [0,0,1], "turn": [0,0,0.6,0.8], "scale": 2 }]
        """;

    /// <summary>The least a file can hold: one triangle.</summary>
    public const string Triangle =
        """ "version": 1, "points": [0,0,0, 1,0,0, 1,1,0], "sizes": [3], "corners": [0,1,2], "materials": [{ "name": "a" }] """;

    public static PolygonMeshFile Read(
        string members,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => PolygonMeshFile.Read(Encoding.UTF8.GetBytes("{" + members + "}"), limits, cancellationToken);

    public static byte[] Write(PolygonMeshFile file)
    {
        using var stream = new MemoryStream();
        file.Write(stream);
        return stream.ToArray();
    }

    /// <summary>Steps as a file has them that holds a mesh.</summary>
    public static IReadOnlyList<PolygonStep> StepsOf(PolygonMesh mesh, string steps)
    {
        string text = Encoding.UTF8.GetString(Write(new PolygonMeshFile(mesh, [])));
        return PolygonMeshFile.Read(Encoding.UTF8.GetBytes($"{text[..text.LastIndexOf('}')]}, \"steps\": [{steps}] }}")).Steps;
    }

    /// <summary>Numbers as a file holds them in base64.</summary>
    public static string Base64<T>(params ReadOnlySpan<T> values)
        where T : unmanaged => "\"" + Convert.ToBase64String(MemoryMarshal.AsBytes(values)) + "\"";

    /// <summary>A mesh of one material, "a", with faces of any size.</summary>
    public static PolygonMesh Of(Vector3[] points, params int[][] faces) =>
        new()
        {
            Name = "mesh",
            Points = points,
            Sizes = faces.Select(face => face.Length).ToArray(),
            Corners = faces.SelectMany(face => face).ToArray(),
            Materials = [new PolygonMaterial("a", Vector3.One)],
        };

    /// <summary>The same mesh with one UV layer, "UVMap".</summary>
    public static PolygonMesh With(PolygonMesh mesh, params Vector2[] uvs) =>
        new()
        {
            Name = mesh.Name,
            Points = mesh.Points,
            Sizes = mesh.Sizes,
            Corners = mesh.Corners,
            Materials = mesh.Materials,
            Uvs = [new PolygonLayer<Vector2>("UVMap", uvs)],
        };

    /// <summary>The points turned about the origin, each number another way; 0 leaves them as they are.</summary>
    public static Vector3[] Turned(int seed, params Vector3[] points)
    {
        Quaternion turn = Turn(seed);
        return [.. points.Select(point => Vector3.Transform(point, turn))];
    }

    /// <summary>The turn that <see cref="Turned"/> takes.</summary>
    public static Quaternion Turn(int seed)
    {
        var dice = new Random(seed);
        return seed == 0
            ? Quaternion.Identity
            : Quaternion.CreateFromYawPitchRoll(dice.NextSingle() * 6, dice.NextSingle() * 6, dice.NextSingle() * 6);
    }

    /// <summary>A cube from -1 to 1.</summary>
    public static PolygonMesh Cube() =>
        Of(
            [.. Enumerable.Range(0, 8).Select(i => new Vector3((i & 1) * 2 - 1, (i & 2) - 1, ((i & 4) / 2) - 1))],
            [0, 2, 3, 1],
            [4, 5, 7, 6],
            [0, 1, 5, 4],
            [2, 6, 7, 3],
            [0, 4, 6, 2],
            [1, 3, 7, 5]
        );

    /// <summary>The mesh made larger or smaller about the origin.</summary>
    public static PolygonMesh Scaled(PolygonMesh mesh, float by, Vector3 to = default) =>
        Of([.. mesh.Points.ToArray().Select(p => (p * by) + to)], FacesOf(mesh));

    /// <summary>The mesh with every face seen from its other side.</summary>
    public static PolygonMesh Reversed(PolygonMesh mesh) =>
        Of(mesh.Points.ToArray(), [.. FacesOf(mesh).Select(face => face.Reverse().ToArray())]);

    /// <summary>Several meshes in one, with no point in common.</summary>
    public static PolygonMesh Together(params PolygonMesh[] meshes)
    {
        var points = new List<Vector3>();
        var faces = new List<int[]>();
        foreach (PolygonMesh mesh in meshes)
        {
            int first = points.Count;
            points.AddRange(mesh.Points.ToArray());
            faces.AddRange(FacesOf(mesh).Select(face => face.Select(point => first + point).ToArray()));
        }

        return Of([.. points], [.. faces]);
    }

    /// <summary>The mesh with every face cut into triangles.</summary>
    public static PolygonMesh Triangled(PolygonMesh mesh)
    {
        int[][] faces =
        [
            .. FacesOf(mesh).SelectMany(face => new int[][] { [face[0], face[1], face[2]], [face[0], face[2], face[3]] }),
        ];
        return Of(mesh.Points.ToArray(), faces);
    }

    /// <summary>The points of each face.</summary>
    public static int[][] FacesOf(PolygonMesh mesh)
    {
        int first = 0;
        return
        [
            .. mesh
                .Sizes.ToArray()
                .Select(size =>
                {
                    int[] face = mesh.Corners.Slice(first, size).ToArray();
                    first += size;
                    return face;
                }),
        ];
    }

    /// <summary>How much a point goes with a bone.</summary>
    public static float WeightOf(JointInfluences at, int bone) =>
        (at.Joint0 == bone ? at.Weights.X : 0)
        + (at.Joint1 == bone ? at.Weights.Y : 0)
        + (at.Joint2 == bone ? at.Weights.Z : 0)
        + (at.Joint3 == bone ? at.Weights.W : 0);

    /// <summary>The area of all faces.</summary>
    public static double AreaOf(PolygonMesh mesh) =>
        FacesOf(mesh)
            .Sum(face =>
                Enumerable
                    .Range(1, face.Length - 2)
                    .Select(i =>
                        Vector3.Cross(
                            mesh.Points.Span[face[i]] - mesh.Points.Span[face[0]],
                            mesh.Points.Span[face[i + 1]] - mesh.Points.Span[face[0]]
                        )
                    )
                    .Aggregate(Vector3.Zero, (sum, cross) => sum + cross)
                    .Length() / 2
            );

    /// <summary>Squares of one metre side by side, row by row, as high as <paramref name="height"/> says.</summary>
    public static PolygonMesh Grid(int columns, int rows, Func<int, int, float>? height = null)
    {
        int width = columns + 1;
        Vector3[] points =
        [
            .. Enumerable
                .Range(0, width * (rows + 1))
                .Select(i => new Vector3(i % width, i / width, height?.Invoke(i % width, i / width) ?? 0)),
        ];
        int[][] faces =
        [
            .. Enumerable
                .Range(0, columns * rows)
                .Select(i => (i / columns * width) + (i % columns))
                .Select(first => new[] { first, first + 1, first + width + 1, first + width }),
        ];
        return Of(points, faces);
    }
}
