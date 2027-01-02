using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Inference;
using Darkraise.Llm;
using Darkraise.Tests.Inference.Encoders;

namespace Darkraise.Tests.Inference.Embeddings;

/// <summary>The tiny models of the corpus that make vectors, and what sentence-transformers makes of them.</summary>
internal static class EmbedderCorpus
{
    /// <summary>The columns of each of them.</summary>
    internal const int Width = 32;

    private static readonly string Family = RepositoryFiles.Path(
        "tests/assets/verification/conformance/inference/cases/embedders"
    );

    private static readonly JsonDocument Expected = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Family, "expected.json")));
    private static readonly byte[] Floats = File.ReadAllBytes(Path.Combine(Family, "expected.f32"));

    internal static string Folder(string id) => Path.Combine(Family, id);

    /// <summary>The model as one file, which the networks of language models have.</summary>
    internal static string Gguf(string id) => Folder(id) + ".gguf";

    internal static JsonElement Model(string id) => Expected.RootElement.List("models").Single(model => model.Text("id") == id);

    /// <summary>A vector of the reference.</summary>
    internal static float[] Vector(this JsonElement element, string name)
    {
        JsonElement place = element.GetProperty(name);
        return MemoryMarshal
            .Cast<byte, float>(Floats.AsSpan(place.GetProperty("offset").GetInt32()))[..place.GetProperty("columns").GetInt32()]
            .ToArray();
    }

    internal static EmbeddingInput? Input(this JsonElement entry) =>
        entry.GetProperty("input").GetString() is { } input ? Enum.Parse<EmbeddingInput>(input, ignoreCase: true) : null;

    /// <summary>Loads a model with the numbers of its file.</summary>
    internal static EmbeddingModel Load(string folder, Action<EmbeddingModelOptions>? configure = null) =>
        EmbeddingModel.Load(folder, options =>
        {
            (options.Threads, options.QuantizeWeights) = (3, false);
            configure?.Invoke(options);
        });

    /// <summary>Copies a model with the folders in it.</summary>
    internal static string Copy(string id, string target)
    {
        foreach (string file in Directory.EnumerateFiles(Folder(id), "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(target, Path.GetRelativePath(Folder(id), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        return target;
    }

    /// <summary>Changes a setting of a JSON file; a null value takes it out.</summary>
    internal static void Set(string folder, string file, string name, string? value)
    {
        string path = Path.Combine(folder, file);
        JsonObject root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : [];
        root.Remove(name);
        if (value is not null)
            root[name] = JsonNode.Parse(value);
        File.WriteAllText(path, root.ToJsonString());
    }
}
