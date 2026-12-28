using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Painting;

namespace Darkraise.Models.Polygons;

/// <summary>Lays a <see cref="PolygonMesh"/> out on one sheet.</summary>
[Experimental("DRMODEL001")]
internal static class PolygonUnwrap
{
    /// <summary>The name of the layer it makes, which most programs look for.</summary>
    public const string Layer = "UVMap";

    /// <summary>The mesh as triangles with one UV layer, on which each has a place of its own; pictures of its old layers go.</summary>
    public static PolygonMesh Unwrap(PolygonMesh mesh, UnwrapStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        (List<int> cut, List<int> faceOf) = PolygonMesh.Triangles(mesh, cancellationToken);
        if (cut.Count == 0)
            throw new MalformedFileException("the mesh has no triangle that could be laid out");
        int[] sizes = new int[faceOf.Count];
        Array.Fill(sizes, 3);
        PolygonMesh triangles = mesh.Take([.. cut], sizes, [.. faceOf]);
        var shape = new MeshPrimitive
        {
            Positions = triangles.Points.ToArray().Select(PolygonMesh.YUp).ToArray(),
            Indices = triangles.Corners.ToArray().Select(point => (uint)point).ToArray(),
        };
        TextureLayout layout = TextureLayout.Of(
            new Model
            {
                Nodes = [new ModelNode { Mesh = 0 }],
                SceneRoots = [0],
                Meshes = [new ModelMesh { Primitives = [shape] }],
            },
            step.Size,
            cancellationToken: cancellationToken
        );
        // The layout keeps the triangles in their order and gives a point once for each piece it is on. It lays them down as
        // they are seen from outside with V up, so V stays as it is; the other way round every piece would be mirrored.
        MeshPrimitive laid = layout.Model.Meshes[0].Primitives[0];
        Vector2[] uvs = Array.ConvertAll(laid.Indices.ToArray(), vertex => laid.TexCoords[0].Span[(int)vertex]);

        return triangles.With(
            uvs: [new PolygonLayer<Vector2>(Layer, uvs)],
            materials: [.. mesh.Materials.Select(material => material with { ColourPicture = null, NormalPicture = null })]
        );
    }
}
