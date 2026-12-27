using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using Darkraise.Models.Polygons;

namespace Darkraise.AotTests.Modules;

/// <summary>The mesh file, its steps and the FBX writer, on the cube and the gutter of the format's page.</summary>
internal static class PolygonChecks
{
    private const string Cube = """
        { "version": 1, "name": "cube",
          "points": [-1,-1,-1, 1,-1,-1, 1,1,-1, -1,1,-1, -1,-1,1, 1,-1,1, 1,1,1, -1,1,1],
          "sizes": [4, 4, 4, 4, 4, 4],
          "corners": [3,2,1,0, 4,5,6,7, 0,1,5,4, 1,2,6,5, 2,3,7,6, 3,0,4,7],
          "materials": [{ "name": "wood" }], "steps": [{ "do": "soften", "levels": 2 }] }
        """;

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Models/Polygons", "A cube is rounded to the surface it stands for, with even normals", Soften));
        checks.Add(new("Models/Polygons", "The inside of a gutter is shaded by rays, the same bytes twice", Shade));
        checks.Add(new("Models/Polygons", "A round cube is taken down to fewer triangles, the same bytes twice", Reduce));
        checks.Add(new("Models/Fbx", "FbxWriter writes a mesh with faces, layers and nodes that FbxReader reads", WriteFbx));
    }

    private static void Soften(CheckContext context)
    {
        PolygonMeshFile file = Read(Cube);
        PolygonMesh mesh = file.Steps[0].Run(file.Mesh);
        context.Require(mesh.Sizes.Length == 96 && mesh.Points.Length == 98, $"{mesh.Sizes.Length} faces");
        // The mask of a corner where three edges meet: 9 of 24 the corner, 4 each edge's end, 1 each face's far corner.
        float corner = mesh.Points.Span[0].X;
        context.Require(MathF.Abs(corner + (1 / 2f)) < 1e-6f, $"the corner lies at {corner}");
        mesh = new EvenNormalsStep(2, ["wood"]).Run(mesh);
        for (int i = 0; i < mesh.Corners.Length; i++)
        {
            Vector3 outwards = Vector3.Normalize(mesh.Points.Span[mesh.Corners.Span[i]]);
            float along = Vector3.Dot(outwards, mesh.Normals.Span[i]);
            context.Require(along > 0.95f, $"the normal of corner {i} is {along} along the way out");
        }

        string wrong = "";
        try
        {
            Read(Cube.Replace("\"levels\"", "\"levles\"", StringComparison.Ordinal));
        }
        catch (MalformedFileException error)
        {
            wrong = error.Message;
        }

        context.Require(wrong.Contains("levels", StringComparison.Ordinal), $"a misspelt key says '{wrong}'");
    }

    private static void Shade(CheckContext context)
    {
        PolygonMeshFile file = Read(PolygonFormat.Example);
        float darkest = Done().Colours[0].Values.ToArray().Min(colour => colour.X);
        context.Require(darkest is >= 0.4f and < 0.95f, $"the darkest corner is {darkest}");
        context.Require(Bytes(Done()).AsSpan().SequenceEqual(Bytes(Done())), "two runs differ");

        PolygonMesh Done() => file.Steps.Take(3).Aggregate(file.Mesh, (mesh, step) => step.Run(mesh));
    }

    private static void Reduce(CheckContext context)
    {
        PolygonMeshFile file = Read(Cube);
        PolygonMesh round = file.Steps[0].Run(file.Mesh);
        PolygonMesh small = new ReduceStep(40).Run(round);
        context.Require(small.TriangleCount == 40, $"{small.TriangleCount} triangles");
        float nearest = small.Points.ToArray().Min(point => point.Length());
        context.Require(nearest > 0.75f * round.Points.ToArray().Min(point => point.Length()), $"a point sank to {nearest}");
        context.Require(Bytes(small).AsSpan().SequenceEqual(Bytes(new ReduceStep(40).Run(round))), "two runs differ");
    }

    private static void WriteFbx(CheckContext context)
    {
        PolygonMesh mesh = Read(PolygonFormat.Example).Mesh;
        using var output = new MemoryStream();
        FbxWriter.Write(mesh, output);
        using IByteSource source = ByteSource.FromMemory(output.ToArray());
        Model model = new FbxReader().Read(source, new ModelReadOptions());
        string nodes = string.Join(' ', model.Nodes.Select(node => node.Name));
        context.Require(nodes == "gutter spout", $"the nodes are {nodes}");
        context.Require(model.Materials is [{ Name: "tin" }], "the material is not tin");
        int triangles = model.Meshes.Sum(part => part.Primitives.Sum(primitive => primitive.Indices.Length / 3));
        context.Require(triangles == 4, $"{triangles} triangles");
    }

    private static PolygonMeshFile Read(string text) => PolygonMeshFile.Read(Encoding.UTF8.GetBytes(text));

    private static byte[] Bytes(PolygonMesh mesh)
    {
        using var output = new MemoryStream();
        new PolygonMeshFile(mesh, []).Write(output);
        return output.ToArray();
    }
}
