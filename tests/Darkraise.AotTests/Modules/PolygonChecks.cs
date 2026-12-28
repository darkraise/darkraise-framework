using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Editing;
using Darkraise.Models.Fbx;
using Darkraise.Models.Gltf;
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
        checks.Add(
            new("Models/Polygons", "A GLB is opened as one mesh in metres, Z up, and the middle of three is cut out", Open)
        );
        checks.Add(new("Models/Polygons", "A torn cube is welded, closed and turned outwards", Mend));
        checks.Add(
            new("Models/Polygons", "A round cube is made lighter, laid out and gets its look baked, twice the same", Bake)
        );
        checks.Add(new("Models/Editing", "MikkTangents gives a square and its mirror tangents of either side", Tangents));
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

    private static void Open(CheckContext context)
    {
        PolygonMeshFile file = Read(Cube);
        PolygonMesh round = file.Steps[0].Run(file.Mesh);
        var row = new PolygonMesh
        {
            Name = "row",
            Points = new[] { -4f, 0f, 4f }
                .SelectMany(x => round.Points.ToArray().Select(p => p + new Vector3(x, 0, 0)))
                .ToArray(),
            Sizes = Enumerable.Repeat(4, 3 * 96).ToArray(),
            Corners = Enumerable
                .Range(0, 3)
                .SelectMany(i => round.Corners.ToArray().Select(corner => corner + (98 * i)))
                .ToArray(),
            Materials = round.Materials,
        };
        using var glb = new MemoryStream();
        GlbWriter.Write(row.ToModel(), glb);
        using IByteSource source = ByteSource.FromMemory(glb.ToArray());
        PolygonMesh opened = PolygonModel.Open(new GltfReader().Read(source, new ModelReadOptions()), "row");
        context.Require(opened.Points.Length == 294 && opened.TriangleCount == 576, $"{opened.Points.Length} points");
        float high = opened.Points.ToArray().Max(p => p.Z);
        context.Require(MathF.Abs(high - round.Points.ToArray().Max(p => p.Z)) < 1e-6f, $"it is {high} high");
        PolygonMesh middle = new SplitStep(3, 1).Run(opened);
        context.Require(
            middle.TriangleCount == 192 && middle.Points.ToArray().All(p => MathF.Abs(p.X) <= 1),
            $"the middle one has {middle.TriangleCount} triangles"
        );
    }

    private static void Mend(CheckContext context)
    {
        PolygonMesh cube = Read(Cube).Mesh;
        int[] corners = cube.Corners.ToArray();
        // One side is left out and another looks inwards, and no two sides share a point.
        Array.Reverse(corners, 4, 4);
        var torn = new PolygonMesh
        {
            Name = "torn",
            Points = corners[..20].Select(corner => cube.Points.Span[corner]).ToArray(),
            Sizes = Enumerable.Repeat(4, 5).ToArray(),
            Corners = Enumerable.Range(0, 20).ToArray(),
            Materials = cube.Materials,
        };
        PolygonMesh whole = new TurnOutStep().Run(new MendStep(0.0005f, 32, 0).Run(torn));
        PolygonMeasures measures = PolygonMeasures.Of(whole);
        context.Require(whole.Points.Length == 8 && whole.TriangleCount == 12, $"{whole.TriangleCount} triangles");
        context.Require(measures is { OpenEdges: 0, Inward: 0 }, $"{measures.OpenEdges} open edges, inward {measures.Inward}");
    }

    private static void Bake(CheckContext context)
    {
        PolygonMeshFile file = Read(Cube);
        PolygonMesh round = file.Steps[0].Run(file.Mesh);
        PolygonWork first = Done();
        PolygonWork second = Done();
        BakedPictures made = first.Baked!;
        context.Require(first.Mesh.TriangleCount == 60 && first.Mesh.Uvs.Count == 1, $"{first.Mesh.TriangleCount} triangles");
        context.Require(made.Size == 64 && made.Mask.Length > 0, $"{made.Size} texels");
        context.Require(
            made.Colour.Span.SequenceEqual(second.Baked!.Colour.Span)
                && made.Normals.Span.SequenceEqual(second.Baked.Normals.Span),
            "two runs differ"
        );
        for (int i = 0; i < first.Mesh.Corners.Length; i++)
        {
            Vector3 outwards = Vector3.Normalize(first.Mesh.Points.Span[first.Mesh.Corners.Span[i]]);
            float along = Vector3.Dot(outwards, first.Mesh.Normals.Span[i]);
            context.Require(along > 0.9f, $"the normal of corner {i} is {along} along the way out");
        }

        PolygonWork Done()
        {
            var work = new PolygonWork(round);
            foreach (
                PolygonStep step in (PolygonStep[])
                    [
                        new KeepStep("round"),
                        new WeldStep(0, true),
                        new ReduceStep(60),
                        new UnwrapStep(64),
                        new BakeStep("round", 64),
                    ]
            )
                work.Do(step);
            return work;
        }
    }

    private static void Tangents(CheckContext context)
    {
        Vector3[] places = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 0, 0), new(1, 1, 0), new(0, 1, 0)];
        Vector3[] normals = [.. Enumerable.Repeat(Vector3.UnitZ, 6)];
        Vector4[] plain = MikkTangents.Of(places, normals, [.. places.Select(p => new Vector2(p.X, p.Y))]);
        Vector4[] mirrored = MikkTangents.Of(places, normals, [.. places.Select(p => new Vector2(1 - p.X, p.Y))]);
        context.Require(plain.All(t => Vector4.Distance(t, new(1, 0, 0, 1)) < 1e-6f), $"the square has {plain[0]}");
        context.Require(mirrored.All(t => Vector4.Distance(t, new(-1, 0, 0, -1)) < 1e-6f), $"its mirror has {mirrored[0]}");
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
