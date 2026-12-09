using System.Runtime.CompilerServices;
using Darkraise.DependencyInjection;
using Darkraise.Models;
using static Darkraise.Tests.Models.GltfTestFiles;

namespace Darkraise.Tests.Models;

public sealed class ModelsDocumentationTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-models-readme-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string root = Path.GetDirectoryName(ThisFile())!;
        while (!File.Exists(Path.Combine(root, "Darkraise Framework.slnx")))
            root = Path.GetDirectoryName(root)!;
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Models", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Reading a model");
        Assert.True(section >= 0, "the README has no '## Reading a model' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(ThisFile());
        int start = Array.FindIndex(source, line => line.Trim() == "// README:models");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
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
    public void AddModels_RegistersTheDefaultReaders()
    {
        var container = new ServiceContainer();

        container.AddModels();

        var registry = container.GetRequiredService<ModelReaderRegistry>();
        Assert.Equal(["gltf", "obj"], registry.Readers.Select(reader => reader.Format.Id));
        Assert.Same(registry, container.GetRequiredService<ModelReaderRegistry>());
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
