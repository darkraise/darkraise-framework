using System.Runtime.InteropServices;
using System.Text;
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
        file.Write(stream, CancellationToken.None);
        return stream.ToArray();
    }

    /// <summary>Numbers as a file holds them in base64.</summary>
    public static string Base64<T>(params ReadOnlySpan<T> values)
        where T : unmanaged => "\"" + Convert.ToBase64String(MemoryMarshal.AsBytes(values)) + "\"";
}
