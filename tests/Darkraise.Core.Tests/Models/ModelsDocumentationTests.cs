using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.DependencyInjection;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Rendering;
using static Darkraise.Tests.Models.GltfTestFiles;

namespace Darkraise.Tests.Models;

public sealed class ModelsDocumentationTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-models-readme-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData("## Reading a model", "models")]
    [InlineData("## Writing GLB", "glb")]
    [InlineData("## Rendering a model", "render")]
    [InlineData("## Animating a model", "animate")]
    public void ReadmeSample_IsTheRunnableMethod(string heading, string marker)
    {
        string root = Path.GetDirectoryName(ThisFile())!;
        while (!File.Exists(Path.Combine(root, "Darkraise Framework.slnx")))
            root = Path.GetDirectoryName(root)!;
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Models", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == heading);
        Assert.True(section >= 0, $"the README has no '{heading}' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(ThisFile());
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
    public void AddModels_RegistersTheDefaultReaders()
    {
        var container = new ServiceContainer();

        container.AddModels();

        var registry = container.GetRequiredService<ModelReaderRegistry>();
        Assert.Equal(["gltf", "fbx", "obj"], registry.Readers.Select(reader => reader.Format.Id));
        Assert.Same(registry, container.GetRequiredService<ModelReaderRegistry>());
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
