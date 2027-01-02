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
        checks.Add(new("Models/Polygons", "A creased cube stays a cube, one creased by half lies between", Crease));
        checks.Add(new("Models/Polygons", "A doll gets bones from marks, each in the middle of its limb", FindJoints));
        checks.Add(new("Models/Polygons", "Its weights are found, the same with one thread and with eight", FindWeights));
        checks.Add(new("Models/Polygons", "Bones are merged, renamed and posed, and a mark follows them", ChangeBones));
        checks.Add(new("Models/Polygons", "An open skirt gets backs, a closed cube none", Backs));
        checks.Add(new("Models/Polygons", "A doll with bones is written as FBX and GLB, which both readers read", WriteSkinned));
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

    private static void Crease(CheckContext context)
    {
        PolygonMesh cube = Read(Cube).Mesh;
        float whole = Corner(new PolygonCreases(55, []));
        float half = Corner(new PolygonCreases(180, []));
        context.Require(MathF.Abs(whole + 1) < 1e-6f, $"the corner of the creased cube lies at {whole}");
        context.Require(MathF.Abs(half + (1 / 2f)) < 1e-6f, $"a cube without a sharp edge has its corner at {half}");
        PolygonMesh marked = new MarkStep("all") { Materials = ["wood"] }.Run(cube);
        float soft = new SoftenStep(2, []) { Crease = new PolygonCreases(55, [new("all", 0.25)]) }
            .Run(marked)
            .Points.Span[0]
            .X;
        context.Require(soft is > -0.99f and < -0.51f, $"the corner of the softly creased cube lies at {soft}");

        float Corner(PolygonCreases crease) =>
            new SoftenStep(2, []) { Crease = crease }
                .Run(cube)
                .Points.Span[0]
                .X;
    }

    private static void FindJoints(CheckContext context)
    {
        PolygonSkin skin = Rigged().Skin!;
        context.Require(skin.Bones.Count == 22, $"{skin.Bones.Count} bones");
        foreach ((string name, Vector3 place) in Joints)
        {
            PolygonBone bone = skin.Bones.Single(bone => bone.Name == name);
            float off = Vector3.Distance(bone.Place, place);
            context.Require(off < 0.03f, $"{name} is {off} m from where it has to be");
        }

        string wrong = "";
        try
        {
            Read(Doll("[5, 5]")).Steps[0].Run(Read(Doll("[5, 5]")).Mesh);
        }
        catch (MalformedFileException error)
        {
            wrong = error.Message;
        }

        context.Require(wrong.Contains("LeftElbow", StringComparison.Ordinal), $"a mark beside the doll says '{wrong}'");
    }

    private static void FindWeights(CheckContext context)
    {
        PolygonMesh doll = Rigged();
        PolygonSkin skin = doll.Skin!;
        context.Require(skin.Unweighted == 0, $"{skin.Unweighted} points go with no bone");
        for (int i = 0; i < doll.Points.Length; i++)
        {
            JointInfluences at = skin.Weights.Span[i];
            float sum = Vector4.Dot(at.Weights, Vector4.One);
            context.Require(MathF.Abs(sum - 1) < 1e-4f, $"the weights of point {i} are {sum} together");
            string side = skin.Bones[at.Joint0].Name;
            float x = doll.Points.Span[i].X;
            bool other =
                x > 0.2f
                    ? side.StartsWith("Right", StringComparison.Ordinal)
                    : x < -0.2f && side.StartsWith("Left", StringComparison.Ordinal);
            context.Require(!other, $"point {i} at {x} goes with {side}");
        }

        context.Require(Bytes(doll).AsSpan().SequenceEqual(Bytes(Rigged())), "two runs differ");
    }

    private static void ChangeBones(CheckContext context)
    {
        PolygonMesh doll = Rigged();
        var change = new BonesStep([], 0.05, ["LeftHand"], [new("Head", "Skull")], [], []);
        PolygonMesh changed = change.Run(doll);
        string[] names = [.. changed.Skin!.Bones.Select(bone => bone.Name)];
        context.Require(names.Length == 21 && names.Contains("Skull"), $"the bones are {string.Join(' ', names)}");
        context.Require(changed.Skin.Unweighted == 0, $"{changed.Skin.Unweighted} points lost their weights");
        PolygonMesh marked = new MarkStep("skull") { Bones = ["Skull"] }.Run(changed);
        int faces = marked.Marks.Single().Faces.ToArray().Count(isIn => isIn);
        context.Require(faces is > 0 and < 20, $"{faces} faces go with the skull");
        PolygonMesh posed = new PoseStep([], [new("RightForeArm", 'y', 90)]).Run(changed);
        Vector3 elbow = Joints["RightForeArm"];
        Vector3 hand = posed.Skin!.Bones.Single(bone => bone.Name == "RightHand").Place;
        context.Require(
            MathF.Abs(hand.X - elbow.X) < 0.03f && MathF.Abs(MathF.Abs(hand.Z - elbow.Z) - 0.22f) < 0.03f,
            $"the bent arm's hand is at {hand}"
        );
    }

    private static void Backs(CheckContext context)
    {
        PolygonMesh cube = Read(Cube).Mesh;
        var step = new BacksStep(
            0.01f,
            16,
            10,
            [
                [],
            ]
        );
        context.Require(step.Run(cube).Sizes.Length == 6, "a closed cube got backs");
        PolygonMesh open = Read(
            Cube.Replace("[4, 4, 4, 4, 4, 4]", "[4, 4, 4, 4]", StringComparison.Ordinal)
                .Replace("3,2,1,0, 4,5,6,7, ", "", StringComparison.Ordinal)
        ).Mesh;
        PolygonMesh done = step.Run(open);
        context.Require(done.Sizes.Length == 8, $"the open one has {done.Sizes.Length} faces");
        float least = done.Points.ToArray().Min(point => MathF.Max(MathF.Abs(point.X), MathF.Abs(point.Y)));
        context.Require(MathF.Abs(least - 0.99f) < 1e-3f, $"a back lies {least} from the middle");
    }

    private static void WriteSkinned(CheckContext context)
    {
        PolygonMesh doll = Rigged();
        using var fbx = new MemoryStream();
        FbxWriter.Write(doll, fbx);
        using IByteSource fbxSource = ByteSource.FromMemory(fbx.ToArray());
        Hold(new FbxReader().Read(fbxSource, new ModelReadOptions()), "FBX");
        using var glb = new MemoryStream();
        GlbWriter.Write(doll.ToModel(), glb);
        using IByteSource glbSource = ByteSource.FromMemory(glb.ToArray());
        Hold(new GltfReader().Read(glbSource, new ModelReadOptions()), "GLB");

        void Hold(Model model, string what)
        {
            PolygonMesh opened = PolygonModel.Open(model, "doll");
            context.Require(opened.Skin?.Bones.Count == 22, $"{what}: {opened.Skin?.Bones.Count} bones");
            context.Require(opened.TriangleCount == doll.TriangleCount, $"{what}: {opened.TriangleCount} triangles");
            foreach (PolygonBone bone in doll.Skin!.Bones)
            {
                PolygonBone read = opened.Skin!.Bones.Single(other => other.Name == bone.Name);
                float off = Vector3.Distance(read.Place, bone.Place);
                context.Require(off < 1e-5f, $"{what}: {bone.Name} is {off} m off");
            }
        }
    }

    // Boxes that reach into each other, of which the doll is made: the trunk with neck and head, and one side of the limbs.
    private static readonly (Vector3 From, Vector3 To)[] Middle =
    [
        (new(-0.14f, -0.09f, 0.8f), new(0.14f, 0.09f, 1.3f)),
        (new(-0.04f, -0.04f, 1.28f), new(0.04f, 0.04f, 1.42f)),
        (new(-0.09f, -0.09f, 1.4f), new(0.09f, 0.09f, 1.64f)),
    ];

    private static readonly (Vector3 From, Vector3 To)[] Left =
    [
        (new(0.12f, -0.045f, 1.19f), new(0.4f, 0.045f, 1.29f)),
        (new(0.38f, -0.04f, 1.2f), new(0.8f, 0.04f, 1.28f)),
        (new(0.03f, -0.07f, 0.42f), new(0.13f, 0.07f, 0.84f)),
        (new(0.035f, -0.06f, 0.05f), new(0.125f, 0.06f, 0.44f)),
        (new(0.03f, -0.18f, 0), new(0.13f, 0.06f, 0.07f)),
    ];

    private static readonly Dictionary<string, Vector3> Joints = new(StringComparer.Ordinal)
    {
        ["Neck"] = new(0, 0, 1.31f),
        ["LeftArm"] = new(0.16f, 0, 1.24f),
        ["LeftForeArm"] = new(0.39f, 0, 1.24f),
        ["RightForeArm"] = new(-0.39f, 0, 1.24f),
        ["LeftHand"] = new(0.61f, 0, 1.24f),
        ["LeftLeg"] = new(0.08f, 0, 0.43f),
        ["RightLeg"] = new(-0.08f, 0, 0.43f),
    };

    private static PolygonMesh Rigged() => Doll(null, "").Mesh;

    /// <summary>The doll with bones, and what more steps made of it.</summary>
    /// <param name="steps">The steps after those that give it bones, as a mesh file has them.</param>
    internal static PolygonWork Done(string steps) => Doll(null, ", " + steps);

    private static PolygonWork Doll(string? elbow, string steps)
    {
        PolygonMeshFile file = Read(
            Doll(elbow).Replace("""{ "do": "weights" }""", """{ "do": "weights" }""" + steps, StringComparison.Ordinal)
        );
        var work = new PolygonWork(file.Mesh);
        foreach (PolygonStep step in file.Steps)
            work.Do(step);
        return work;
    }

    /// <summary>The doll's file: one side of it marked on a picture of its front, 200 dots a side.</summary>
    private static string Doll(string? elbow)
    {
        const float Half = 1.64f / 2 * 1.05f;
        (Vector3 From, Vector3 To)[] boxes =
        [
            .. Middle,
            .. Left,
            .. Left.Select(box => (box.From with { X = -box.To.X }, box.To with { X = -box.From.X })),
        ];
        string points = string.Join(
            ",",
            boxes.SelectMany(box =>
                Enumerable
                    .Range(0, 8)
                    .Select(i =>
                        FormattableString.Invariant(
                            $"{((i + 1) / 2 % 2 == 0 ? box.From.X : box.To.X)},{(i % 4 < 2 ? box.From.Y : box.To.Y)},{(i < 4 ? box.From.Z : box.To.Z)}"
                        )
                    )
            )
        );
        int[] sides = [3, 2, 1, 0, 4, 5, 6, 7, 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 3, 0, 4, 7];
        string corners = string.Join(",", boxes.SelectMany((_, box) => sides.Select(corner => corner + (8 * box))));
        return $$"""
            { "version": 1, "name": "doll", "points": [{{points}}],
              "sizes": [{{string.Join(",", Enumerable.Repeat(4, 6 * boxes.Length))}}], "corners": [{{corners}}],
              "materials": [{ "name": "cloth" }],
              "views": [{ "name": "front", "size": 200, "parallel": true, "fit": "front" }],
              "steps": [{ "do": "skeleton", "view": "front", "marks": {
                "neck": {{Dot(0, 1.31f)}}, "head": {{Dot(0, 1.42f)}}, "LeftShoulder": {{Dot(0.16f, 1.24f)}},
                "LeftElbow": {{elbow ?? Dot(0.39f, 1.24f)}}, "LeftWrist": {{Dot(0.61f, 1.24f)}}, "LeftHip": {{Dot(0.08f, 0.82f)}},
                "LeftKnee": {{Dot(0.08f, 0.43f)}}, "LeftAnkle": {{Dot(0.08f, 0.06f)}}, "LeftToe": {{Dot(0.08f, 0.03f)}} } },
                { "do": "weights" }] }
            """;

        static string Dot(float x, float z) =>
            FormattableString.Invariant($"[{100 + (x / Half * 100)}, {100 - ((z - 0.82f) / Half * 100)}]");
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
