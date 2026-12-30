using System.Numerics;
using System.Text;
using Darkraise.DependencyInjection;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Fbx;
using Darkraise.Models.Gltf;
using Darkraise.Models.Painting;
using Darkraise.Models.Polygons;
using Darkraise.Models.Rendering;
using Darkraise.Models.Rigging;
using Darkraise.Tests.Models.Comparing;
using Darkraise.Tests.Models.Painting;
using Darkraise.Tests.Models.Polygons;
using Darkraise.Tests.Models.Rigging;
using static Darkraise.Tests.Models.GltfTestFiles;

namespace Darkraise.Tests.Models;

public sealed class ModelsDocumentationTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-models-readme-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData("## Reading a model", "models")]
    [InlineData("## Writing GLB", "glb")]
    [InlineData("## Writing FBX", "fbx")]
    [InlineData("## Working on a mesh of any faces", "mesh")]
    [InlineData("### Making a finished model lighter", "lighter")]
    [InlineData("### Changing a model with bones", "guard")]
    [InlineData("### Giving a figure bones", "figure")]
    [InlineData("### Giving a figure clips", "clips")]
    [InlineData("## Rendering a model", "render")]
    [InlineData("## Animating a model", "animate")]
    [InlineData("## Measuring reference pictures", "look")]
    [InlineData("## Comparing with pictures", "compare")]
    [InlineData("## Building a figure", "build")]
    [InlineData("### Values with a name, sums and chance", "named")]
    [InlineData("## Painting a figure", "paint")]
    [InlineData("## Rigging a figure", "rig")]
    [InlineData("## Checking a walk", "walk")]
    public void ReadmeSample_IsTheRunnableMethod(string heading, string marker)
    {
        string root = RepositoryFiles.Root;
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Models", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == heading);
        Assert.True(section >= 0, $"the README has no '{heading}' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(
            RepositoryFiles.Path("tests/Darkraise.Core.Tests/Models/ModelsDocumentationTests.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == $"// README:{marker}");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public void ReadmeGlbSample()
    {
        Model model = ModelReaderRegistry.CreateDefault().ReadFile(WriteTriangle());
        string target = Path.Combine(_folder.FullName, "triangle.glb");

        // README:glb
        using var output = File.Create(target);
        GlbWriteResult result = GlbWriter.Write(model, output);
        string[] changed = [.. result.Notes.Select(note => $"{note.Kind}: {note.Message}")];
        // README:end

        output.Dispose();
        Assert.Empty(changed);
        Assert.Single(ModelReaderRegistry.CreateDefault().ReadFile(target).Meshes);
    }

    [Fact]
    public void ReadmeFbxSample()
    {
        string path = Path.Combine(_folder.FullName, "gutter.json");
        File.WriteAllText(path, PolygonFormat.Example);
        string target = Path.Combine(_folder.FullName, "gutter.fbx");

        // README:fbx
        PolygonMesh mesh = PolygonMeshFile.Read(path).Mesh;
        using var output = File.Create(target);
        FbxWriter.Write(mesh, output);
        // README:end

        output.Dispose();
        Model model = ModelReaderRegistry.CreateDefault().ReadFile(target);
        Assert.Equal(["gutter", "spout"], model.Nodes.Select(node => node.Name));
        Assert.Equal("tin", Assert.Single(model.Materials).Name);
    }

    [Fact]
    public void ReadmeMeshSample()
    {
        string path = Path.Combine(_folder.FullName, "gutter.json");
        File.WriteAllText(path, PolygonFormat.Example);

        // README:mesh
        PolygonMeshFile file = PolygonMeshFile.Read(path);
        PolygonMesh mesh = file.Mesh;
        foreach (PolygonStep step in file.Steps)
            mesh = step.Run(mesh);

        int triangles = mesh.TriangleCount;
        Model drawn = mesh.ToModel();
        // README:end

        Assert.Equal(["soften", "evenNormals", "shade", "reduce"], file.Steps.Select(step => step.Name));
        Assert.Equal(8, triangles);
        Assert.Equal(8, Assert.Single(drawn.Meshes).Primitives.Sum(part => part.Indices.Length / 3));
        Assert.Contains(mesh.Colours[0].Values.ToArray(), colour => colour.X < 0.95f);
    }

    [Fact]
    public void ReadmeLighterSample()
    {
        string folder = _folder.FullName;
        string path = Path.Combine(folder, "chair.json");
        File.WriteAllText(path, PolygonFormat.ModelExample);
        PolygonMesh cube = Polygons.Polygons.Triangled(Polygons.Polygons.Cube());
        // One step rounds by three levels at most.
        PolygonMesh round = new SoftenStep(3, []).Run(cube.With(materials: [new("wood", new Vector3(0.6f, 0.2f, 0.1f))]));
        round = new SoftenStep(2, []).Run(round);
        using (FileStream glb = File.Create(Path.Combine(folder, "chair.glb")))
            GlbWriter.Write(round.ToModel(), glb);

        // README:lighter
        PolygonMeshFile file = PolygonMeshFile.Read(path);
        var work = new PolygonWork(file.Mesh);
        foreach (PolygonStep step in file.Steps)
            work.Do(step);

        using (FileStream output = File.Create(Path.Combine(folder, "new.fbx")))
            FbxWriter.Write(work.Mesh, output);
        BakedPictures pictures = work.Baked!;
        File.WriteAllBytes(Path.Combine(folder, "new-colour.png"), pictures.Colour.Span);
        File.WriteAllBytes(Path.Combine(folder, "new-normals.png"), pictures.Normals.Span);
        // README:end

        Assert.InRange(round.TriangleCount, 6001, 30_000);
        Assert.InRange(work.Mesh.TriangleCount, 5000, 6000);
        Assert.Equal(0, PolygonMeasures.Of(work.Mesh).OpenEdges);
        Assert.Equal(["front", "side"], file.Views.Select(view => view.Name));
        ModelMaterial made = Assert.Single(
            ModelReaderRegistry.CreateDefault().ReadFile(Path.Combine(folder, "new.fbx")).Materials
        );
        Assert.Equal("chair", made.Name);
        Assert.True(File.Exists(Path.Combine(folder, "new-colour.png")) && File.Exists(Path.Combine(folder, "new-normals.png")));
    }

    [Fact]
    public void ReadmeGuardSample()
    {
        string folder = _folder.FullName;
        string path = Path.Combine(folder, "guard.json");
        File.WriteAllText(path, PolygonFormat.GuardExample);
        WriteGuard(Path.Combine(folder, "guard.glb"));

        // README:guard
        PolygonMeshFile file = PolygonMeshFile.Read(path);
        var work = new PolygonWork(file.Mesh);
        foreach (PolygonStep step in file.Steps)
            work.Do(step);

        PolygonSkin skin = work.Mesh.Skin!;
        int loose = skin.Unweighted;
        using (FileStream output = File.Create(Path.Combine(folder, "new.fbx")))
            FbxWriter.Write(work.Mesh, output);
        using (FileStream output = File.Create(Path.Combine(folder, "new.glb")))
            GlbWriter.Write(work.Mesh.ToModel(), output);
        // README:end

        Assert.Equal(0, loose);
        string[] bones = [.. skin.Bones.Select(bone => bone.Name)];
        Assert.Contains("Head", bones);
        Assert.Contains("LeftHandSocket", bones);
        Assert.DoesNotContain("Cape", bones);
        Vector3 along = skin.Bones[Array.IndexOf(bones, "LeftHand")].Place - skin.Bones[Array.IndexOf(bones, "LeftArm")].Place;
        Assert.True(Vector3.Normalize(along).X > 0.999f, $"the arm points to {along}");
        // Neither the cape behind it nor the sword before it is left.
        Assert.All(work.Mesh.Points.ToArray(), point => Assert.InRange(point.Y, -0.3f, 0.3f));
        Assert.True(work.Mesh.TriangleCount < new SoftenStep(1, []).Run(file.Mesh).TriangleCount);
        foreach (string made in new[] { "new.fbx", "new.glb" })
        {
            Model read = ModelReaderRegistry.CreateDefault().ReadFile(Path.Combine(folder, made));
            Assert.Equal(bones.Length, Assert.Single(read.Skins).Joints.Count);
        }
    }

    [Fact]
    public void ReadmeFigureSample()
    {
        string path = Path.Combine(_folder.FullName, "figure.json");
        File.WriteAllText(path, PolygonFormat.RigExample);
        TubeFigure figure = TubeFigure.Make(fingers: true);
        using (FileStream made = File.Create(Path.Combine(_folder.FullName, "figure.glb")))
            GlbWriter.Write(figure.Mesh.ToModel(), made);

        // The example's marks are those that an agent would write down for this figure.
        foreach (SkeletonStep step in PolygonMeshFile.Read(path).Steps.OfType<SkeletonStep>())
        {
            Assert.Equal(
                string.Join(", ", step.Marks.Select(mark => figure.Dot(mark.Key, step.View)).Select(at => $"{at.X:0} {at.Y:0}")),
                string.Join(", ", step.Marks.Select(mark => $"{mark.Value.X:0} {mark.Value.Y:0}"))
            );
        }

        // README:figure
        PolygonMeshFile file = PolygonMeshFile.Read(path);
        var work = new PolygonWork(file.Mesh);
        foreach (PolygonStep step in file.Steps)
            work.Do(step);

        string[] bones = [.. work.Mesh.Skin!.Bones.Select(bone => bone.Name)];
        PolygonMesh bent = file.Views[^1].Posed(work.Mesh);
        // README:end

        Assert.Equal(22 + 12, bones.Length);
        Assert.Equal(0, work.Mesh.Skin!.Unweighted);
        // The left hand is lowered, the right foot goes back or up.
        Assert.True(bent.Points.ToArray().Max(point => point.X) < 0.9f);
    }

    [Fact]
    public void ReadmeClipsSample()
    {
        string folder = _folder.FullName;
        string path = Path.Combine(folder, "dodge.json");
        File.WriteAllText(path, PolygonFormat.TypedExample);
        WriteGuard(Path.Combine(folder, "guard.glb"), head: "Head");

        // README:clips
        PolygonMeshFile file = PolygonMeshFile.Read(path);
        var work = new PolygonWork(file.Mesh);
        foreach (PolygonStep step in file.Steps)
            work.Do(step);

        ClipCheck check = work.Checks[0];
        double strays = check.Standing.Feet.Max(foot => foot.Strays);
        for (int clip = 0; clip < work.Mesh.Clips.Count; clip++)
        {
            using FileStream output = File.Create(Path.Combine(folder, $"new@{work.Mesh.Clips[clip].Name}.fbx"));
            FbxWriter.WriteClip(work.Mesh, clip, output);
        }
        // README:end

        Assert.Equal(("dodge", 0), (check.Clip.Name, check.Skin.TornEdges));
        Assert.InRange(strays, 0, 0.01);
        Assert.InRange(check.Feet.Depth, 0, 0.01);
        Model read = ModelReaderRegistry.CreateDefault().ReadFile(Path.Combine(folder, "new@dodge.fbx"));
        Assert.Equal(work.Mesh.Clips[0].Seconds, Assert.Single(read.Animations).Duration, 3);
        Assert.Empty(read.Meshes);
    }

    /// <summary>A made-up guard: a figure of tubes with its arms down, a cape on a bone of its own, a sword apart.</summary>
    private static void WriteGuard(string path, string head = "Bip Head")
    {
        TubeFigure figure = TubeFigure.Make(armsDown: true);
        PolygonMesh rigged = new WeightsStep(4).Run(new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh));
        PolygonSkin skin = rigged.Skin!;
        PolygonBone[] bones =
        [
            .. skin.Bones.Select(bone => bone.Name == "Head" ? bone with { Name = head } : bone),
            new PolygonBone("Cape", 3, new Vector3(0, 0.35f, 1.5f), Quaternion.Identity),
        ];
        PolygonMesh cape = Polygons.Polygons.Of(
            [new(-0.2f, 0.35f, 1.5f), new(0.2f, 0.35f, 1.5f), new(0.2f, 0.4f, 0.6f), new(-0.2f, 0.4f, 0.6f)],
            [0, 1, 2, 3]
        );
        PolygonMesh both = Polygons.Polygons.Together([figure.Mesh, cape]);
        both = both.With(
            skin: new PolygonSkin
            {
                Bones = bones,
                Weights = skin
                    .Weights.ToArray()
                    .Concat(Enumerable.Repeat(new JointInfluences((ushort)(bones.Length - 1), 0, 0, 0, Vector4.UnitX), 4))
                    .ToArray(),
            }
        );
        Model guard = both.ToModel();
        Model sword = TubeFigure.Tube(new(0.4f, -0.5f, 1), new(0.4f, -1.2f, 1), 0.02f).ToModel();
        guard = new Model
        {
            Meshes = [.. guard.Meshes, sword.Meshes[0]],
            Nodes = [.. guard.Nodes, new ModelNode { Name = "Sword", Mesh = guard.Meshes.Count }],
            SceneRoots = [.. guard.SceneRoots, guard.Nodes.Count],
            Materials = guard.Materials,
            Skins = guard.Skins,
        };
        using FileStream made = File.Create(path);
        GlbWriter.Write(guard, made);
    }

    private string WriteTriangle()
    {
        string path = Path.Combine(_folder.FullName, "source.gltf");
        File.WriteAllBytes(
            path,
            OnePrimitive(
                Floats(0, 0, 0, 1, 0, 0, 0, 1, 0),
                """
                "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0 } } ] } ],
                "accessors": [ { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" } ],
                "bufferViews": [ { "buffer": 0, "byteLength": 36 } ]
                """
            )
        );
        return path;
    }

    [Fact]
    public void ReadmeModelsSample()
    {
        string path = Path.Combine(_folder.FullName, "triangle.gltf");
        File.WriteAllBytes(
            path,
            OnePrimitive(
                Floats(0, 0, 0, 1, 0, 0, 0, 1, 0),
                """
                "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0 } } ] } ],
                "accessors": [ { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" } ],
                "bufferViews": [ { "buffer": 0, "byteLength": 36 } ],
                "extensionsUsed": [ "KHR_materials_specular" ]
                """
            )
        );

        // README:models
        ModelReaderRegistry readers = ModelReaderRegistry.CreateDefault();
        Model model = readers.ReadFile(path);

        int triangles = model.Meshes.Sum(mesh => mesh.Primitives.Sum(primitive => primitive.Indices.Length / 3));
        string[] skipped = [.. model.Report.Notes.Select(note => $"{note.Kind}: {note.Message}")];
        // README:end

        Assert.Equal(1, triangles);
        Assert.Contains("KHR_materials_specular", Assert.Single(skipped), StringComparison.Ordinal);
    }

    [Fact]
    public void ReadmeAnimateSample()
    {
        var model = new Model
        {
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) },
                            Indices = new uint[] { 0, 1, 2 },
                        },
                    ],
                },
            ],
            Nodes = [new ModelNode { Mesh = 0, Rest = NodeTransform.Identity }],
            Animations =
            [
                new ModelAnimation
                {
                    Channels =
                    [
                        new AnimationChannel
                        {
                            Node = 0,
                            Path = AnimationPath.Translation,
                            Times = new float[] { 0, 2 },
                            Values = new float[] { 0, 0, 0, 6, 0, 0 },
                        },
                    ],
                },
            ],
        };
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        float seconds = 1;

        // README:animate
        ModelAnimation clip = model.Animations[0];
        float time = seconds % clip.Duration;
        var local = new Matrix4x4[model.Nodes.Count];
        var world = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, clip, time, local);
        ModelPose.World(model, local, world);
        prepared.Pose(world);
        // README:end

        Assert.Equal(new Vector3(3, 0, 0), RenderScene.Of(prepared).Positions.Span[0]);
    }

    [Fact]
    public void ReadmeRenderSample()
    {
        var model = new Model
        {
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) },
                            Indices = new uint[] { 0, 1, 2 },
                        },
                    ],
                },
            ],
            Nodes = [new ModelNode { Mesh = 0 }],
        };

        // README:render
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        ModelCamera camera = ModelCamera.Frame(prepared.Bounds, 1280f / 720);
        RenderQuality quality = RenderQuality.For(prepared.TriangleCount, cameraMoving: false);

        using PixelBuffer image = PixelBuffer.Allocate(1280, 720, PixelFormat.Bgra8);
        renderer.Render(prepared, camera, image, new RenderOptions { Supersampling = quality.Supersampling });
        // README:end

        int opaque = 0;
        for (int y = 0; y < image.Height; y++)
        {
            ReadOnlySpan<byte> row = image.GetRow(0, y);
            for (int x = 0; x < image.Width; x++)
                opaque += row[(x * 4) + 3] == 255 ? 1 : 0;
        }

        Assert.InRange(opaque, 10_000, 1280 * 720 / 2);
        Assert.Equal(0, image.GetRow(0, 0)[3]);
    }

    [Fact]
    public void ReadmeLookSample()
    {
        string folder = DrawPictures();

        // README:look
        ReferencePicture[] pictures =
        [
            new("front", "front.png", File.ReadAllBytes(Path.Combine(folder, "front.png")), Turn: 0),
            new("left", "left.png", File.ReadAllBytes(Path.Combine(folder, "left.png")), Turn: 90),
        ];
        ReferenceSet references = ReferenceSet.FromPictures(pictures, height: 1.7);
        PictureMeasures measures = PictureMeasures.Of(references);

        string[] rows = [.. measures.Views[0].Rows.Select(row => $"{row.Row}: {string.Join(", ", row.Spans)}")];
        string[] disagreements = [.. measures.Disagreements];
        File.WriteAllText(Path.Combine(folder, "views.json"), references.ToJson());
        // README:end

        Assert.Equal(170, rows.Length);
        Assert.Empty(disagreements);
        Assert.Equal((80, 40), (measures.Views[0].Width, measures.Views[1].Width));
        Assert.Equal(references.Hash, ReferenceSet.Read(Path.Combine(folder, "views.json")).Hash);
    }

    [Fact]
    public void ReadmeCompareSample()
    {
        string views = Path.Combine(DrawPictures(), "views.json");
        File.WriteAllText(
            views,
            """
            { "metresPerDot": 0.01, "groundRow": 180,
              "front": { "picture": "front.png", "centre": 100 }, "left": { "picture": "left.png", "centre": 100 } }
            """
        );
        string path = Path.Combine(_folder.FullName, "figure.glb");
        using (FileStream file = File.Create(path))
            GlbWriter.Write(
                new MadeFigure(180)
                    .Box("body", -39.8, 39.8, -19.8, 19.8, 10.2, 179.8)
                    .Box("bulge", 39, 45.8, -10, 10, 100.2, 139.8)
                    .Build(),
                file
            );

        // README:compare
        ReferenceSet references = ReferenceSet.Read(views);
        Model model = ModelReaderRegistry.CreateDefault().ReadFile(path);
        OutlineComparison outlines = OutlineComparison.Compare(model, references);
        MeshFaults faults = MeshFaults.Find(model);

        bool looksTheSame = outlines.Mean > 95 && faults.BadEdges == 0;
        string[] wrong = [.. outlines.Views.SelectMany(view => view.Faults).Select(fault => fault.ToString())];
        using PixelBuffer sheet = ComparisonSheet.Draw(model, references, outlines);
        // README:end

        Assert.True(looksTheSame);
        Assert.Equal(
            "front, rows 100 to 139, its own left around 43: 6 dots too wide, 6 at row 100, part bulge",
            Assert.Single(wrong)
        );
        Assert.True(sheet.Height > 3 * ComparisonSheet.UsualHeight);
    }

    [Fact]
    public void ReadmeBuildSample()
    {
        string path = Path.Combine(_folder.FullName, "doll.json");
        File.WriteAllText(path, FigureFormat.Doll);
        string target = Path.Combine(_folder.FullName, "doll.glb");

        // README:build
        FigureFile file = FigureFile.Read(path);
        BuiltFigure figure = FigureBuilder.Build(file);
        using (FileStream output = File.Create(target))
            GlbWriter.Write(figure.Model, output);

        string[] parts = [.. figure.Parts.Select(part => $"{part.Name}: {part.Triangles} triangles")];
        double? mean = file.References is { } references ? OutlineComparison.Compare(figure.Model, references).Mean : null;
        // README:end

        Assert.Equal(["head", "body", "arm.L", "arm.R", "skirt"], parts.Select(part => part[..part.IndexOf(':')]));
        Assert.Null(mean);
        Assert.Equal(0, MeshFaults.Find(ModelReaderRegistry.CreateDefault().ReadFile(target)).BadEdges);
    }

    [Fact]
    public void ReadmeNamedSample()
    {
        string folder = _folder.FullName;
        byte[] bytes = Encoding.UTF8.GetBytes(
            """
            { "dlender": 1, "name": "bag", "views": { "metresPerDot": 0.01, "groundRow": 200 },
              "named": { "wide": 20, "half": "=wide/2", "lean": "=any(-4, 4)", "cloth": "#5A78B8" },
              "parts": [{ "name": "bag", "shape": "loft", "colour": "=cloth", "rows": {
                "120": ["=lean-half", "=lean+half", -6, 6], "200": ["=-wide", "=wide", -12, 12] } }] }
            """
        );

        // README:named
        var set = new Dictionary<string, string> { ["wide"] = "24" };
        for (int seed = 1; seed <= 3; seed++)
        {
            set["seed"] = $"{seed}";
            FigureFile file = FigureFile.Read(bytes, name => ByteSource.FromFile(Path.Combine(folder, name)), set);
            using FileStream output = File.Create(Path.Combine(folder, $"bag-{seed}.glb"));
            GlbWriter.Write(FigureBuilder.Build(file).Model, output);
        }
        // README:end

        Model[] bags =
        [
            .. Enumerable
                .Range(1, 3)
                .Select(seed => ModelReaderRegistry.CreateDefault().ReadFile(Path.Combine(folder, $"bag-{seed}.glb"))),
        ];
        // The foot is as wide as was set, and the top leans another way each time.
        Assert.All(bags, bag => Assert.Equal(0.48f, Points(bag).Max(p => p.X) - Points(bag).Min(p => p.X), 3));
        Assert.Equal(3, bags.Select(bag => Points(bag).MaxBy(p => p.Y).X).Distinct().Count());

        static Vector3[] Points(Model bag) =>
            [.. bag.Meshes.SelectMany(mesh => mesh.Primitives).SelectMany(part => part.Positions.ToArray())];
    }

    [Fact]
    public void ReadmePaintSample()
    {
        File.WriteAllBytes(Path.Combine(_folder.FullName, "front.png"), SeenFigure.Plain(200, 60, 60).Png());
        File.WriteAllBytes(Path.Combine(_folder.FullName, "back.png"), SeenFigure.Plain(60, 60, 200).Png());
        string path = Path.Combine(_folder.FullName, "block.json");
        // Red before and red behind, where the picture is blue.
        File.WriteAllText(path, SeenFigure.Text($$"""{ {{SeenFigure.Block}}, "rough": 1, "colour": "#C83C3C" }"""));

        // README:paint
        FigureFile file = FigureFile.Read(path);
        BuiltFigure figure = FigurePainter.Paint(file, FigureBuilder.Build(file));
        double copied = figure.Sheet!.CopiedShare;

        FigureColours colours = FigureColours.Compare(figure.Model, file.References!, file.Face);
        bool looksRight = colours.Mean <= FigureBars.Default.Colours && !(colours.Face?.Difference > FigureBars.Default.Face);
        string[] wrong = [.. colours.Parts.Take(3).Select(part => part.ToString())];
        // README:end

        Assert.Equal(0, copied);
        Assert.False(looksRight);
        Assert.StartsWith("back, part a, rows ", wrong[0], StringComparison.Ordinal);
        Assert.True(colours.Views.Single(view => view.Name == "front").Difference < FigureBars.Default.Colours);
    }

    [Fact]
    public void ReadmeRigSample()
    {
        string path = Path.Combine(_folder.FullName, "doll.json");
        File.WriteAllText(path, WalkingDoll.Text);
        string target = Path.Combine(_folder.FullName, "doll.glb");

        // README:rig
        FigureFile file = FigureFile.Read(path);
        BuiltFigure figure = FigureBuilder.Build(file);
        if (file.IsPainted)
            figure = FigurePainter.Paint(file, figure);
        if (file.IsRigged)
            figure = FigureRig.Bind(file, figure);
        if (file.IsWalking)
            figure = WalkClip.Make(file, figure);

        using (FileStream output = File.Create(target))
            GlbWriter.Write(figure.Model, output);
        string[] bones = [.. figure.Bones.Select(bone => bone.Name)];
        // README:end

        Model read = ModelReaderRegistry.CreateDefault().ReadFile(target);
        Assert.Contains("thigh.R", bones);
        Assert.Equal(bones.Length, Assert.Single(read.Skins).Joints.Count);
        Assert.Equal("walk", Assert.Single(read.Animations).Name);
        Assert.Single(read.Images);
    }

    [Fact]
    public void ReadmeWalkSample()
    {
        // One mesh, as a program that joins all parts writes it: a leg that swings out of its tube.
        Model joined = new MovedFigure { Swing = 6 }
            .Column("leg", MovedFigure.Swinging, 0, 0, 5, 100, 200)
            .Tube("trousers", MovedFigure.Still, 8, 9, 90, 160)
            .Build(("figure", [0, 1]));
        string path = Path.Combine(_folder.FullName, "walk.glb");
        using (FileStream made = File.Create(path))
            GlbWriter.Write(joined, made);

        // README:walk
        Model model = ModelPieces.TakeApart(ModelReaderRegistry.CreateDefault().ReadFile(path));
        ModelAnimation clip = model.Animations[0];
        MotionFaults faults = MotionFaults.Find(model, clip, metresPerDot: 0.001);

        FigureBars bars = FigureBars.Default;
        bool walksWell =
            faults.TornEdges == 0 && faults.GroundGap * 1000 <= bars.GroundGap && faults.PokingShare * 100 <= bars.PokingPercent;
        string[] through =
        [
            .. faults.Poking.Select(meeting => $"{meeting.Part} through {meeting.Other} at {meeting.Time:0.00} s"),
        ];
        using PixelBuffer moments = MotionSheet.Draw(model, clip);
        // README:end

        Assert.False(walksWell);
        Assert.Contains(through, line => line.StartsWith("figure#", StringComparison.Ordinal));
        Assert.Equal(0, faults.TornEdges);
        Assert.True(moments.Height > MotionSheet.UsualRowHeight);
    }

    /// <summary>A figure 170 dots tall, 80 wide and 40 deep, from the front and from its left.</summary>
    private string DrawPictures()
    {
        File.WriteAllBytes(Path.Combine(_folder.FullName, "front.png"), new DrawnPicture(200, 200).Box(60, 10, 140, 180).Png());
        File.WriteAllBytes(Path.Combine(_folder.FullName, "left.png"), new DrawnPicture(200, 200).Box(80, 10, 120, 180).Png());
        return _folder.FullName;
    }

    [Fact]
    public void AddModels_RegistersTheDefaultReaders()
    {
        var container = new ServiceContainer();

        container.AddModels();

        var registry = container.GetRequiredService<ModelReaderRegistry>();
        Assert.Equal(["gltf", "fbx", "obj"], registry.Readers.Select(reader => reader.Format.Id));
        Assert.Same(registry, container.GetRequiredService<ModelReaderRegistry>());
    }
}
